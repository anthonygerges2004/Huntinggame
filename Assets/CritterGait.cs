using UnityEngine;

/// <summary>
/// A short walk cycle on LegFL, LegFR, LegHL and LegHR. Rabbits hop; the others trot.
/// </summary>
public class CritterGait : MonoBehaviour
{
    public float amplitude = 22f;
    public bool hop;

    Transform[] legs;
    Quaternion[] rest;
    Transform[] knees;
    Transform head;
    Quaternion headRest;
    Transform[] hopParts;
    Vector3[] hopRest;
    Animal animal;
    Vector3 last;
    float phase;
    float idlePhase;
    bool ready;

    void Start()
    {
        animal = GetComponent<Animal>();
        string[] names = { "LegFL", "LegFR", "LegHL", "LegHR" };
        legs = new Transform[4];
        rest = new Quaternion[4];
        knees = new Transform[4];
        for (int i = 0; i < names.Length; i++)
        {
            Transform leg = transform.Find(names[i]);
            legs[i] = leg;
            if (leg == null)
                continue;
            rest[i] = leg.localRotation;
            knees[i] = leg.Find("Knee");
        }

        last = transform.position;
        phase = Random.Range(0f, Mathf.PI * 2f);
        idlePhase = phase;
        head = transform.Find("Head");
        if (head != null)
            headRest = head.localRotation;
        if (hop)
        {
            hopParts = new[] { transform.Find(GroundCritterVisual.BodyName), head, transform.Find("Tail"),
                legs[0], legs[1], legs[2], legs[3] };
            hopRest = new Vector3[hopParts.Length];
            for (int i = 0; i < hopParts.Length; i++)
                if (hopParts[i] != null)
                    hopRest[i] = hopParts[i].localPosition;
        }
        ready = true;
    }

    void LateUpdate()
    {
        if (!ready || (animal != null && animal.Dead))
            return;

        Vector3 now = transform.position;
        float moved = Vector3.Distance(new Vector3(now.x, 0f, now.z), new Vector3(last.x, 0f, last.z));
        last = now;
        float stride = Mathf.Clamp01(moved / Mathf.Max(0.0008f, Time.deltaTime) / 1.4f);
        phase = Mathf.Repeat(phase + Mathf.Min(moved * (hop ? 15f : 11f),
            Time.deltaTime * (hop ? 24f : 19f)), 2f * Mathf.PI);
        idlePhase += Time.deltaTime * 1.42f;

        float lead = Mathf.Sin(phase);
        float lift = -Mathf.Cos(phase);
        Swing(0, hop ? -lead : lead, hop ? -lift : lift, stride);
        Swing(1, -lead, -lift, stride);
        Swing(2, hop ? lead : -lead, hop ? lift : -lift, stride);
        Swing(3, lead, lift, stride);
        if (hopParts != null)
        {
            float height = Mathf.Max(0f, lead) * .068f * stride;
            for (int i = 0; i < hopParts.Length; i++)
                if (hopParts[i] != null)
                    hopParts[i].localPosition = hopRest[i] + Vector3.up * height;
        }
        if (head != null)
        {
            bool rooting = animal != null && (animal.quarry == QuarryKind.Pig || animal.quarry == QuarryKind.Boar);
            float idle = Mathf.Sin(idlePhase);
            float pitch = rooting ? 5f + 7f * idle : 1.8f * idle;
            head.localRotation = headRest * Quaternion.Euler(Mathf.Lerp(pitch, 2.5f * lead, stride),
                (1f - stride) * 3f * Mathf.Sin(idlePhase * .63f), 0f);
        }
    }

    void Swing(int index, float wave, float lift, float stride)
    {
        Transform leg = legs[index];
        if (leg == null)
            return;

        float swing = wave * amplitude * stride;
        if (hop && index >= 2)
            swing *= 1.35f;
        leg.localRotation = rest[index] * Quaternion.Euler(swing, 0f, 0f);
        if (knees[index] != null)
            knees[index].localRotation = Quaternion.Euler(Mathf.Max(0f, lift) * amplitude * .8f * stride, 0f, 0f);
    }
}
