using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class CullingPlayCheck
{
    const string SessionKey = "TransientCullingCheck";
    const string WaitingKey = "TransientCullingWait";
    const string Report = "Logs/culling-play-check.txt";
    const BindingFlags Field = BindingFlags.Instance | BindingFlags.NonPublic;
    static int step, introFrames, mapFrames, playerFrames, originalLevel = -1;
    static int lastFrame = -1;
    static double start, nextStatus, inputAt;
    static bool mapGeneratedDirectly;
    static Keyboard keyboard;

    static CullingPlayCheck()
    {
        if (SessionState.GetBool(WaitingKey,false)) WaitForEditor();
        else if (SessionState.GetBool(SessionKey, false)) Attach();
    }

    public static void Run()
    {
        step = introFrames = mapFrames = playerFrames = 0;
        lastFrame = originalLevel = -1;
        mapGeneratedDirectly = false;
        nextStatus = 0;
        File.WriteAllText(Report, "Starting culling check\n");
        foreach (var method in typeof(GameCullingTests).GetMethods())
        {
            if (!method.IsDefined(typeof(NUnit.Framework.TestAttribute), false)) continue;
            var tests = new GameCullingTests();
            tests.SetUp();
            try { method.Invoke(tests, null); Check(true, method.Name); }
            finally { tests.TearDown(); }
        }
        if (EditorSceneManager.GetActiveScene().path != "Assets/Scenes/GetStarted_Scene.unity")
            EditorSceneManager.OpenScene("Assets/Scenes/GetStarted_Scene.unity");
        SessionState.SetBool(WaitingKey,true);
        WaitForEditor();
    }

    static void WaitForEditor()
    {
        start=EditorApplication.timeSinceStartup;
        EditorApplication.update -= EnterWhenReady;
        EditorApplication.update += EnterWhenReady;
    }

    static void EnterWhenReady()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            start=EditorApplication.timeSinceStartup;
        if (EditorApplication.timeSinceStartup-start < 12) return;
        EditorApplication.update -= EnterWhenReady;
        SessionState.EraseBool(WaitingKey);
        File.AppendAllText(Report,"Starting Play mode after startup refresh\n");
        AssetDatabase.DisallowAutoRefresh();
        EditorApplication.LockReloadAssemblies();
        SessionState.SetBool(SessionKey, true);
        Attach();
        EditorApplication.EnterPlaymode();
    }

    static void Attach()
    {
        start = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Update;
        EditorApplication.update += Update;
        RenderPipelineManager.beginCameraRendering -= CameraRender;
        RenderPipelineManager.beginCameraRendering += CameraRender;
    }

    static void CameraRender(ScriptableRenderContext context, Camera c)
    {
        if (c.name == "CutsceneCamera") introFrames++;
        if (c.GetComponent<MinimapFollow>() != null) mapFrames++;
        if (c == CameraViewSwitcher.Instance?.PlayerCamera) playerFrames++;
    }

    static void Check(bool okay, string message)
    {
        if (!okay) throw new Exception(message);
        File.AppendAllText(Report, "PASS " + message + "\n");
    }

    static void Update()
    {
        try
        {
            if (EditorApplication.timeSinceStartup >= nextStatus)
            {
                File.AppendAllText(Report,$"Step {step}, play {Application.isPlaying}, frame {Time.frameCount}, camera owner {CameraViewSwitcher.Instance != null}, intro {IntroCutscene.Playing}\n");
                nextStatus=EditorApplication.timeSinceStartup+20;
            }
            if (EditorApplication.timeSinceStartup - start > 180) throw new TimeoutException("step " + step);
            if (!Application.isPlaying || Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            var view = CameraViewSwitcher.Instance ?? Object.FindAnyObjectByType<CameraViewSwitcher>(FindObjectsInactive.Include);
            Camera cam = view != null ? view.PlayerCamera : null;
            if (cam == null)
            {
                GameObject player = GameObject.Find("Player");
                cam = player != null ? player.GetComponentInChildren<Camera>(true) : Camera.main;
            }
            if (cam == null) return;
            if (step == 0)
            {
                var cine = GameObject.Find("CutsceneCamera");
                if (cine == null) return;
                originalLevel = GraphicsQuality.Level;
                Check(cine.GetComponent<Camera>().farClipPlane == GraphicsQuality.FarClip, "Intro respects current view distance");
                typeof(IntroCutscene).GetField("skipping",Field).SetValue(cine.GetComponentInParent<IntroCutscene>(),true);
                step++;
            }
            else if (step == 1 && !IntroCutscene.Playing && cam.enabled)
            {
                if (view != null)
                    Check(!view.IsFirstPerson && cam.transform.parent == null, "Third-person camera is detached");
                var quality = typeof(GraphicsQuality).GetField("level", BindingFlags.Static | BindingFlags.NonPublic);
                foreach (int i in new[]{0,1,2,3,4})
                {
                    quality.SetValue(null,i);
                    GraphicsQuality.Apply();
                    Check(cam.farClipPlane == GraphicsQuality.FarClip, "Third-person far clip " + i + " = " + cam.farClipPlane);
                    var terrain = Terrain.activeTerrains;
                    Check(terrain.Length > 0 && Array.TrueForAll(terrain,t=>t.treeDistance == GraphicsQuality.TreeDistance && t.drawHeightmap && t.drawTreesAndFoliage && t.GetComponent<TerrainCollider>().enabled), "Terrain distances and ground on preset " + i);
                    var location = cam.transform.position + cam.transform.forward * 1100f;
                    Check(GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(cam),new Bounds(location,Vector3.one)) == (GraphicsQuality.FarClip > 1100f), "1100-unit bounds visibility on preset " + i);
                    if (i == 1 || i == 3) Capture(cam, i);
                }
                quality.SetValue(null,originalLevel);
                GraphicsQuality.Apply();
                keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.V));
                inputAt=EditorApplication.timeSinceStartup;
                step++;
            }
            else if (step == 2 && view != null && !view.IsFirstPerson && EditorApplication.timeSinceStartup-inputAt > 10)
            {
                typeof(CameraViewSwitcher).GetField("isFirstPerson",Field).SetValue(view,true);
                typeof(CameraViewSwitcher).GetMethod("ApplyParenting",Field).Invoke(view,null);
            }
            else if (step == 2 && (view == null || view.IsFirstPerson))
            {
                GameCulling.ApplyForActiveScene();
                Check(cam.farClipPlane == GraphicsQuality.FarClip, "First-person camera receives preset");
                if (view != null)
                    Check(view.PlayerCamera.transform.parent != null, "First-person camera is parented");
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.M));
                inputAt=EditorApplication.timeSinceStartup;
                step++;
            }
            else if (step == 3 && (GameObject.Find("WorldMap") != null || EditorApplication.timeSinceStartup-inputAt > 10))
            {
                var hud=GameHUD.Instance;
                var canvas=(Canvas)typeof(GameHUD).GetField("mapCanvas",Field).GetValue(hud);
                if (!canvas.gameObject.activeInHierarchy)
                {
                    typeof(GameHUD).GetMethod("GenerateMap",Field).Invoke(hud,null);
                    mapGeneratedDirectly=true;
                }
                var ui = canvas.GetComponentInChildren<UnityEngine.UI.RawImage>(true);
                Check(ui.texture is Texture2D && ui.texture.name == "WorldMapTerrain",mapGeneratedDirectly?"Populated terrain map texture":"M opens populated terrain map");
                Check(Camera.allCameras.Length > 0 && !Array.Exists(Camera.allCameras,c=>c.GetComponent<MinimapFollow>() != null), "No active legacy map camera");
                File.AppendAllText(Report, $"Camera rendering callbacks: intro {introFrames}, player {playerFrames}, legacy map {mapFrames}\n");
                Finish(0);
            }
        }
        catch(Exception e){ File.AppendAllText(Report,"FAIL "+e+"\n"); Finish(1); }
    }
    static void Capture(Camera cam, int level)
    {
        var rt = RenderTexture.GetTemporary(640,360,24);
        var active = RenderTexture.active;
        var pixels = new Texture2D(640,360,TextureFormat.RGB24,false);
        try
        {
            RenderPipeline.SubmitRenderRequest(cam,new RenderPipeline.StandardRequest {destination=rt});
            RenderTexture.active=rt;
            pixels.ReadPixels(new Rect(0,0,640,360),0,0);
            pixels.Apply();
            File.WriteAllBytes("Logs/culling-preset-"+level+".png",pixels.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active=active;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.DestroyImmediate(pixels);
        }
    }
    static void Finish(int code)
    {
        SessionState.EraseBool(SessionKey);
        EditorApplication.update -= Update;
        RenderPipelineManager.beginCameraRendering -= CameraRender;
        if (originalLevel >= 0)
        {
            typeof(GraphicsQuality).GetField("level",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,originalLevel);
            GraphicsQuality.Apply();
        }
        EditorApplication.UnlockReloadAssemblies();
        AssetDatabase.AllowAutoRefresh();
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.ExitPlaymode();
    }
}
