using HuntingGame.Wounds;
using UnityEngine;

/// <summary>
/// A thrown axe in flight: physics, wounding an animal it hits, then lying where it lands until the player
/// walks over to pick it up.
/// </summary>
public class ThrownAxe : MonoBehaviour
{
    public float pickupRange = 3.5f;

    Rigidbody body;
    bool landed;
    float age;

    /// <summary>Throws the axe with a starting velocity and spin.</summary>
    public void Launch(Vector3 velocity, Vector3 spin)
    {
        BoxCollider flightCollider = AddCollider();

        body = gameObject.AddComponent<Rigidbody>();
        body.mass = 1.5f;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.linearVelocity = velocity;
        body.maxAngularVelocity = Mathf.Max(7f, spin.magnitude);
        body.angularVelocity = spin;

        IgnorePlayer(flightCollider);
    }

    BoxCollider AddCollider()
    {
        Collider[] existing = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < existing.Length; i++)
        {
            existing[i].enabled = false;
            Destroy(existing[i]);
        }

        Bounds local = new Bounds(Vector3.zero, Vector3.zero);
        bool any = false;
        MeshFilter[] filters = GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < filters.Length; i++)
        {
            if (filters[i].sharedMesh == null)
                continue;

            Bounds b = filters[i].sharedMesh.bounds;
            Transform t = filters[i].transform;
            for (int c = 0; c < 8; c++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3(
                    (c & 1) == 0 ? -1f : 1f,
                    (c & 2) == 0 ? -1f : 1f,
                    (c & 4) == 0 ? -1f : 1f));
                Vector3 point = transform.InverseTransformPoint(t.TransformPoint(corner));
                if (!any)
                {
                    local = new Bounds(point, Vector3.zero);
                    any = true;
                }
                else
                {
                    local.Encapsulate(point);
                }
            }
        }

        BoxCollider box = gameObject.AddComponent<BoxCollider>();
        if (any)
        {
            box.center = local.center;
            box.size = Vector3.Max(local.size, Vector3.one * 0.05f);
        }
        return box;
    }

    void IgnorePlayer(BoxCollider mine)
    {
        if (PlayerHealth.Instance == null)
            return;


        Collider[] player = PlayerHealth.Instance.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < player.Length; i++)
        {
            if (player[i] != null)
                Physics.IgnoreCollision(mine, player[i]);
        }
    }

    void OnCollisionEnter(Collision collision)
    {
        HitSomething(collision.collider);
    }

    void OnTriggerEnter(Collider other)
    {
        if (!landed && other.GetComponentInParent<Animal>() != null)
            HitSomething(other);
    }

    void HitSomething(Collider other)
    {
        if (landed)
            return;

        landed = true;

        Animal animal = other.GetComponentInParent<Animal>();
        if (animal != null)
        {
            if (WoundPool.Current != null)
            {
                bool heavy = animal.HeavyShot;
                WoundPool.Current.Mark(transform.position, heavy);
            }

            animal.Hit();
            Debug.Log("Axe hit " + animal.kind + "!");
        }

        if (body != null)
        {
            body.linearVelocity *= 0.15f;
            body.angularVelocity *= 0.15f;
        }
    }

    void Update()
    {
        age += Time.deltaTime;

        if (transform.position.y < -200f)
        {
            ReturnToPlayer();
            return;
        }

        if (!landed || age < 0.45f || !InPickupRange())
            return;

        ReturnToPlayer();
    }

    bool InPickupRange()
    {
        Vector3 from = PlayerPickupPoint();
        Vector3 to = transform.position;
        if (Mathf.Abs(from.y - to.y) > 2.5f) return false;
        from.y = 0f;
        to.y = 0f;
        return Vector3.Distance(from, to) <= pickupRange;
    }

    static Vector3 PlayerPickupPoint()
    {
        if (PlayerHealth.Instance != null)
            return PlayerHealth.Instance.transform.position;
        if (CameraViewSwitcher.Instance != null)
            return CameraViewSwitcher.Instance.transform.position;
        Camera cam = Camera.main;
        return cam != null ? cam.transform.position : Vector3.zero;
    }

    void ReturnToPlayer()
    {
        if (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead) return;
        if (Inventory.IsOpen) return;
        if (AxeSwing.Instance != null)
            AxeSwing.Instance.GiveBack();
        else
            AxeSwing.HasAxe = true;
        Destroy(gameObject);
    }

    void OnGUI()
    {
        if (age < 0.4f || !InPickupRange())
            return;

        ScreenText.Centered("Walk over the axe to pick it up", Screen.height * 0.5f + 60f * ScreenText.Scale);
    }
}
