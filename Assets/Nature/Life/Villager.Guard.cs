using System.Collections.Generic;
using UnityEngine;

public partial class Villager
{
    const float ChaseSpeed = 5.4f, EscortSpeed = 1.85f;
    bool chasing, returning;
    Vector3 lastSeen, routeGoal;
    float lostAt, holdUntil, lastProgress, retryAfter, nextRoute, nextCatch;
    readonly List<Vector3> watchRoute = new List<Vector3>();
    readonly Queue<Vector3> footsteps = new Queue<Vector3>();
    Vector3 lastFootstep;
    int watchStep;
    readonly RaycastHit[] watchHits = new RaycastHit[24];

    void Face(Vector3 target, float dt)
    {
        Vector3 dir = Vector3.ProjectOnPlane(target - transform.position, Vector3.up);
        if (dir.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), 300f * dt);
    }

    static float FlatDistance(Vector3 a, Vector3 b) => Vector3.ProjectOnPlane(a - b, Vector3.up).magnitude;

    bool Sees(Transform player)
    {
        Vector3 eyes = transform.position + Vector3.up * 1.55f;
        Vector3 sight = player.position + Vector3.up * 0.35f - eyes;
        if (sight.magnitude > 23f || (sight.magnitude > 4f && Vector3.Dot(transform.forward, sight.normalized) < -0.1f)) return false;
        int count = Physics.RaycastNonAlloc(eyes, sight.normalized, watchHits, sight.magnitude,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (!watchHits[i].transform.IsChildOf(transform) && !watchHits[i].transform.IsChildOf(player) &&
                !(RideableHorse.Mounted != null && watchHits[i].transform.IsChildOf(RideableHorse.Mounted.transform))) return false;
        return count < watchHits.Length;
    }

    internal bool CanCatch(Transform player) => IsWatch && isActiveAndEnabled && !Down &&
        FlatDistance(transform.position, player.position) <= 1.35f &&
        Mathf.Abs(player.position.y - transform.position.y) < (RideableHorse.IsRiding ? 3f : 2.1f) && Sees(player);

    bool TickGuardDuty(float dt)
    {
        bool escorting = CastleMarket.IsEscort(this);
        if (!CastleMarket.Wanted && !escorting && !returning && !chasing) return false;
        Transform player = PlayerView.Body();
        if (player == null || (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead))
        {
            if (escorting) FinishEscort(false);
            return false;
        }
        if (dt <= 0f || GamePause.Active) return escorting || chasing;
        if (escorting) { TickEscort(player, dt); return true; }
        if (!CastleMarket.InCustody && CastleMarket.Wanted && Time.time >= retryAfter && Sees(player))
        {
            if (!chasing)
            {
                if (GameHUD.ConversationPartner == this) GameHUD.Instance.EndConversation();
                Inventory.Instance?.ShowNotice("Guard: Halt! You're wanted for killing a villager.");
                nextRoute = 0f;
            }
            chasing = true;
            returning = false;
            lastSeen = player.position;
            lastSeen.y = transform.position.y;
            lostAt = Time.time + 5f;
            if (Time.time >= nextCatch && CastleMarket.Catch(this, player))
            {
                holdUntil = Time.time + 2.3f;
                lastProgress = holdUntil;
                footsteps.Clear();
                lastFootstep = transform.position;
                footsteps.Enqueue(lastFootstep);
                const string charge = "You're under arrest for killing a villager. Come with me to the castle jail.";
                Inventory.Instance?.ShowNotice("Guard: " + charge);
                VillageSpeech.Say(charge);
                Face(player.position, dt);
                Animate(false, dt);
                return true;
            }
        }
        if (chasing && (!CastleMarket.Wanted || CastleMarket.InCustody || Time.time > lostAt))
        {
            returning = true;
            chasing = false;
            nextRoute = 0f;
        }
        if (chasing)
        {
            bool moved = WalkWatchRoute(lastSeen, ChaseSpeed, dt, player);
            Animate(moved, dt, true);
            return true;
        }
        if (!returning) return false;
        Vector3 post = role == Role.Patrol && path != null && path.Length > 0 ? path[pathIndex] : restSpot;
        if (FlatDistance(transform.position, post) > 0.6f)
        {
            Animate(WalkWatchRoute(post, walkSpeed, dt, player), dt);
            return true;
        }
        returning = false;
        if (role == Role.Guard) transform.rotation = postFacing;
        return false;
    }

    Quaternion postFacing;
    internal bool PrepareEscort(Vector3 threshold, Transform player)
    {
        FindWatchRoute(transform.position, threshold, player);
        watchStep = 0;
        routeGoal = threshold;
        nextRoute = Time.time + 0.55f;
        nextCatch = Time.time + 1f;
        return watchRoute.Count != 0;
    }

    void TickEscort(Transform player, float dt)
    {
        if (Time.time < holdUntil) { Face(player.position, dt); Animate(false, dt); return; }
        Vector3 intake = CastleMarket.Intake;
        bool atDoor = FlatDistance(transform.position, intake) < 0.55f;
        if (atDoor && Vector3.Distance(player.position, intake) < 2.6f) { FinishEscort(true); return; }
        bool moving = !atDoor && FlatDistance(player.position, transform.position) < 2.8f &&
            WalkWatchRoute(intake, EscortSpeed, dt, player);
        Animate(moving, dt);
        if (FlatDistance(transform.position, lastFootstep) >= 0.35f)
        {
            lastFootstep = transform.position;
            footsteps.Enqueue(lastFootstep);
        }
        Vector3 before = player.position;
        if (footsteps.Count > 0 && (atDoor || FlatDistance(before, transform.position) > 1.15f))
        {
            Vector3 next = footsteps.Peek();
            Vector3 direction = Vector3.ProjectOnPlane(next - before, Vector3.up);
            if (direction.magnitude < 0.15f) footsteps.Dequeue();
            else
            {
                Vector3 step = Vector3.ClampMagnitude(direction, 2.35f * dt);
                var controller = player.GetComponent<CharacterController>();
                if (controller != null && controller.enabled) controller.Move(step + Vector3.down * (2f * dt));
                else player.position += step;
                player.rotation = Quaternion.RotateTowards(player.rotation, Quaternion.LookRotation(direction), 240f * dt);
            }
        }
        if (moving || FlatDistance(before, player.position) > 0.001f) lastProgress = Time.time;
        if (Time.time - lastProgress > 5f)
        {
            Inventory.Instance?.ShowNotice("The escort lost contact. You're still wanted.");
            FinishEscort(false);
        }
    }

    void FinishEscort(bool arrived)
    {
        VillageSpeech.Stop();
        CastleMarket.EndEscort(this, arrived);
        chasing = false;
        returning = true;
        retryAfter = Time.time + 3f;
        nextRoute = 0f;
        footsteps.Clear();
    }

    bool WalkWatchRoute(Vector3 goal, float speed, float dt, Transform player)
    {
        Vector3 from = transform.position;
        goal = WorldGround.Snap(goal);
        bool changed = FlatDistance(routeGoal, goal) > 1f;
        if (Time.time >= nextRoute && (changed || watchStep >= watchRoute.Count || nextRoute == 0f))
        {
            routeGoal = goal;
            watchStep = 0;
            nextRoute = Time.time + 0.55f;
            FindWatchRoute(from, goal, player);
        }
        if (watchStep >= watchRoute.Count) return false;
        Vector3 target = watchRoute[watchStep];
        Vector3 step = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(target - from, Vector3.up), speed * dt);
        if (step.sqrMagnitude < 0.000001f) { watchStep++; return false; }
        Vector3 next = WorldGround.Snap(from + step);
        if (!ClearPassage(from, next, player)) { watchStep = watchRoute.Count; return false; }
        Face(target, dt);
        transform.position = next;
        if (FlatDistance(next, target) < 0.12f) watchStep++;
        return true;
    }

    bool ClearPassage(Vector3 from, Vector3 to, Transform player)
    {
        Vector3 delta = to - from;
        if (delta.sqrMagnitude < 0.000001f) return true;
        int count = Physics.CapsuleCastNonAlloc(from + Vector3.up * 0.55f, from + Vector3.up * 1.45f,
            0.32f, delta.normalized, watchHits, delta.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Transform hit = watchHits[i].transform;
            if (hit.IsChildOf(player) || hit.GetComponentInParent<Villager>() != null ||
                (RideableHorse.Mounted != null && hit.IsChildOf(RideableHorse.Mounted.transform))) continue;
            return false;
        }
        return count < watchHits.Length;
    }

    // Castle scenes use ordinary colliders and terrain. Search around solid corners only
    // when the direct walking corridor is obstructed, then follow the resulting waypoints.
    void FindWatchRoute(Vector3 from, Vector3 goal, Transform player)
    {
        watchRoute.Clear();
        if (ClearPassage(from, goal, player)) { watchRoute.Add(goal); return; }
        const float spacing = 1.5f;
        var open = new List<Vector2Int> { Vector2Int.zero };
        var distance = new Dictionary<Vector2Int, float> { [Vector2Int.zero] = 0f };
        var parent = new Dictionary<Vector2Int, Vector2Int>();
        var closed = new HashSet<Vector2Int>();
        Vector3 Point(Vector2Int key) => from + new Vector3(key.x * spacing, 0f, key.y * spacing);
        while (open.Count > 0 && closed.Count < 320)
        {
            int best = 0;
            float lowest = float.PositiveInfinity;
            for (int i = 0; i < open.Count; i++)
            {
                float cost = distance[open[i]] + FlatDistance(Point(open[i]), goal);
                if (cost < lowest) { best = i; lowest = cost; }
            }
            Vector2Int node = open[best];
            open.RemoveAt(best);
            closed.Add(node);
            Vector3 here = WorldGround.Snap(Point(node));
            if (node != Vector2Int.zero && ClearPassage(here, goal, player))
            {
                watchRoute.Add(goal);
                while (node != Vector2Int.zero) { watchRoute.Add(Point(node)); node = parent[node]; }
                watchRoute.Reverse();
                return;
            }
            for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
            {
                var neighbour = node + new Vector2Int(x, z);
                if (closed.Contains(neighbour)) continue;
                float cost = distance[node] + (x != 0 && z != 0 ? 1.4142f : 1f) * spacing;
                if (distance.TryGetValue(neighbour, out float old) && old <= cost) continue;
                if (!ClearPassage(here, WorldGround.Snap(Point(neighbour)), player)) continue;
                if (!distance.ContainsKey(neighbour)) open.Add(neighbour);
                parent[neighbour] = node;
                distance[neighbour] = cost;
            }
        }
    }
}
