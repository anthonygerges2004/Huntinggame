using System.Collections.Generic;
using UnityEngine;

// Every villager who lives in a settlement has a trade. They make something at a workplace, carry it to a
// market stand and sell it to the villagers who walk past. The setup runs at play time, so it also covers
// villagers already saved in the scene.
public partial class Villager
{
    enum WorkStage { GoingToWork, Working, GoingToMarket, Selling }

    // Trades handed out in order inside each settlement. The water carrier is the fallback for a villager
    // whose settlement has no free ground left for another workplace.
    const int CraftCount = 6, WaterCarrier = 6;
    const float SellPatience = 45f;
    static readonly string[] Professions = { "Carpenter", "Crop farmer", "Tree grower", "Woodcutter", "Baker", "Potter", "Water carrier" };
    static readonly string[] Products = { "tables", "vegetables", "fruit", "firewood", "bread", "pots", "water" };
    static readonly string[] Tasks = { "Crafting a table", "Tending plants", "Tending the orchard", "Splitting logs", "Kneading dough", "Shaping pots", "Drawing water" };
    static readonly float[] WorkSeconds = { 24f, 24f, 24f, 18f, 20f, 22f, 8f };
    static readonly int[] Batch = { 1, 3, 3, 3, 4, 2, 1 };
    static readonly int[] UnitPrice = { 8, 2, 2, 3, 2, 4, 1 };

    int occupation = -1;
    WorkStage workStage;
    Vector3 workPoint, marketPoint;
    Transform workplace, merchandise, carriedGoods, growing;
    Material workWood, workGreen, workSoil, workStone, workBread, workClay;
    float workTimer, customerCheck, sellingSince;
    int stock, earnings, sales;
    bool resumeWork;
    Villager lastCustomer;
    readonly List<Material> workMaterials = new List<Material>();

    // Workplaces are built without colliders, so they claim their ground here to keep apart.
    static readonly List<Vector3> claimedSpots = new List<Vector3>();
    static readonly Collider[] spotHits = new Collider[16];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetWorkSpots() => claimedSpots.Clear();

    string Profession => occupation >= 0 ? Professions[occupation] : "Villager";
    string Product => occupation >= 0 ? Products[occupation] : "goods";
    /// <summary>True for a villager who has a trade.</summary>
    public bool HasTrade => occupation >= 0;

    void SetupOccupation()
    {
        if (role != Role.Wanderer || settlement == null || !Application.isPlaying)
            return;

        int index = settlement.assignedWorkers++;
        occupation = index % CraftCount;
        // The first three keep the courtyard layout; later workers spread around the ring by the golden angle.
        float angle = settlement.AngleOf(settlement.spots.Length > 1 ? settlement.spots[1] : transform.position);
        angle += index < 3 ? index * 0.8f : index * 2.39996f;

        workWood = WorkMaterial(new Color(0.43f, 0.27f, 0.13f));
        workGreen = WorkMaterial(new Color(0.29f, 0.52f, 0.13f));
        workSoil = WorkMaterial(new Color(0.24f, 0.13f, 0.07f));
        workStone = WorkMaterial(new Color(0.45f, 0.44f, 0.42f));
        workBread = WorkMaterial(new Color(0.80f, 0.58f, 0.30f));
        workClay = WorkMaterial(new Color(0.66f, 0.33f, 0.20f));

        if (!FindWorkSpot(angle, out workPoint, out Vector3 workSpot, out Quaternion workFacing))
        {
            SetupWaterCarrier();
            return;
        }

        gameObject.name += " - " + Profession;
        workplace = new GameObject(Profession + " workplace").transform;
        workplace.SetParent(settlement.transform, true);
        workplace.SetPositionAndRotation(workSpot, workFacing);
        growing = new GameObject("Growing goods").transform;
        growing.SetParent(workplace, false);
        BuildWorkplace();

        // A stand across the square; without free ground there, the goods are sold from the hands.
        Transform stall = null;
        if (FindWorkSpot(angle + Mathf.PI, out marketPoint, out Vector3 stallSpot, out Quaternion stallFacing))
        {
            stall = new GameObject(Profession + " market stand").transform;
            stall.SetParent(workplace, true);
            stall.SetPositionAndRotation(stallSpot, stallFacing);
            MakeTable(stall, Vector3.zero, 0.75f);
            merchandise = new GameObject("Goods for sale").transform;
            merchandise.SetParent(stall, false);
            BuildMerchandise();
            merchandise.gameObject.SetActive(false);
        }
        else
        {
            marketPoint = settlement.RingPoint(angle + Mathf.PI);
        }

        carriedGoods = new GameObject("Carried goods").transform;
        carriedGoods.SetParent(body != null ? body : transform, false);
        WorkPart(carriedGoods, PrimitiveType.Cube, "Delivery crate", new Vector3(0f, 1f, 0.4f), new Vector3(0.55f, 0.4f, 0.4f), workWood);
        carriedGoods.gameObject.SetActive(false);
        BeginWorkRoute(workPoint);
    }

    // Draws water at the settlement's centre and carries it to the doors. Needs no ground of its own.
    void SetupWaterCarrier()
    {
        occupation = WaterCarrier;
        gameObject.name += " - " + Profession;
        workPoint = settlement.RingPoint(settlement.AngleOf(transform.position));
        marketPoint = settlement.doors.Length > 0 ? settlement.doors[0] : settlement.RandomPoint();
        carriedGoods = new GameObject("Carried bucket").transform;
        carriedGoods.SetParent(armR != null ? armR : transform, false);
        WorkPart(carriedGoods, PrimitiveType.Cylinder, "Bucket", new Vector3(0f, -0.72f, 0f), new Vector3(0.24f, 0.13f, 0.24f), workWood);
        carriedGoods.gameObject.SetActive(false);
        BeginWorkRoute(workPoint);
    }

    // Tries spots around the ring, outside it first and then inside, until one is clear of buildings,
    // water and other workplaces. stand is where the villager works; spot is where the props go.
    bool FindWorkSpot(float angle, out Vector3 stand, out Vector3 spot, out Quaternion facing)
    {
        for (int attempt = 0; attempt < 12; attempt++)
        {
            float a = angle + (attempt + 1) / 2 * 0.35f * (attempt % 2 == 0 ? 1f : -1f);
            Vector3 ring = settlement.RingPoint(a);
            Vector3 outward = Vector3.ProjectOnPlane(ring - settlement.center, Vector3.up);
            outward = outward.sqrMagnitude > 0.01f ? outward.normalized : Vector3.forward;
            for (int side = 0; side < 2; side++)
            {
                Vector3 direction = side == 0 ? outward : -outward;
                Vector3 p = WorldGround.Snap(ring + direction * 1.3f);
                if (!SpotFree(p)) continue;
                claimedSpots.Add(p);
                stand = ring;
                spot = p;
                facing = Quaternion.LookRotation(direction);
                return true;
            }
        }
        stand = spot = default;
        facing = Quaternion.identity;
        return false;
    }

    static bool SpotFree(Vector3 p)
    {
        if (WaterBodies.InsideWater(p)) return false;
        foreach (Vector3 used in claimedSpots)
            if ((used - p).sqrMagnitude < 5f) return false;
        int count = Physics.OverlapBoxNonAlloc(p + Vector3.up, new Vector3(0.85f, 0.75f, 0.85f), spotHits,
            Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (!(spotHits[i] is TerrainCollider) && spotHits[i].GetComponentInParent<Villager>() == null)
                return false;
        return true;
    }

    void BuildWorkplace()
    {
        switch (occupation)
        {
            case 0:
                MakeTable(workplace, Vector3.zero, 0.8f);
                WorkPart(workplace, PrimitiveType.Cube, "Timber", new Vector3(0f, 0.9f, 0f), new Vector3(1f, 0.12f, 0.3f), workWood);
                break;
            case 1:
                WorkPart(workplace, PrimitiveType.Cube, "Planting bed", Vector3.zero, new Vector3(1.6f, 0.08f, 1.3f), workSoil);
                for (int i = 0; i < 6; i++)
                    WorkPart(growing, PrimitiveType.Sphere, "Vegetables", new Vector3((i % 3 - 1) * 0.45f, 0.2f, (i / 3 - 0.5f) * 0.6f), Vector3.one * 0.35f, workGreen);
                growing.localScale = Vector3.one * 0.15f;
                break;
            case 2:
                WorkPart(workplace, PrimitiveType.Cube, "Planting bed", Vector3.zero, new Vector3(1.6f, 0.08f, 1.3f), workSoil);
                WorkPart(growing, PrimitiveType.Cylinder, "Planted tree trunk", new Vector3(0f, 0.65f, 0f), new Vector3(0.12f, 0.65f, 0.12f), workWood);
                WorkPart(growing, PrimitiveType.Sphere, "Fruit tree canopy", new Vector3(0f, 1.5f, 0f), new Vector3(1.1f, 1.2f, 1.1f), workGreen);
                for (int i = 0; i < 4; i++)
                    WorkPart(growing, PrimitiveType.Sphere, "Fruit", new Vector3(Mathf.Cos(i * 1.57f) * 0.45f, 1.5f, Mathf.Sin(i * 1.57f) * 0.45f), Vector3.one * 0.16f, workWood);
                growing.localScale = Vector3.one * 0.15f;
                break;
            case 3:
                WorkPart(workplace, PrimitiveType.Cylinder, "Chopping stump", new Vector3(0f, 0.25f, 0f), new Vector3(0.5f, 0.25f, 0.5f), workWood);
                WorkPart(workplace, PrimitiveType.Cylinder, "Log", new Vector3(0f, 0.68f, 0f), new Vector3(0.24f, 0.18f, 0.24f), workWood);
                growing.localPosition = new Vector3(0.9f, 0f, 0.2f);
                for (int i = 0; i < 6; i++)
                    WorkPart(growing, PrimitiveType.Cube, "Split firewood", new Vector3((i % 3 - 1) * 0.16f, 0.08f + i / 3 * 0.15f, 0f), new Vector3(0.13f, 0.13f, 0.6f), workWood);
                growing.localScale = new Vector3(1f, 0.2f, 1f);
                break;
            case 4:
                MakeTable(workplace, Vector3.zero, 0.8f);
                WorkPart(workplace, PrimitiveType.Cube, "Bread oven", new Vector3(1.15f, 0.55f, 0f), new Vector3(0.8f, 1.1f, 0.8f), workStone);
                WorkPart(workplace, PrimitiveType.Cube, "Oven mouth", new Vector3(1.15f, 0.5f, -0.41f), new Vector3(0.4f, 0.32f, 0.02f), workSoil);
                growing.localPosition = new Vector3(0f, 0.9f, 0f);
                for (int i = 0; i < 4; i++)
                    WorkPart(growing, PrimitiveType.Capsule, "Loaf", new Vector3((i - 1.5f) * 0.26f, 0f, 0f), new Vector3(0.16f, 0.12f, 0.16f), workBread);
                growing.localScale = Vector3.one * 0.15f;
                break;
            case 5:
                WorkPart(workplace, PrimitiveType.Cylinder, "Wheel stand", new Vector3(0f, 0.3f, 0f), new Vector3(0.3f, 0.3f, 0.3f), workWood);
                WorkPart(workplace, PrimitiveType.Cylinder, "Potter's wheel", new Vector3(0f, 0.62f, 0f), new Vector3(0.6f, 0.03f, 0.6f), workStone);
                growing.localPosition = new Vector3(0f, 0.66f, 0f);
                WorkPart(growing, PrimitiveType.Cylinder, "Clay pot", new Vector3(0f, 0.14f, 0f), new Vector3(0.26f, 0.14f, 0.26f), workClay);
                growing.localScale = new Vector3(1f, 0.15f, 1f);
                break;
        }
    }

    void BuildMerchandise()
    {
        for (int i = 0; i < 3; i++)
        {
            Vector3 at = new Vector3((i - 1) * 0.3f, 0.9f, 0f);
            switch (occupation)
            {
                case 0: if (i == 1) MakeTable(merchandise, new Vector3(0f, 0.85f, 0f), 0.4f); break;
                case 3: WorkPart(merchandise, PrimitiveType.Cube, Product, at, new Vector3(0.12f, 0.12f, 0.45f), workWood); break;
                case 4: WorkPart(merchandise, PrimitiveType.Capsule, Product, at, new Vector3(0.16f, 0.11f, 0.16f), workBread); break;
                case 5: WorkPart(merchandise, PrimitiveType.Cylinder, Product, at + Vector3.up * 0.06f, new Vector3(0.2f, 0.12f, 0.2f), workClay); break;
                default: WorkPart(merchandise, PrimitiveType.Sphere, Product, at, Vector3.one * 0.25f, workGreen); break;
            }
        }
    }

    void BeginWorkRoute(Vector3 target)
    {
        settlement.RouteTo(transform.position, target, route);
        routeIndex = 0;
    }

    bool TickOccupation(float dt)
    {
        // After a night's sleep at home, walk back to whatever was left unfinished.
        if (resumeWork)
        {
            resumeWork = false;
            if (workStage == WorkStage.Working) workStage = WorkStage.GoingToWork;
            else if (workStage == WorkStage.Selling) workStage = WorkStage.GoingToMarket;
            BeginWorkRoute(workStage == WorkStage.GoingToWork ? workPoint : marketPoint);
        }

        if (workStage == WorkStage.GoingToWork || workStage == WorkStage.GoingToMarket)
        {
            if (routeIndex < route.Count)
            {
                if (MoveToward(route[routeIndex], dt)) routeIndex++;
                return true;
            }
            workTimer = 0f;
            if (workStage == WorkStage.GoingToWork) workStage = WorkStage.Working;
            else
            {
                workStage = WorkStage.Selling;
                sellingSince = Time.time;
                if (merchandise != null)
                {
                    carriedGoods.gameObject.SetActive(false);
                    merchandise.gameObject.SetActive(true);
                }
                lastCustomer = null;
            }
        }

        workTimer += dt;
        if (workStage == WorkStage.Working)
        {
            if (workplace != null)
            {
                Vector3 face = workplace.position - transform.position;
                face.y = 0f;
                if (face.sqrMagnitude > 0.01f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(face), 240f * dt);
            }
            float progress = Mathf.Clamp01(workTimer / WorkSeconds[occupation]);
            if (growing != null)
            {
                if (occupation == 3) growing.localScale = new Vector3(1f, Mathf.Lerp(0.2f, 1f, progress), 1f);
                else if (occupation == 5) growing.localScale = new Vector3(1f, Mathf.Lerp(0.15f, 1f, progress), 1f);
                else if (occupation != 0) growing.localScale = Vector3.one * Mathf.Lerp(0.15f, 1f, progress);
            }
            if (progress >= 1f)
            {
                stock = Mathf.Min(stock + Batch[occupation], Batch[occupation] * 2);
                carriedGoods.gameObject.SetActive(true);
                workStage = WorkStage.GoingToMarket;
                if (occupation == WaterCarrier && settlement.doors.Length > 0)
                    marketPoint = settlement.doors[Random.Range(0, settlement.doors.Length)];
                BeginWorkRoute(marketPoint);
            }
        }
        else if (workStage == WorkStage.Selling)
        {
            if (occupation == WaterCarrier)
            {
                // Water is left at a doorstep for the household; no buyer has to walk past.
                if (workTimer >= 3f)
                {
                    stock = 0;
                    sales++;
                    earnings += UnitPrice[occupation];
                    FinishSelling();
                }
                return false;
            }
            if (Time.time >= customerCheck)
            {
                customerCheck = Time.time + 2f;
                // A real passing villager buys a unit; no sales happen without a customer.
                Villager buyer = PassingCustomer();
                if (buyer != null)
                {
                    stock--;
                    sales++;
                    earnings += UnitPrice[occupation];
                    lastCustomer = buyer;
                    if (buyer.chatPartner == null && chatPartner == null) StartChat(buyer, true);
                }
                if (stock <= 0 || Time.time - sellingSince > SellPatience)
                    FinishSelling();
            }
        }
        return false;
    }

    Villager PassingCustomer()
    {
        foreach (Villager buyer in speakers)
        {
            if (buyer == null || buyer == this || buyer == lastCustomer || buyer.Down || buyer.Sleeping ||
                buyer.IsWatch || buyer.role == Role.Shopkeeper || buyer.role == Role.Fisher)
                continue;
            // Workers buy on their way somewhere, not while busy at their own bench or stand.
            if (buyer.occupation >= 0 && (buyer.workStage == WorkStage.Working || buyer.workStage == WorkStage.Selling))
                continue;
            if ((buyer.transform.position - transform.position).sqrMagnitude <= 16f)
                return buyer;
        }
        return null;
    }

    void FinishSelling()
    {
        if (merchandise != null) merchandise.gameObject.SetActive(false);
        carriedGoods.gameObject.SetActive(false);
        if (growing != null)
        {
            if (occupation == 3) growing.localScale = new Vector3(1f, 0.2f, 1f);
            else if (occupation == 5) growing.localScale = new Vector3(1f, 0.15f, 1f);
            else if (occupation != 0) growing.localScale = Vector3.one * 0.15f;
        }
        workStage = WorkStage.GoingToWork;
        BeginWorkRoute(workPoint);
    }

    void AnimateOccupation(bool walking)
    {
        if (occupation < 0 || walking || armR == null || armL == null) return;
        if (workStage == WorkStage.Selling)
        {
            // Beckon passers-by toward the stand.
            float wave = Mathf.Max(0f, Mathf.Sin(Time.time * 1.7f + phase));
            armR.localRotation = Quaternion.Euler(-40f - wave * 50f, 0f, 10f + wave * 10f);
            return;
        }
        if (workStage != WorkStage.Working) return;
        float t = Time.time;
        switch (occupation)
        {
            case 0: // sawing
                armR.localRotation = Quaternion.Euler(-55f + Mathf.Sin(t * 7f) * 30f, 0f, 0f);
                armL.localRotation = Quaternion.Euler(-45f, 0f, -8f);
                break;
            case 3: // axe raised overhead, then a fast fall onto the log
                float cycle = Mathf.Repeat(t * 0.9f, 1f);
                float lift = cycle < 0.7f ? cycle / 0.7f : 1f - (cycle - 0.7f) / 0.3f;
                float swing = Mathf.Lerp(-25f, -165f, Mathf.SmoothStep(0f, 1f, lift));
                armR.localRotation = Quaternion.Euler(swing, 0f, -6f);
                armL.localRotation = Quaternion.Euler(swing + 5f, 0f, 6f);
                break;
            case 4: // kneading, hands pushing in turn
                armR.localRotation = Quaternion.Euler(-60f + Mathf.Sin(t * 4f) * 15f, 0f, 6f);
                armL.localRotation = Quaternion.Euler(-60f - Mathf.Sin(t * 4f) * 15f, 0f, -6f);
                break;
            case 5: // both hands steady on the spinning clay
                armR.localRotation = Quaternion.Euler(-50f + Mathf.Sin(t * 9f) * 3f, 0f, 14f);
                armL.localRotation = Quaternion.Euler(-50f - Mathf.Sin(t * 9f) * 3f, 0f, -14f);
                if (growing != null) growing.localRotation = Quaternion.Euler(0f, t * 240f, 0f);
                break;
            case WaterCarrier: // hand over hand on the well rope
                armR.localRotation = Quaternion.Euler(-120f + Mathf.Sin(t * 3f) * 50f, 0f, 0f);
                armL.localRotation = Quaternion.Euler(-120f - Mathf.Sin(t * 3f) * 50f, 0f, 0f);
                break;
            default: // tending plants, slow reach to the ground
                armR.localRotation = Quaternion.Euler(-55f + Mathf.Sin(t * 3f) * 30f, 0f, 0f);
                armL.localRotation = Quaternion.Euler(-45f, 0f, -8f);
                break;
        }
    }

    string WorkAction()
    {
        switch (workStage)
        {
            case WorkStage.Working: return Tasks[occupation];
            case WorkStage.Selling: return occupation == WaterCarrier ? "Delivering water" : "Selling " + Product + " (" + stock + ")";
            case WorkStage.GoingToMarket: return occupation == WaterCarrier ? "Carrying water" : "Taking " + Product + " to market";
            default: return "Going to work";
        }
    }

    // Tags over nearby villagers, drawn by the HUD in the game's style: a speech line while two villagers
    // talk, otherwise what a worker or a fisher is doing.
    void LateUpdate()
    {
        if (Sleeping || Down) return;
        GameHUD hud = GameHUD.Instance;
        if (hud == null || !visible || Inventory.IsOpen || GameHUD.ConversationPartner == this) return;
        float distance = (PlayerView.Position() - transform.position).sqrMagnitude;
        string speech = CurrentChatLine();
        if (speech != null && distance < 196f)
        {
            hud.ShowWorldTag(transform.position + Vector3.up * 2.3f, FirstName.ToUpperInvariant(), speech);
            return;
        }
        if (distance > 64f) return;
        if (occupation >= 0)
            hud.ShowWorldTag(transform.position + Vector3.up * 2.2f, SpeakerName.ToUpperInvariant() + "  ·  " + earnings + " COINS", WorkAction());
        else if (role == Role.Fisher)
            hud.ShowWorldTag(transform.position + Vector3.up * 2.2f, SpeakerName.ToUpperInvariant() + "  ·  " + fishCaught + " FISH", FisherAction());
    }

    void OnGUI()
    {
        if (Sleeping || Down) return;
        if (GameHUD.Instance != null) return;
        if (occupation < 0 || !visible || Inventory.IsOpen || Camera.main == null ||
            (PlayerView.Position() - transform.position).sqrMagnitude > 64f) return;
        Vector3 p = Camera.main.WorldToScreenPoint(transform.position + Vector3.up * 2.2f);
        if (p.z <= 0f) return;
        GUI.Box(new Rect(p.x - 120f, Screen.height - p.y - 25f, 240f, 54f), SpeakerName + " | Earned " + earnings + " coins\n" + WorkAction());
    }

    Material WorkMaterial(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        Material material = new Material(shader);
        material.color = color;
        workMaterials.Add(material);
        return material;
    }

    void MakeTable(Transform parent, Vector3 origin, float size)
    {
        WorkPart(parent, PrimitiveType.Cube, "Tabletop", origin + Vector3.up * size, new Vector3(1.4f, 0.12f, 0.8f) * size, workWood);
        for (int i = 0; i < 4; i++)
            WorkPart(parent, PrimitiveType.Cube, "Table leg", origin + new Vector3(i % 2 == 0 ? -0.55f : 0.55f, 0.5f, i < 2 ? -0.28f : 0.28f) * size, new Vector3(0.1f, 1f, 0.1f) * size, workWood);
    }

    static void WorkPart(Transform parent, PrimitiveType type, string name, Vector3 position, Vector3 scale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = material;
    }

    void OnDestroy()
    {
        if (workplace != null) Destroy(workplace.gameObject);
        foreach (Material material in workMaterials) if (material != null) Destroy(material);
    }
}
