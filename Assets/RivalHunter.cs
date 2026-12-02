using System.Collections.Generic;
using HuntingGame.Tracking;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>A persistent relationship and a local, evidence-driven wilderness hunter.</summary>
public class RivalHunter : MonoBehaviour
{
    public static RivalHunter Instance { get; private set; }
    public enum Disposition { Competitor, Neutral, Ally }
    public enum Activity { Searching, FollowingTracks, Stalking, Aiming, Helping, Wounded, Collecting, Hauling, Selling, Returning }
    public Activity activity { get; private set; }
    public int Trust { get; private set; }
    public Disposition Relationship => Trust >= 30 ? Disposition.Ally : Trust <= -25 ? Disposition.Competitor : Disposition.Neutral;
    public static int AdjustedTrust(int current, int change) => Mathf.Clamp(current + change, -100, 100);
    public float walkSpeed = 2.3f;
    public float sightRange = 38f;
    public float trapInterval = 50f;
    const string SaveKey = "Hunt.RivalHunter.Trust.v1";
    readonly List<Material> materials = new List<Material>();
    readonly List<Snare> traps = new List<Snare>();
    readonly List<AnimalCarcass> claims = new List<AnimalCarcass>();
    class Snare { public GameObject root; public float expires; }
    Villager model;
    CharacterController motor;
    Animal target;
    Animal[] wildlife = System.Array.Empty<Animal>();
    Vector3 home, destination;
    float nextThink, nextTrap, trailBorn = -1f, aimTime, phase, health = 100f;
    float rescueTime, woundedAt, immuneUntil, nextGift, nextHint, idleUntil, stuckTime;
    bool haveTrail;

    // Hauling: every kill Rowan keeps is carried on the back to the tanner and sold, then Rowan walks back out.
    class PendingCatch { public AnimalCarcass carcass; public float readyAt; }
    readonly List<PendingCatch> pending = new List<PendingCatch>();
    readonly List<Vector3> haulRoute = new List<Vector3>();
    readonly List<Mesh> loadMeshes = new List<Mesh>();
    PendingCatch fetching;
    HuntGoods haulGoods;
    GameObject haulLoad;
    CastleShop haulShop;
    int haulStep;
    float haulDeadline, sellUntil, nextHaulNotice;
    /// <summary>True while Rowan carries a carcass to the market.</summary>
    public bool Hauling => haulGoods != null;
    /// <summary>The kind of animal Rowan is hauling, in lower case.</summary>
    public string HaulName => haulGoods != null ? haulGoods.species.ToLowerInvariant() : "carcass";
    /// <summary>A line villagers repeat as news after Rowan's latest sale, or null.</summary>
    public string LastSale { get; private set; }
    public float LastSaleTime { get; private set; }
    public int CatchesSold { get; private set; }
    public int Coins { get; private set; }
    bool Busy => fetching != null || Hauling || activity == Activity.Returning;

    public static void EnsureSpawn(Vector3 camp)
    {
        if (Instance != null || FindAnyObjectByType<RivalHunter>() != null) return;
        Vector3 spot = camp;
        bool found = false;
        for (int i = 0; i < 16; i++)
        {
            float angle = i * 137.5f * Mathf.Deg2Rad;
            Vector3 p = WorldGround.Snap(camp + new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle)) * 22f);
            if (WaterBodies.InsideWater(p) || Physics.CheckCapsule(p + Vector3.up * 0.4f, p + Vector3.up * 1.5f, 0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
            spot = p; found = true; break;
        }
        if (!found) return;
        GameObject root = new GameObject("Rowan - Wilderness Hunter");
        root.transform.position = spot;
        root.AddComponent<RivalHunter>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Trust = Mathf.Clamp(PlayerPrefs.GetInt(SaveKey, 0), -100, 100);
        home = destination = transform.position;
        nextTrap = Time.time + trapInterval;
        BuildModel();
        motor = gameObject.AddComponent<CharacterController>();
        motor.height = 1.8f; motor.radius = 0.28f; motor.center = Vector3.up * 0.9f;
        motor.stepOffset = 0.25f; motor.slopeLimit = 45;
        Say("Rowan is hunting near camp. Approach and press K to speak.");
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        foreach (Snare snare in traps) if (snare.root != null) Destroy(snare.root);
        foreach (Material mat in materials) if (mat != null) Destroy(mat);
        if (haulLoad != null) Destroy(haulLoad);
        foreach (Mesh mesh in loadMeshes) if (mesh != null) Destroy(mesh);
    }

    void ChangeTrust(int amount, string reason)
    {
        Trust = AdjustedTrust(Trust, amount);
        if (Relationship == Disposition.Ally) claims.Clear();
        PlayerPrefs.SetInt(SaveKey, Trust);
        PlayerPrefs.Save();
        Say(reason + "  Rowan: " + Relationship + " (" + Trust + ")");
    }

    void Update()
    {
        if (Time.timeScale == 0f || PlayerView.Body() == null) return;
        if (Time.time >= nextThink)
        {
            nextThink = Time.time + 1.25f;
            wildlife = FindObjectsByType<Animal>();
            TickTraps();
            TickDanger();
            if (activity != Activity.Wounded) Think();
        }
        bool canInteract = !Inventory.IsOpen && (PlayerHealth.Instance == null || !PlayerHealth.Instance.isDead);
        if (activity == Activity.Wounded)
        {
            bool safe = !DangerNear(7f);
            rescueTime = canInteract && Nearby(transform.position, 3.2f) && HeldK() && safe ? rescueTime + Time.deltaTime : 0;
            if (rescueTime >= 3f)
            {
                health = 100; immuneUntil = Time.time + 75; activity = Activity.Searching;
                if (model.body != null) model.body.localRotation = Quaternion.identity;
                ChangeTrust(35, "You helped Rowan back to their feet. Thank you, hunter.");
            }
            else if (Time.time - woundedAt > 150f)
            {
                health = 70; immuneUntil = Time.time + 75; activity = Activity.Searching;
                if (model.body != null) model.body.localRotation = Quaternion.identity;
                ChangeTrust(-10, "Rowan recovered alone and remembers being left behind.");
            }
            return;
        }
        if (canInteract && PressedK()) Interact();
        if (Time.time < idleUntil) { Animate(false); return; }
        if (Busy) { TickHaul(); return; }
        if (target != null && !target.Dead && CanSee(target) && Vector3.Distance(transform.position, target.transform.position) < 14f)
        {
            activity = Activity.Aiming;
            Face(target.transform.position);
            aimTime += Time.deltaTime;
            Animate(false);
            if (aimTime >= (Relationship == Disposition.Competitor ? 2.3f : 3f)) TakeShot();
        }
        else
        {
            aimTime = 0;
            Animate(Move(destination));
        }
    }

    void Think()
    {
        if (target != null && (target.Dead || !CanSee(target) || target.Limping)) target = null;
        if (Busy || BeginFetch()) { target = null; return; }
        if (Relationship == Disposition.Ally)
        {
            target = BestVisible(true);
            destination = PlayerView.Position() - PlayerView.Body().forward * 5f;
            activity = Activity.Helping;
            if (target != null) destination = target.transform.position;
            return;
        }
        if (target == null)
        {
            target = BestVisible(false);
            aimTime = 0;
            if (target != null && Nearby(transform.position, 65f))
                Say("Rowan spotted " + target.name + " and is stalking it.");
        }
        if (target != null) { destination = target.transform.position; activity = Activity.Stalking; return; }
        TrackPool pool = TrackPool.Current;
        if (pool != null && pool.TryFreshTrail(transform.position, 35f, trailBorn, out Vector3 track, out float born))
        {
            destination = track; trailBorn = born; haveTrail = true; activity = Activity.FollowingTracks;
            if (Time.time >= nextTrap && traps.Count < 2) SetTrap(track);
        }
        else if (Vector3.Distance(transform.position, destination) < 2f || activity == Activity.Stalking)
        {
            Vector2 offset = Random.insideUnitCircle * 65f;
            destination = WorldGround.Snap(home + new Vector3(offset.x, 0, offset.y));
            activity = Activity.Searching;
            if (WaterBodies.InsideWater(destination)) destination = home;
        }
    }

    Animal BestVisible(bool predatorsOnly)
    {
        Animal best = null;
        float score = float.MinValue;
        foreach (Animal animal in wildlife)
        {
            if (!Eligible(animal) || (predatorsOnly && !Predator(animal)) || !CanSee(animal)) continue;
            AnimalTrophy trophy = animal.GetComponent<AnimalTrophy>();
            float value = (trophy == null ? 0 : (int)trophy.tier * 15f) - Vector3.Distance(transform.position, animal.transform.position);
            if (value <= score) continue;
            score = value; best = animal;
        }
        return best;
    }
    static bool Eligible(Animal a) => a != null && a.isActiveAndEnabled && !a.Dead && !a.Limping && a.IsPresent()
        && a.kind != AnimalKind.Bird && a.kind != AnimalKind.Legendary && a.GetComponent<RideableHorse>() == null;
    static bool Predator(Animal a) => a != null && a.kind == AnimalKind.Game && (a.quarry == QuarryKind.Wolf || a.quarry == QuarryKind.Boar);

    bool CanSee(Animal animal)
    {
        Vector3 eye = transform.position + Vector3.up * 1.5f;
        Vector3 delta = animal.transform.position + Vector3.up * 0.7f - eye;
        if (delta.magnitude > sightRange) return false;
        float nearest = delta.magnitude;
        Collider blocker = null;
        foreach (RaycastHit hit in Physics.RaycastAll(eye, delta.normalized, delta.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.transform.IsChildOf(transform) || hit.transform == transform || hit.distance > nearest) continue;
            nearest = hit.distance; blocker = hit.collider;
        }
        return blocker == null || blocker.GetComponentInParent<Animal>() == animal;
    }

    void TakeShot()
    {
        Animal prey = target;
        aimTime = 0;
        if (!Eligible(prey) || !CanSee(prey)) return;
        GameAudio.GunshotAt(HuntWeapon.Rifle, transform.position);
        prey.RivalKill((prey.transform.position - transform.position).normalized);
        Claim(prey);
        target = null;
        // A short pause while the animal drops, then Rowan walks over to collect it.
        idleUntil = Time.time + 4f;
        destination = home;
        activity = Activity.Searching;
    }

    void Claim(Animal prey)
    {
        AnimalCarcass carcass = prey.GetComponent<AnimalCarcass>();
        if (carcass == null) return;
        if (Relationship == Disposition.Ally)
        {
            // An ally leaves the catch for the player, and only hauls it if it is still lying there later.
            pending.Add(new PendingCatch { carcass = carcass, readyAt = Time.time + 90f });
            Say("Rowan: This catch is yours. Take the carcass, or I'll haul it to the tanner later.");
            return;
        }
        claims.Add(carcass);
        pending.Add(new PendingCatch { carcass = carcass, readyAt = Time.time + 3f });
        Say("Rowan claimed a catch and will haul it to the tanner. Taking it will damage your relationship.");
    }
    public static void NotifyLoot(AnimalCarcass carcass)
    {
        if (Instance == null || !Instance.claims.Remove(carcass)) return;
        Instance.ChangeTrust(-20, "You took Rowan's claimed catch.");
    }
    public static bool IsClaimed(AnimalCarcass carcass) => Instance != null && Instance.claims.Contains(carcass);

    void SetTrap(Vector3 point)
    {
        if (!haveTrail || WaterBodies.InsideWater(point)) return;
        GameObject root = new GameObject("Rowan's snare - K to disarm");
        root.transform.position = WorldGround.Snap(point) + Vector3.up * 0.07f;
        for (int i = 0; i < 8; i++)
        {
            float a = i * 45f * Mathf.Deg2Rad;
            Part(root.transform, new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * 0.3f,
                new Vector3(0.07f, 0.05f, 0.24f), trapMaterial, Quaternion.Euler(0, i * 45f, 0));
        }
        traps.Add(new Snare { root = root, expires = Time.time + 180f });
        nextTrap = Time.time + Mathf.Max(20f, trapInterval * (Relationship == Disposition.Competitor ? 0.65f : 1f));
    }
    void TickTraps()
    {
        for (int i = traps.Count - 1; i >= 0; i--)
        {
            Snare trap = traps[i];
            if (trap.root == null || Time.time >= trap.expires) { if (trap.root != null) Destroy(trap.root); traps.RemoveAt(i); continue; }
            foreach (Animal animal in wildlife)
            {
                if (!Eligible(animal) || animal.kind != AnimalKind.Game || Predator(animal)) continue;
                if (Vector3.Distance(animal.transform.position, trap.root.transform.position) > 1.1f) continue;
                animal.RivalKill(Vector3.down); Claim(animal);
                Destroy(trap.root); traps.RemoveAt(i); break;
            }
        }
        claims.RemoveAll(c => c == null);
    }

    bool DangerNear(float range)
    {
        foreach (Animal a in wildlife)
            if (a != null && !a.Dead && a.isActiveAndEnabled && Predator(a) && Vector3.Distance(a.transform.position, transform.position) < range) return true;
        return false;
    }
    void TickDanger()
    {
        if (Time.time < immuneUntil || activity == Activity.Wounded || !DangerNear(3.5f)) return;
        health -= 25f;
        if (health > 0) return;
        activity = Activity.Wounded; target = null; woundedAt = Time.time; rescueTime = 0;
        if (model.body != null) model.body.localRotation = Quaternion.Euler(0, 0, 65);
        Say("Rowan is wounded! Clear nearby predators, then hold K beside them to help.");
    }

    void Interact()
    {
        if (Nearby(transform.position, 3.2f))
        {
            if (Busy)
            {
                Face(PlayerView.Position());
                Say(Hauling ? "Rowan: Taking this " + HaulName + " to the tanner. Coins for powder and bread." :
                    activity == Activity.Returning ? "Rowan: Sold " + CatchesSold + (CatchesSold == 1 ? " catch" : " catches") + " so far. Back to the woods now." :
                    "Rowan: Going to collect my kill before the wolves do.");
                return;
            }
            idleUntil = Time.time + 5f;
            Face(PlayerView.Position());
            if (Relationship == Disposition.Ally)
            {
                if (Time.time < nextHint) return;
                nextHint = Time.time + 15f;
                Animal prey = BestVisible(false);
                if (prey == null) Say("Rowan: No fresh sighting. Let's search for tracks.");
                else Say("Rowan: " + prey.name + " is " + Mathf.RoundToInt(Vector3.Distance(PlayerView.Position(), prey.transform.position)) + " m away, bearing " + Bearing(prey.transform.position) + " degrees.");
            }
            else if (Time.time >= nextGift && Inventory.Instance != null && Inventory.Instance.SpendCooked(1))
            {
                nextGift = Time.time + 90f;
                ChangeTrust(10, "You shared a cooked meal with Rowan.");
            }
            else Say("Rowan: Share a cooked meal with K to build trust. Respect my snares and claimed catches.");
            return;
        }
        for (int i = 0; i < traps.Count; i++)
        {
            if (traps[i].root == null || !Nearby(traps[i].root.transform.position, 2.5f)) continue;
            Destroy(traps[i].root); traps.RemoveAt(i);
            ChangeTrust(-15, "You dismantled Rowan's snare.");
            break;
        }
    }

    // ------------------------------------------------------------------ hauling kills to the market

    static float Flat(Vector3 a, Vector3 b) => Vector3.ProjectOnPlane(a - b, Vector3.up).magnitude;
    bool PlayerWithin(float range) => PlayerView.Body() != null && Vector3.Distance(PlayerView.Position(), transform.position) <= range;

    // Picks the next kill that is ready to collect. Returns true when Rowan sets off to fetch it.
    bool BeginFetch()
    {
        pending.RemoveAll(p => p.carcass == null || !p.carcass.isActiveAndEnabled);
        foreach (PendingCatch p in pending)
        {
            if (Time.time < p.readyAt) continue;
            if (PickShop() == null) return false;
            fetching = p;
            activity = Activity.Collecting;
            destination = p.carcass.transform.position;
            haulDeadline = Time.time + 25f + Flat(destination, transform.position) / walkSpeed * 2f;
            if (Relationship == Disposition.Ally && PlayerWithin(60f))
                Say("Rowan: You left the " + p.carcass.goods.species.ToLowerInvariant() + ", so I'll take it to the tanner.");
            return true;
        }
        return false;
    }

    // Runs every frame while Rowan collects, carries, sells or walks back from the market.
    void TickHaul()
    {
        if (fetching != null)
        {
            AnimalCarcass carcass = fetching.carcass;
            if (carcass == null || !carcass.isActiveAndEnabled)
            {
                pending.Remove(fetching);
                fetching = null;
                activity = Activity.Searching;
                destination = home;
                if (PlayerWithin(40f)) Say("Rowan: My catch is gone. Someone got there first.");
                Animate(false);
                return;
            }
            activity = Activity.Collecting;
            Vector3 at = carcass.transform.position;
            if (Flat(at, transform.position) < 1.8f)
            {
                Face(at);
                PickUp();
                Animate(false);
                return;
            }
            if (Time.time > haulDeadline && !PlayerWatching()) Warp(at + (transform.position - at).normalized * 1.2f);
            Animate(Move(at));
            return;
        }

        if (activity == Activity.Selling)
        {
            if (haulShop != null) Face(haulShop.Keeper != null ? haulShop.Keeper.transform.position : haulShop.transform.position);
            Animate(false);
            if (Time.time >= sellUntil) Sell();
            return;
        }

        if (haulStep >= haulRoute.Count)
        {
            if (Hauling) BeginSelling();
            else
            {
                activity = Activity.Searching;
                destination = home;
            }
            Animate(false);
            return;
        }
        activity = Hauling ? Activity.Hauling : Activity.Returning;
        Vector3 goal = haulRoute[haulStep];
        if (Flat(goal, transform.position) < 1.6f)
        {
            haulStep++;
            Animate(true);
            return;
        }
        if (Time.time > haulDeadline && !PlayerWatching())
        {
            // The trip took far too long (a shut gate, a wall in the way): finish it out of sight.
            Warp(haulRoute[haulRoute.Count - 1]);
            haulStep = haulRoute.Count;
            return;
        }
        Animate(Move(goal));
        if (Hauling && Time.time >= nextHaulNotice && PlayerWithin(25f))
        {
            nextHaulNotice = Time.time + 40f;
            Say("Rowan is hauling a " + HaulName + " to the " + ShopLabel(haulShop) + ".");
        }
    }

    void PickUp()
    {
        AnimalCarcass carcass = fetching.carcass;
        pending.Remove(fetching);
        fetching = null;
        claims.Remove(carcass);
        haulGoods = carcass.goods;
        LoadOnBack(carcass);
        Destroy(carcass.gameObject);
        haulShop = PickShop();
        activity = Activity.Hauling;
        idleUntil = Time.time + 1.2f; // the lift
        if (haulShop == null) { Sell(); return; }
        PlanRoute(StorePoint(haulShop));
        if (PlayerWithin(50f))
            Say("Rowan shoulders the " + HaulName + " and heads for the " + ShopLabel(haulShop) + ".");
    }

    // The castle tanner buys whole carcasses. Without one, the nearest village food seller takes the meat.
    CastleShop PickShop()
    {
        CastleShop shop = CastleShop.Nearest(CastleShop.Kind.Tanner, transform.position);
        return shop != null ? shop : CastleShop.Nearest(CastleShop.Kind.Meat, transform.position);
    }

    static Vector3 StorePoint(CastleShop shop)
    {
        // Castle stalls face the courtyard with the keeper behind the counter; stand at the front.
        Vector3 point = shop.ShopKind == CastleShop.Kind.Tanner || shop.ShopKind == CastleShop.Kind.Butchery
            ? shop.transform.TransformPoint(new Vector3(0f, 0f, 1.6f))
            : shop.transform.position;
        return WorldGround.Snap(point);
    }

    static string ShopLabel(CastleShop shop)
    {
        if (shop == null) return "market";
        switch (shop.ShopKind)
        {
            case CastleShop.Kind.Tanner: return "tanner";
            case CastleShop.Kind.Butchery: return "butcher";
            case CastleShop.Kind.Meat: return "food seller";
            default: return "market";
        }
    }

    // Through the nearest castle gate, then around the courtyard ring to the stall.
    void PlanRoute(Vector3 end)
    {
        haulRoute.Clear();
        haulStep = 0;
        bool castle = haulShop != null && (haulShop.ShopKind == CastleShop.Kind.Tanner || haulShop.ShopKind == CastleShop.Kind.Butchery);
        if (castle && CastleMarket.TryCheckpoint(transform.position, out Vector3 gate))
        {
            gate = WorldGround.Snap(gate);
            haulRoute.Add(gate);
            Settlement yard = null;
            foreach (Settlement s in FindObjectsByType<Settlement>())
                if (s != null && s.title == "Castle courtyard") { yard = s; break; }
            if (yard != null)
            {
                var ring = new List<Vector3>();
                yard.RouteTo(gate, end, ring);
                haulRoute.AddRange(ring);
            }
        }
        if (haulRoute.Count == 0 || Flat(haulRoute[haulRoute.Count - 1], end) > 0.5f) haulRoute.Add(end);
        SetDeadline(walkSpeed * 0.8f);
    }

    void SetDeadline(float speed)
    {
        float length = 0f;
        Vector3 from = transform.position;
        foreach (Vector3 point in haulRoute) { length += Flat(point, from); from = point; }
        haulDeadline = Time.time + 60f + length / Mathf.Max(0.5f, speed) * 2.5f;
    }

    void BeginSelling()
    {
        activity = Activity.Selling;
        sellUntil = Time.time + 4f;
        if (haulShop != null && haulShop.Keeper != null)
            haulShop.Keeper.Remark("Let's see that " + HaulName + ", Rowan.", 4f);
    }

    void Sell()
    {
        int value = haulGoods.PeltValue(Time.time) + haulGoods.meat * MeatPriceFuzzy.Price(haulGoods.MeatSource, false);
        Coins += value;
        CatchesSold++;
        LastSale = "Rowan sold a " + HaulName + " to the " + ShopLabel(haulShop) + " for " + value + " coins.";
        LastSaleTime = Time.time;
        if (PlayerWithin(45f)) Say(LastSale);
        if (haulShop != null && haulShop.Keeper != null)
            haulShop.Keeper.Remark("A fine " + HaulName + ". " + value + " coins, fair and square.", 5f);
        haulGoods = null;
        if (haulLoad != null) Destroy(haulLoad);
        foreach (Mesh mesh in loadMeshes) if (mesh != null) Destroy(mesh);
        loadMeshes.Clear();
        BeginReturn();
    }

    // Back out the way Rowan came, then on to the hunting grounds.
    void BeginReturn()
    {
        var back = new List<Vector3>(haulRoute);
        back.Reverse();
        haulRoute.Clear();
        for (int i = 1; i < back.Count; i++) haulRoute.Add(back[i]);
        haulRoute.Add(home);
        haulStep = 0;
        activity = Activity.Returning;
        SetDeadline(walkSpeed);
    }

    bool PlayerWatching()
    {
        Vector3 point = transform.position + Vector3.up;
        if (PlayerView.Body() == null || Vector3.Distance(PlayerView.Position(), point) > 80f) return false;
        Camera view = PlayerView.GetCamera();
        if (view == null) return false;
        Vector3 v = view.WorldToViewportPoint(point);
        return v.z > 0f && v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f;
    }

    void Warp(Vector3 point)
    {
        motor.enabled = false;
        transform.position = WorldGround.Snap(point);
        motor.enabled = true;
        stuckTime = 0;
    }

    // Copies the carcass's look (posed meshes, no gameplay parts) onto Rowan's shoulders.
    void LoadOnBack(AnimalCarcass carcass)
    {
        Transform back = model != null && model.body != null ? model.body : transform;
        haulLoad = new GameObject("Rowan's load - " + haulGoods.Title);
        haulLoad.transform.SetPositionAndRotation(carcass.transform.position, carcass.transform.rotation);
        var lowerLods = new HashSet<Renderer>();
        foreach (LODGroup group in carcass.GetComponentsInChildren<LODGroup>())
        {
            LOD[] lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                foreach (Renderer r in lods[i].renderers) if (r != null) lowerLods.Add(r);
            if (lods.Length > 0) foreach (Renderer r in lods[0].renderers) lowerLods.Remove(r);
        }
        foreach (Renderer source in carcass.GetComponentsInChildren<Renderer>())
        {
            if (!source.enabled || source.forceRenderingOff || lowerLods.Contains(source)) continue;
            Mesh mesh = null;
            if (source is SkinnedMeshRenderer skin)
            {
                if (skin.sharedMesh == null) continue;
                mesh = new Mesh { name = "Rowan's load pose" };
                skin.BakeMesh(mesh);
            }
            else if (source is MeshRenderer)
            {
                MeshFilter filter = source.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                mesh = Instantiate(filter.sharedMesh);
            }
            if (mesh == null) continue;
            loadMeshes.Add(mesh);
            GameObject part = new GameObject(source.name);
            part.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            part.transform.localScale = source.transform.lossyScale;
            part.transform.SetParent(haulLoad.transform, true);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            part.AddComponent<MeshRenderer>().sharedMaterials = source.sharedMaterials;
        }

        // Lay it across the shoulders, belly to the back, no longer than about two metres.
        Renderer[] visuals = haulLoad.GetComponentsInChildren<Renderer>();
        haulLoad.transform.rotation = back.rotation * Quaternion.Euler(0f, 90f, 90f);
        if (visuals.Length > 0)
        {
            Bounds bounds = LoadBounds(visuals);
            float scale = Mathf.Min(1f, 2f / Mathf.Max(0.01f, bounds.size.x, bounds.size.y, bounds.size.z));
            haulLoad.transform.localScale *= scale;
            bounds = LoadBounds(visuals);
            Vector3 seat = back.position + back.rotation * new Vector3(0f, 1.45f, -0.4f);
            haulLoad.transform.position += seat - bounds.center;
        }
        haulLoad.transform.SetParent(back, true);
    }

    static Bounds LoadBounds(Renderer[] renderers)
    {
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
        return bounds;
    }

    // A tag over Rowan while on a delivery, so the player can follow what Rowan is doing.
    void LateUpdate()
    {
        if (!Busy || activity == Activity.Wounded || GameHUD.Instance == null || Inventory.IsOpen || PlayerView.Body() == null) return;
        float distance = Vector3.Distance(PlayerView.Position(), transform.position);
        if (distance > 30f || distance < 5f) return;
        string doing = Hauling ? (activity == Activity.Selling ? "Selling a " + HaulName + " to the " + ShopLabel(haulShop) : "Hauling a " + HaulName + " to the " + ShopLabel(haulShop)) :
            activity == Activity.Returning ? "Heading back to the woods" : "Collecting a kill";
        GameHUD.Instance.ShowWorldTag(transform.position + Vector3.up * 2.4f, "ROWAN  ·  " + Mathf.RoundToInt(distance) + " M", doing);
    }

    bool Nearby(Vector3 point, float range)
    {
        if (Vector3.Distance(PlayerView.Position(), point) > range) return false;
        Vector3 origin = PlayerView.Position() + Vector3.up * 1.2f;
        Vector3 delta = point + Vector3.up * 1.2f - origin;
        Transform player = PlayerView.Body();
        foreach (RaycastHit hit in Physics.RaycastAll(origin, delta.normalized, delta.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.transform == transform || hit.transform.IsChildOf(transform)) continue;
            if (player != null && (hit.transform == player || hit.transform.IsChildOf(player))) continue;
            return false;
        }
        return true;
    }
    bool Move(Vector3 goal)
    {
        Vector3 heading = Vector3.ProjectOnPlane(goal - transform.position, Vector3.up);
        if (heading.magnitude < 1.5f) { motor.Move(Vector3.down * 3f * Time.deltaTime); return false; }
        foreach (float angle in new[] { 0f, 40f, -40f, 80f, -80f })
        {
            Vector3 direction = Quaternion.Euler(0, angle, 0) * heading.normalized;
            Vector3 next = transform.position + direction * 0.8f;
            if (WaterBodies.InsideWater(next)) continue;
            if (WorldGround.TryGetGround(next, out Vector3 ground, out Vector3 normal)
                && (normal.y < 0.7f || Mathf.Abs(ground.y - transform.position.y) > 0.65f)) continue;
            if (Physics.SphereCast(transform.position + Vector3.up * 0.9f, 0.25f, direction, out _, 0.8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
            Face(transform.position + direction);
            motor.Move((direction * (Hauling ? walkSpeed * 0.8f : walkSpeed) + Vector3.down * 4f) * Time.deltaTime);
            stuckTime = 0;
            return true;
        }
        motor.Move(Vector3.down * 3f * Time.deltaTime);
        stuckTime += Time.deltaTime;
        if (stuckTime > 6f && Busy)
        {
            // A blocked delivery skips ahead to the next waypoint, but only where the player can't see it.
            stuckTime = 0;
            if (!PlayerWatching()) Warp(goal);
            return false;
        }
        if (stuckTime > 6f)
        {
            target = null;
            Vector2 offset = Random.insideUnitCircle * 20f;
            destination = WorldGround.Snap(transform.position + new Vector3(offset.x, 0, offset.y));
            stuckTime = 0;
        }
        return false;
    }
    void Face(Vector3 point)
    {
        Vector3 direction = Vector3.ProjectOnPlane(point - transform.position, Vector3.up);
        if (direction.sqrMagnitude > 0.01f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(direction), Time.deltaTime * 8f);
    }
    void Animate(bool walking)
    {
        phase += Time.deltaTime * 7f;
        float swing = walking ? Mathf.Sin(phase) * 25f : 0;
        if (model.legL != null) model.legL.localRotation = Quaternion.Euler(swing, 0, 0);
        if (model.legR != null) model.legR.localRotation = Quaternion.Euler(-swing, 0, 0);
        if (model.armR != null) model.armR.localRotation = Quaternion.Euler(activity == Activity.Aiming ? -65 : -15, 0, 0);
        if (Hauling)
        {
            // Both hands reach back over the shoulders to steady the load.
            if (model.armR != null) model.armR.localRotation = Quaternion.Euler(-150f, 0f, -20f);
            if (model.armL != null) model.armL.localRotation = Quaternion.Euler(-150f, 0f, 20f);
        }
        else if (activity == Activity.Selling || activity == Activity.Collecting && !walking)
        {
            float t = Time.time * 4f;
            if (model.armR != null) model.armR.localRotation = Quaternion.Euler(-60f + Mathf.Sin(t) * 20f, 0f, 0f);
            if (model.armL != null) model.armL.localRotation = Quaternion.Euler(-60f - Mathf.Sin(t) * 20f, 0f, 0f);
        }
        else if (model.armL != null) model.armL.localRotation = Quaternion.Euler(-swing, 0, 0);
    }

    Material trapMaterial;
    Material Mat(Color color) { Material m = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) { color = color }; materials.Add(m); return m; }
    void BuildModel()
    {
        Material skin = Mat(new Color(0.66f, 0.46f, 0.32f)), cloth = Mat(new Color(0.23f, 0.32f, 0.22f));
        Material dark = Mat(new Color(0.13f, 0.12f, 0.10f)), wood = Mat(new Color(0.33f, 0.2f, 0.1f));
        trapMaterial = Mat(new Color(0.5f, 0.4f, 0.23f));
        var palette = new Villager.Palette { skin = new[] { skin }, cloth = new[] { cloth }, trousers = new[] { dark }, hair = new[] { dark }, dark = dark, wood = wood, metal = dark, straw = trapMaterial };
        model = Villager.Create(transform, transform.position, transform.rotation, Villager.Role.Guard, palette, new System.Random(742), "Rowan");
        model.enabled = false; // Rival AI owns movement and animation; no competing villager tick.
        Part(model.body, new Vector3(0, 1.2f, -0.22f), new Vector3(0.35f, 0.4f, 0.18f), wood, Quaternion.identity);
        Part(model.armR, new Vector3(0, -0.45f, 0.3f), new Vector3(0.07f, 0.09f, 0.85f), wood, Quaternion.identity);
    }
    static void Part(Transform parent, Vector3 position, Vector3 scale, Material material, Quaternion rotation)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.GetComponent<Collider>().enabled = false; Destroy(part.GetComponent<Collider>());
        part.transform.SetParent(parent, false); part.transform.localPosition = position;
        part.transform.localScale = scale; part.transform.localRotation = rotation;
        part.GetComponent<Renderer>().sharedMaterial = material;
    }
    void OnGUI()
    {
        if (Inventory.IsOpen || Time.timeScale == 0 || PlayerView.Body() == null) return;
        float distance = Vector3.Distance(PlayerView.Position(), transform.position);
        if (activity == Activity.Wounded)
        {
            ScreenText.Centered("ROWAN NEEDS HELP - " + Mathf.RoundToInt(distance) + " m - bearing " + Bearing(transform.position) + " degrees", 125f * ScreenText.Scale);
            if (distance < 3.2f) ScreenText.Centered(DangerNear(7f) ? "Clear nearby predators first" : "Hold K to help: " + Mathf.RoundToInt(rescueTime / 3f * 100f) + "%", Screen.height * 0.5f + 120 * ScreenText.Scale);
        }
        else if (distance < 5f)
            ScreenText.Centered("ROWAN | " + Relationship + " | " + activity + " | K: " + (Relationship == Disposition.Ally ? "ask for tracks" : "talk / share 1 cooked meat"), Screen.height * 0.5f + 120 * ScreenText.Scale);
        else foreach (Snare snare in traps)
            if (snare.root != null && Vector3.Distance(PlayerView.Position(), snare.root.transform.position) < 2.5f)
            { ScreenText.Centered("Rowan's snare | K: dismantle (loses trust)", Screen.height * 0.5f + 120 * ScreenText.Scale); break; }
    }
    static int Bearing(Vector3 point) { Vector3 d = point - PlayerView.Position(); return Mathf.RoundToInt(Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f)); }
    static void Say(string message) { if (Inventory.Instance != null) Inventory.Instance.ShowNotice(message); }
    static bool PressedK()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.kKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.K);
#endif
    }
    static bool HeldK()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.kKey.isPressed;
#else
        return Input.GetKey(KeyCode.K);
#endif
    }
}
