using UnityEngine;

/// <summary>Ground height and slope on the terrain, with helpers to place objects on the ground.</summary>
public static class WorldGround
{
    /// <summary>The terrain tile at the world origin.</summary>
    public static Terrain Terrain
    {
        get
        {
            return TerrainAt(Vector3.zero);
        }
    }

    /// <summary>The terrain tile under a world position.</summary>
    public static Terrain TerrainAt(Vector3 worldPosition)
    {
        Terrain[] terrains = UnityEngine.Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0)
        {
            if (UnityEngine.Terrain.activeTerrain != null)
                return UnityEngine.Terrain.activeTerrain;
            return Object.FindAnyObjectByType<Terrain>();
        }

        Terrain containing = null;
        Terrain nearest = null;
        float nearestDist = float.MaxValue;

        for (int i = 0; i < terrains.Length; i++)
        {
            Terrain terrain = terrains[i];
            if (terrain == null || terrain.terrainData == null)
                continue;

            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            if (worldPosition.x >= origin.x &&
                worldPosition.x <= origin.x + size.x &&
                worldPosition.z >= origin.z &&
                worldPosition.z <= origin.z + size.z)
            {
                containing = terrain;
                break;
            }

            float clampedX = Mathf.Clamp(worldPosition.x, origin.x, origin.x + size.x);
            float clampedZ = Mathf.Clamp(worldPosition.z, origin.z, origin.z + size.z);
            float dx = worldPosition.x - clampedX;
            float dz = worldPosition.z - clampedZ;
            float dist = dx * dx + dz * dz;
            if (dist < nearestDist)
            {
                nearestDist = dist;
                nearest = terrain;
            }
        }

        return containing != null ? containing : nearest;
    }

    /// <summary>The ground point under a position, or the position itself if there is no terrain.</summary>
    public static Vector3 Snap(Vector3 worldPosition)
    {
        if (TryGetGround(worldPosition, out Vector3 point, out _))
            return point;
        return worldPosition;
    }

    /// <summary>
    /// Point on whatever is below (terrain, rock, floor), raised by a small lift, for placing objects.
    /// </summary>
    public static Vector3 Sit(Vector3 worldPosition, float lift = 0.03f)
    {
        Vector3 start = worldPosition + Vector3.up * 6f;
        if (Physics.Raycast(start, Vector3.down, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore))
            return hit.point + Vector3.up * lift;

        if (TryGetGround(worldPosition, out Vector3 point, out _))
            return point + Vector3.up * lift;

        return worldPosition;
    }

    /// <summary>
    /// Terrain height and surface normal under a position. Returns false if there is no terrain there.
    /// </summary>
    public static bool TryGetGround(Vector3 worldPosition, out Vector3 point, out Vector3 normal)
    {
        point = worldPosition;
        normal = Vector3.up;

        Terrain terrain = TerrainAt(worldPosition);
        if (terrain == null || terrain.terrainData == null)
            return false;

        Vector3 origin = terrain.transform.position;
        Vector3 size = terrain.terrainData.size;
        float x = Mathf.Clamp(worldPosition.x, origin.x, origin.x + size.x);
        float z = Mathf.Clamp(worldPosition.z, origin.z, origin.z + size.z);
        float nx = Mathf.InverseLerp(origin.x, origin.x + size.x, x);
        float nz = Mathf.InverseLerp(origin.z, origin.z + size.z, z);
        normal = terrain.terrainData.GetInterpolatedNormal(nx, nz).normalized;
        if (normal.sqrMagnitude < 0.01f)
            normal = Vector3.up;

        point = new Vector3(x, 0f, z);
        point.y = terrain.SampleHeight(point) + origin.y;
        return true;
    }

    /// <summary>
    /// True for open, gently sloped low ground that is not under water: good for grass and grazing.
    /// </summary>
    public static bool IsMeadow(Vector3 worldPosition)
    {
        Terrain terrain = TerrainAt(worldPosition);
        if (terrain == null || terrain.terrainData == null)
            return true;

        Vector3 origin = terrain.transform.position;
        Vector3 size = terrain.terrainData.size;
        float nx = Mathf.InverseLerp(origin.x, origin.x + size.x, worldPosition.x);
        float nz = Mathf.InverseLerp(origin.z, origin.z + size.z, worldPosition.z);
        nx = Mathf.Clamp01(nx);
        nz = Mathf.Clamp01(nz);

        Vector3 normal = terrain.terrainData.GetInterpolatedNormal(nx, nz);
        if (normal.y < 0.82f)
            return false;

        float height = terrain.SampleHeight(worldPosition);
        if (size.y > 0.01f && height / size.y > 0.55f)
            return false;

        return !InsideWater(worldPosition);
    }

    /// <summary>True if the position is in or at the edge of a lake or river.</summary>
    public static bool InsideWater(Vector3 worldPosition)
    {
        return WaterBodies.InsideWater(worldPosition);
    }
}
