using System.Collections.Generic;
using UnityEngine;

/// <summary>A closed, UV-mapped surface lofted through anatomical cross sections along local Z.</summary>
internal sealed class CritterContour
{
    // Each station gives its distance along the spine, half-width, lower outline and upper outline.
    readonly Vector4[] stations;
    Mesh mesh;

    public CritterContour(params Vector4[] stations)
    {
        this.stations = stations;
    }

    public Mesh Surface
    {
        get
        {
            if (mesh == null)
                mesh = Build();
            return mesh;
        }
    }

    Mesh Build()
    {
        const int sides = 24;
        const int subdivisions = 3;
        const int row = sides + 1;
        int lastRing = (stations.Length - 1) * subdivisions;
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var indices = new List<int>();
        for (int ring = 0; ring <= lastRing; ring++)
        {
            int i = Mathf.Min(ring / subdivisions, stations.Length - 2);
            float t = (ring - i * subdivisions) / (float)subdivisions;
            Vector4 section = Interpolate(i, t);
            float u = Mathf.InverseLerp(stations[0].x, stations[stations.Length - 1].x, section.x);
            for (int j = 0; j <= sides; j++)
            {
                float v = j / (float)sides;
                float angle = (j % sides) * (2f * Mathf.PI / sides);
                vertices.Add(new Vector3(section.y * Mathf.Sin(angle),
                    Mathf.Lerp(section.z, section.w, 0.5f - 0.5f * Mathf.Cos(angle)), section.x));
                uv.Add(new Vector2(u, v));
                if (ring == lastRing || j == sides)
                    continue;
                int a = ring * row + j;
                indices.Add(a); indices.Add(a + 1); indices.Add(a + row);
                indices.Add(a + 1); indices.Add(a + row + 1); indices.Add(a + row);
            }
        }

        var normals = new List<Vector3>(vertices.Count + 2);
        for (int ring = 0; ring <= lastRing; ring++)
        {
            for (int j = 0; j <= sides; j++)
            {
                Vector3 around = vertices[ring * row + (j + 1) % sides] -
                    vertices[ring * row + (j + sides - 1) % sides];
                Vector3 along = vertices[Mathf.Min(lastRing, ring + 1) * row + j] -
                    vertices[Mathf.Max(0, ring - 1) * row + j];
                normals.Add(Vector3.Cross(around, along).normalized);
            }
        }
        for (int end = 0; end < 2; end++)
        {
            int start = end * lastRing * row;
            int center = vertices.Count;
            vertices.Add((vertices[start] + vertices[start + sides / 2]) * 0.5f);
            normals.Add(end == 0 ? Vector3.back : Vector3.forward);
            uv.Add(new Vector2(end, 0.5f));
            for (int j = 0; j < sides; j++)
            {
                indices.Add(center); indices.Add(start + j + 1 - end); indices.Add(start + j + end);
            }
        }
        var result = new Mesh { name = "Wildlife contour" };
        result.SetVertices(vertices);
        result.SetNormals(normals);
        result.SetUVs(0, uv);
        result.SetTriangles(indices, 0);
        return result;
    }

    Vector4 Interpolate(int i, float t)
    {
        Vector4 a = stations[i], b = stations[i + 1];
        Vector4 before = stations[Mathf.Max(0, i - 1)], after = stations[Mathf.Min(stations.Length - 1, i + 2)];
        float length = b.x - a.x;
        Vector4 incoming = (b - before) * (length / (b.x - before.x));
        Vector4 outgoing = (after - a) * (length / (after.x - a.x));
        Vector4 p = Vector4.Lerp(a, b, t * t * (3f - 2f * t))
            + t * (1f - t) * ((1f - t) * incoming - t * outgoing);
        p.x = Mathf.Lerp(a.x, b.x, t);
        p.y = Mathf.Max(0.0005f, p.y);
        return p;
    }
}
