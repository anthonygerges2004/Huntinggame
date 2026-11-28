using HuntingGame.Wounds;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace HuntingGame.Ballistics
{
    public class BallisticsGun : MonoBehaviour, IBallistics
    {
        static readonly ProfilerMarker FireMarker = new ProfilerMarker("HuntingGame.Ballistics");

        public static BallisticsGun Current { get; private set; }

        [SerializeField] BallisticsSettings settings;
        [SerializeField] LayerMask blocks = ~0;

        class Pellet
        {
            public bool active;
            public Vector3 position;
            public Vector3 velocity;
            public float power;
            public float traveled;
            public float range;
            public Transform ignore;
            public Transform visual;
            public HashSet<Animal> shotHits;
        }

        int maxHits;
        Pellet[] pellets;
        int activeCount;
        int poolCount;
        float muzzleSpeed = 360f;
        float gravity = 9.81f;
        float drag = 0.65f;
        float pelletRadius = 0.02f;
        Material leadMaterial;
        BulletImpactPool impacts;

        void Awake()
        {
            if (Current != null && Current != this)
            {
                enabled = false;
                return;
            }

            Current = this;
            impacts = GetComponent<BulletImpactPool>();
            if (impacts == null) impacts = gameObject.AddComponent<BulletImpactPool>();
            if (settings == null)
                settings = ScriptableObject.CreateInstance<BallisticsSettings>();

            int count = settings.maxHits < 8 ? 8 : settings.maxHits;
            maxHits = count;
            muzzleSpeed = settings.muzzleSpeed < 40f ? 360f : settings.muzzleSpeed;
            gravity = settings.gravity < 0f ? 9.81f : settings.gravity;
            drag = settings.drag < 0f ? 0f : settings.drag;
            pelletRadius = settings.pelletRadius < 0.005f ? 0.02f : settings.pelletRadius;
            if (blocks.value == 0)
                blocks = ~0;

            poolCount = 32;
            pellets = new Pellet[poolCount];
            leadMaterial = MakeLeadMaterial();
            for (int i = 0; i < poolCount; i++)
            {
                Pellet pellet = new Pellet();
                pellet.visual = MakePellet(i);
                pellets[i] = pellet;
            }
        }

        void OnDestroy()
        {
            if (Current == this)
                Current = null;

            if (leadMaterial == null)
                return;

            if (Application.isPlaying)
                Destroy(leadMaterial);
            else
                DestroyImmediate(leadMaterial);
            leadMaterial = null;
        }

        void Update()
        {
            if (activeCount == 0)
                return;

            FireMarker.Begin();
            StepPellets(Time.deltaTime);
            FireMarker.End();
        }

        public void Fire(
            Vector3 origin,
            Vector3 forward,
            Vector3 up,
            Vector3 right,
            float spread,
            float range,
            int pelletsToFire,
            Transform ignore)
        {
            Fire(origin, forward, up, right, spread, range, pelletsToFire, ignore, 1f);
        }

        public void Fire(Vector3 origin, Vector3 forward, Vector3 up, Vector3 right, float spread, float range, int pelletsToFire, Transform ignore, float power)
        {
            FireMarker.Begin();
            var shotHits = new HashSet<Animal>();
            int count = pelletsToFire < 1 ? 1 : pelletsToFire;
            if (count > poolCount)
                count = poolCount;
            if (range < 2f)
                range = 2f;

            for (int i = 0; i < count; i++)
            {
                Vector3 direction = forward;
                direction += up * Random.Range(-spread, spread) / 100f;
                direction += right * Random.Range(-spread, spread) / 100f;
                if (direction.sqrMagnitude < 0.0001f)
                    continue;

                direction.Normalize();
                Pellet pellet = TakePellet();
                pellet.power = power;
                pellet.active = true;
                pellet.position = origin;
                pellet.shotHits = shotHits;
                pellet.velocity = direction * muzzleSpeed;
                pellet.traveled = 0f;
                pellet.range = range;
                pellet.ignore = ignore;
                pellet.visual.position = pellet.position;
                pellet.visual.gameObject.SetActive(true);
                activeCount++;
            }

            FireMarker.End();
        }

        void StepPellets(float dt)
        {
            if (dt < 0.0001f)
                return;
            while (dt > 0f)
            {
                float step = Mathf.Min(dt, 0.05f);
                AdvancePellets(step);
                dt -= step;
            }
        }

        void AdvancePellets(float dt)
        {

            float damp = drag * dt;
            if (damp > 0.5f)
                damp = 0.5f;

            for (int i = 0; i < poolCount; i++)
            {
                Pellet pellet = pellets[i];
                if (!pellet.active)
                    continue;

                pellet.velocity -= pellet.velocity * damp;
                pellet.velocity.y -= gravity * dt;

                Vector3 step = pellet.velocity * dt;
                float distance = step.magnitude;
                if (distance < 0.0001f)
                {
                    Stop(pellet);
                    continue;
                }

                float remain = pellet.range - pellet.traveled;
                if (distance > remain)
                    distance = remain;

                Vector3 direction = step / step.magnitude;
                bool solidHit = Cast(pellet.position, direction, distance, pellet.ignore, out RaycastHit hit);
                float surfaceDistance = solidHit ? hit.distance : distance;
                if (WaterBodies.SegmentSurface(pellet.position, pellet.position + direction * surfaceDistance,
                    out Vector3 waterHit, out _))
                {
                    impacts.Play(waterHit, Vector3.up, true);
                    Stop(pellet);
                    continue;
                }
                if (solidHit)
                {
                    if (hit.collider.GetComponentInParent<LakeWater>() != null
                        || hit.collider.GetComponentInParent<RiverWater>() != null)
                    {
                        impacts.Play(hit.point, Vector3.up, true);
                        Stop(pellet);
                        continue;
                    }
                    Debug.DrawLine(pellet.position, hit.point, Color.green, 0.35f);
                    Resolve(hit, direction, pellet.velocity.magnitude, pellet.shotHits, pellet.power);
                    Stop(pellet);
                    continue;
                }

                pellet.position += direction * distance;
                pellet.traveled += distance;
                pellet.visual.position = pellet.position;
                Debug.DrawLine(pellet.position - direction * distance, pellet.position, Color.yellow, 0.2f);

                if (pellet.traveled >= pellet.range - 0.05f)
                    Stop(pellet);
            }
        }

        void Resolve(RaycastHit hit, Vector3 direction, float speed, HashSet<Animal> shotHits, float power)
        {
            Villager villager = hit.collider.GetComponentInParent<Villager>();
            if (villager != null) { villager.Hurt(); return; }
            bool heavy = false;
            bool bled = false;
            if (hit.collider.GetComponentInParent<HarvestableTree>() == null)
            {
                Animal animal = hit.collider.GetComponentInParent<Animal>();
                if (animal != null && !animal.Dead && shotHits.Count < maxHits && shotHits.Add(animal))
                {
                    bled = true;
                    heavy = animal.HeavyShot;
                    animal.Hit(direction, hit.point, hit.normal, power);
                    PushBody(animal, direction, speed);
                }
            }

            // Blood only where a living animal was actually struck. Ground, rocks and trees stay clean.
            if (bled && WoundPool.Current != null)
                WoundPool.Current.Mark(hit.point, heavy);
            if (!bled && hit.collider.GetComponentInParent<Animal>() == null
                && hit.collider.GetComponentInParent<AnimalCarcass>() == null)
                impacts.Play(hit.point, hit.normal, false, power);
        }

        static void PushBody(Animal animal, Vector3 direction, float speed)
        {
            if (animal == null)
                return;

            Rigidbody body = animal.GetComponent<Rigidbody>();
            if (body == null || body.isKinematic)
                return;

            float kick = speed * 0.02f;
            if (kick < 2.5f)
                kick = 2.5f;
            if (kick > 9f)
                kick = 9f;
            body.linearVelocity = direction * kick + Vector3.down * 1.4f;
            body.angularVelocity = Vector3.Cross(Vector3.up, direction) * 8f;
        }

        bool Cast(Vector3 start, Vector3 direction, float distance, Transform ignore, out RaycastHit hit)
        {
            hit = default;
            float nearest = float.PositiveInfinity;
            int count = Physics.SphereCastNonAlloc(start, pelletRadius, direction, collisionHits,
                distance, blocks, QueryTriggerInteraction.Ignore);
            RaycastHit[] results = collisionHits;
            // A saturated buffer is unordered; use the full result to avoid missing the nearest wall.
            if (count == collisionHits.Length)
            {
                results = Physics.SphereCastAll(start, pelletRadius, direction, distance, blocks, QueryTriggerInteraction.Ignore);
                count = results.Length;
            }
            for (int i = 0; i < count; i++)
            {
                RaycastHit candidate = results[i];
                if (ignore != null && (candidate.transform == ignore || candidate.transform.IsChildOf(ignore)))
                    continue;
                if (candidate.distance >= nearest)
                    continue;
                nearest = candidate.distance;
                hit = candidate;
            }
            return nearest < float.PositiveInfinity;
        }

        readonly RaycastHit[] collisionHits = new RaycastHit[64];

        Pellet TakePellet()
        {
            for (int i = 0; i < poolCount; i++)
            {
                if (!pellets[i].active)
                    return pellets[i];
            }

            Stop(pellets[0]);
            return pellets[0];
        }

        void Stop(Pellet pellet)
        {
            if (!pellet.active)
                return;

            pellet.active = false;
            pellet.shotHits = null;
            pellet.visual.gameObject.SetActive(false);
            activeCount--;
            if (activeCount < 0)
                activeCount = 0;
        }

        Transform MakePellet(int index)
        {
            GameObject mark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            mark.name = "Lead" + index;
            mark.transform.SetParent(transform, false);
            mark.transform.localScale = Vector3.one * 0.045f;
            Collider solid = mark.GetComponent<Collider>();
            if (solid != null)
            {
                solid.enabled = false;
                Destroy(solid);
            }

            Renderer renderer = mark.GetComponent<Renderer>();
            if (renderer != null && leadMaterial != null)
            {
                renderer.sharedMaterial = leadMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            mark.SetActive(false);
            return mark.transform;
        }

        static Material MakeLeadMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            if (shader == null)
                return null;

            Color lead = new Color(0.12f, 0.12f, 0.13f, 1f);
            Material material = new Material(shader);
            material.color = lead;
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", lead);
            return material;
        }
    }
}
