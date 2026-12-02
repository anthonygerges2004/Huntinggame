using UnityEngine;

/// <summary>
/// Shared culling for cameras, terrain tiles and distance-hidden characters.
/// Live camera and terrain distances come from the Graphics preset (<see cref="GraphicsQuality"/>);
/// the Terrain*/MainCamera constants below are the HIGH preset's values, kept for reference.
/// </summary>
public static class GameCulling
{
    public const float MainCameraFarClip = 2000f;
    public const float MinimapCameraFarClip = 500f;

    /// <summary>A cutscene camera that is drawing the frame instead of the player camera.</summary>
    public static Camera ViewOverride;

    /// <summary>
    /// How far a point is from the camera that is drawing the frame, as it appears on screen.
    /// Measured from the camera rather than the hunter, so a cutscene flying over the town or
    /// a third-person camera sees what is actually in front of it, and shortened while zoomed
    /// (scope), so a villager 300 m away through a sniper scope is not hidden. A wider field
    /// of view than 60° never makes things vanish sooner.
    /// </summary>
    public static float ViewDistance(Vector3 point)
    {
        Camera view = ViewOverride != null && ViewOverride.enabled && ViewOverride.gameObject.activeInHierarchy
            ? ViewOverride : PlayerView.GetCamera();
        if (view == null)
            return Vector3.Distance(PlayerView.Position(), point);
        float distance = Vector3.Distance(view.transform.position, point);
        float zoom = Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(30f * Mathf.Deg2Rad);
        return distance * Mathf.Min(1f, zoom);
    }

    /// <summary>
    /// Distance culling with a small dead band: shown inside <paramref name="cullDistance"/>,
    /// hidden only past 10% beyond it, so something standing right on the line does not blink.
    /// </summary>
    public static bool StaysVisible(bool visibleNow, float viewDistance, float cullDistance)
    {
        return viewDistance < (visibleNow ? cullDistance * 1.1f : cullDistance);
    }

    // Billboards closer than ~500 m read as blurry flat cards, which made the whole
    // forest look low-resolution. Keep real 3D trees out to a sensible range.
    public const float TerrainTreeDistance = 1500f;
    public const float TerrainTreeBillboard = 220f;
    public const float TerrainDetailDistance = 110f;
    public const float TerrainDetailDensity = 0.8f;
    // Lower = the drawn ground follows the true height more closely at a distance, so animals on
    // far hillsides no longer appear to float above a simplified slope.
    public const float TerrainPixelError = 2f;
    public const float TerrainBasemapDistance = 1200f;

    /// <summary>
    /// Sets a camera's view distance from the Graphics preset (or the minimap's fixed distance) and turns
    /// on occlusion culling.
    /// </summary>
    public static void ApplyToCamera(Camera camera, bool minimap)
    {
        if (camera == null)
            return;

        camera.farClipPlane = minimap ? MinimapCameraFarClip : GraphicsQuality.FarClip;
        camera.useOcclusionCulling = true;
    }

    /// <summary>
    /// Applies the Graphics preset's tree, grass and ground-detail distances to a terrain tile. Tiles are
    /// never hidden.
    /// </summary>
    public static void ApplyToTerrain(Terrain terrain)
    {
        if (terrain == null)
            return;

        // Distances follow the Graphics setting in the pause menu.
        terrain.treeDistance = GraphicsQuality.TreeDistance;
        terrain.treeBillboardDistance = GraphicsQuality.TreeBillboard;
        terrain.detailObjectDistance = GraphicsQuality.DetailDistance;
        terrain.detailObjectDensity = GraphicsQuality.DetailDensity;
        terrain.heightmapPixelError = GraphicsQuality.PixelError;
        terrain.basemapDistance = TerrainBasemapDistance;
        // The forests are dense: only the nearest trees get full 3D meshes, the rest are
        // billboards, with a soft cross-fade so the switch is not visible.
        terrain.treeMaximumFullLODCount = GraphicsQuality.TreeMaximumFullLod;
        terrain.treeCrossFadeLength = 30f;
        // Heightmap frustum culling cuts holes in the ground mesh.
        // Trees and grass use the distances above, and the camera frustum
        // culls everything else. Distances stay fixed so nothing pops while walking.
        terrain.enableHeightmapLODFrustumCulling = false;
    }

    /// <summary>Applies the terrain settings to every terrain tile in the scene.</summary>
    public static void ApplyToAllTerrains()
    {
        Terrain[] terrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Exclude);
        for (int i = 0; i < terrains.Length; i++)
            ApplyToTerrain(terrains[i]);
    }

    /// <summary>
    /// Applies the culling settings to every terrain, the player camera and the minimap camera. Called when
    /// the scene loads and when the Graphics preset changes.
    /// </summary>
    public static void ApplyForActiveScene()
    {
        ApplyToAllTerrains();

        // The same camera is unparented in third person and disabled during the intro.
        CameraViewSwitcher switcher = CameraViewSwitcher.Instance;
        Camera playerCamera = switcher != null ? switcher.PlayerCamera : null;
        if (playerCamera == null)
        {
            GameObject player = GameObject.Find("Player");
            playerCamera = player != null ? player.GetComponentInChildren<Camera>() : null;
        }
        ApplyToCamera(playerCamera != null ? playerCamera : Camera.main, minimap: false);

        GameObject minimap = GameObject.Find("MiniMapCamerra");
        if (minimap != null)
            ApplyToCamera(minimap.GetComponent<Camera>(), minimap: true);
    }
}
