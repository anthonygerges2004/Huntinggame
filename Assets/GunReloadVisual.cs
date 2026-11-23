using System.Collections.Generic;
using UnityEngine;

/// <summary>Poses the reload prop and exposes the same moving contact to the support hand.</summary>
public sealed class GunReloadVisual : MonoBehaviour
{
    HuntWeapon weapon;
    Transform prop;
    Transform cylinder;
    ShotgunBreak hinged;
    Mesh fixedMesh, movingMesh;
    Vector3 seat;
    bool builtIn;
    public Vector3 SupportContact(Vector3 hold, float progress)
    {
        float reach = HandReach01(progress);
        if (reach <= 0f) return hold;
        Vector3 target = hinged != null ? hinged.LoadingContact : prop.TransformPoint(LoadsSingleRounds(weapon) ?
            new Vector3(-0.008f, -0.008f, 0.016f) : new Vector3(-0.012f, -0.018f, 0f));
        return Vector3.Lerp(hold, target, reach);
    }

    public void Build(HuntWeapon id, Transform supportGrip)
    {
        weapon = id;
        hinged = GetComponent<ShotgunBreak>();
        if (hinged != null)
        {
            hinged.GrabForeend(supportGrip);
            return;
        }
        prop = new GameObject("Reload prop").transform;
        prop.SetParent(transform, false);
        if (LoadsSingleRounds(id))
        {
            bool shell = id == HuntWeapon.Shotgun;
            seat = shell ? new Vector3(0f, -0.012f, 0.095f) : new Vector3(-0.014f, 0.033f, -0.075f);
            MakeRound(prop, Vector3.zero, shell ? 0.010f : 0.006f, 0.060f, shell);
        }
        else if (id == HuntWeapon.Pistol)
        {
            seat = new Vector3(-0.041f, 0.031f, 0.047f);
            cylinder = new GameObject("Cylinder").transform;
            cylinder.SetParent(transform, false);
            ExtractPart(cylinder, new Vector3(-0.019f, 0.011f, 0.049f), new Vector3(0.019f, 0.050f, 0.089f));
            for (int i = 0; i < 6; i++)
            {
                float angle = i * Mathf.PI / 3f;
                MakeRound(prop, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * 0.012f,
                    0.005f, 0.030f, false);
            }
        }
        else
        {
            seat = new Vector3(0f, id == HuntWeapon.SMG ? -0.13f : -0.075f, 0.118f);
            prop.localPosition = seat;
            foreach (Renderer part in GetComponentsInChildren<Renderer>(true))
            {
                string name = part.name.ToLowerInvariant();
                if (!name.Contains("magazine") && !name.EndsWith("_mag")) continue;
                seat = transform.InverseTransformPoint(part.bounds.center);
                prop.localPosition = seat;
                part.transform.SetParent(prop, true);
                builtIn = true;
                break;
            }
            if (!builtIn && id == HuntWeapon.Rifle)
                builtIn = ExtractPart(prop, new Vector3(-0.011f, -0.145f, 0.0785f), new Vector3(0.008f, 0.0048f, 0.190f));
            if (!builtIn && id == HuntWeapon.SMG)
            {
                builtIn = ExtractPart(prop, new Vector3(-0.03f, -0.25f, 0.061f), new Vector3(0.03f, -0.043f, 0.22f));
                if (builtIn)
                {
                    Mesh top = MeshForge.Extrude(MeshForge.RoundedRect(new Vector2(0.074f, -0.069f),
                        new Vector2(0.123f, -0.039f), 0.004f), 0.0155f, 0.002f);
                    MeshForge.Part(prop, "Magazine top", top, MeshForge.BluedSteel, -seat, Quaternion.identity);
                }
            }
            if (!builtIn)
            {
                // A fused model keeps its seated magazine. Only the fresh prop enters the frame.
                Mesh mesh = MeshForge.Extrude(new[] {
                    new Vector2(-0.028f, 0.050f), new Vector2(0.028f, 0.050f),
                    new Vector2(0.028f, -0.035f), new Vector2(0.014f, -0.088f),
                    new Vector2(-0.040f, -0.080f), new Vector2(-0.027f, -0.030f)
                }, 0.016f, 0.003f);
                MeshForge.Part(prop, "Spare magazine", mesh, MeshForge.BluedSteel, Vector3.zero, Quaternion.identity);
            }
        }
        Pose(false, 0f, 1);
    }

    // These meshes have a single textured submesh. Split the authored moving region
    // once and retain its original UVs, normals and transform on both halves.
    bool ExtractPart(Transform pivot, Vector3 min, Vector3 max)
    {
        Transform model = transform.Find("Model");
        MeshFilter filter = model != null ? model.GetComponentInChildren<MeshFilter>() : null;
        if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable ||
            filter.sharedMesh.subMeshCount != 1) return false;
        Mesh original = filter.sharedMesh;
        Vector3[] vertices = original.vertices;
        Matrix4x4 toGun = transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
        Bounds region = new Bounds((min + max) * 0.5f, max - min);
        var inside = new bool[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
            inside[i] = region.Contains(toGun.MultiplyPoint3x4(vertices[i]));
        int[] triangles = original.triangles;
        var body = new List<int>(triangles.Length);
        var moving = new List<int>();
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            var group = inside[a] && inside[b] && inside[c] ? moving : body;
            group.Add(a); group.Add(b); group.Add(c);
        }
        if (moving.Count == 0 || body.Count == 0) return false;
        fixedMesh = Instantiate(original);
        movingMesh = Instantiate(original);
        fixedMesh.SetTriangles(body, 0);
        movingMesh.SetTriangles(moving, 0);
        filter.sharedMesh = fixedMesh;
        Transform part = new GameObject("Moving geometry").transform;
        part.SetParent(filter.transform, false);
        part.gameObject.AddComponent<MeshFilter>().sharedMesh = movingMesh;
        part.gameObject.AddComponent<MeshRenderer>().sharedMaterials = filter.GetComponent<Renderer>().sharedMaterials;
        part.SetParent(pivot, true);
        return true;
    }

    void OnDestroy()
    {
        if (Application.isPlaying) { Destroy(fixedMesh); Destroy(movingMesh); }
        else { DestroyImmediate(fixedMesh); DestroyImmediate(movingMesh); }
    }

    static void MakeRound(Transform parent, Vector3 offset, float radius, float length, bool shell)
    {
        var hull = MeshForge.Lathe(new[] {new Vector2(radius, 0f), new Vector2(radius, length * 0.90f),
            new Vector2(radius * 0.88f, length)}, 14);
        MeshForge.Part(parent, "Round", hull, shell ?
            MeshForge.Lit("Reload shell", new Color(0.48f, 0.065f, 0.035f), 0.35f) : MeshForge.Brass, offset, Quaternion.identity);
        if (shell)
            MeshForge.Part(parent, "Brass rim", MeshForge.Lathe(new[] {new Vector2(radius * 1.10f, -0.002f),
                new Vector2(radius * 1.10f, 0.002f), new Vector2(radius, 0.012f)}, 14),
                MeshForge.Brass, offset, Quaternion.identity);
    }

    public void Pose(bool reloading, float progress, int count, float open = 0f)
    {
        if (hinged != null)
        {
            hinged.SetOpen(open, Ease(Mathf.InverseLerp(0.42f, 0.68f, progress)));
            return;
        }
        Vector3 offset;
        bool visible;
        float away;
        if (LoadsSingleRounds(weapon))
        {
            float cycles = ShellCycles(progress, count);
            float phase = cycles - Mathf.Floor(cycles);
            // The hand goes down empty and returns with a shell on each pass.
            away = phase < 0.45f ? Ease(phase / 0.45f) : 1f - Ease((phase - 0.45f) / 0.50f);
            offset = new Vector3(-0.075f, -0.14f, -0.105f) * away;
            visible = phase >= 0.44f && phase < 0.95f;
        }
        else
        {
            away = Removal01(progress);
            offset = (weapon == HuntWeapon.Pistol ? new Vector3(-0.11f, -0.15f, -0.13f) :
                new Vector3(-0.08f, -0.155f, -0.06f)) * away;
            visible = progress >= 0.43f && progress < 0.78f;
        }
        prop.localPosition = seat + (reloading ? offset : Vector3.zero);
        prop.localRotation = Quaternion.Euler(0f, 0f, reloading ? -14f * away : 0f);
        if (cylinder != null)
            cylinder.localPosition = Vector3.left * (reloading ? HandReach01(progress) * 0.041f : 0f);
        prop.gameObject.SetActive(builtIn || (reloading && visible));
    }

    static float Ease(float value) => Mathf.SmoothStep(0f, 1f, value);
    static float ShellCycles(float progress, int count) => Mathf.InverseLerp(0.16f, 0.82f, progress) * Mathf.Max(1, count);
    public static bool LoadsSingleRounds(HuntWeapon id) => id == HuntWeapon.Shotgun || id == HuntWeapon.Sniper;
    public static int SeatedCount(HuntWeapon id, float progress, int count) => LoadsSingleRounds(id)
        ? Mathf.Min(count, Mathf.FloorToInt(ShellCycles(progress, count) + 0.05f)) : (progress >= 0.78f ? 1 : 0);
    public static float HandReach01(float progress) =>
        Ease(progress / 0.16f) * (1f - Ease((progress - 0.82f) / 0.18f));

    public static float Removal01(float progress) =>
        Ease(Mathf.InverseLerp(0.16f, 0.38f, progress)) * (1f - Ease(Mathf.InverseLerp(0.52f, 0.78f, progress)));
}
