using System;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
public static class WildlifeVisualCheck
{
    public static void Run()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var camera = new GameObject("camera").AddComponent<Camera>();
        camera.orthographic = true;
        camera.nearClipPlane = .01f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.32f,.36f,.34f);
        var light = new GameObject("key").AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.5f;
        light.shadows = LightShadows.Soft;
        light.transform.rotation = Quaternion.Euler(43f,-128f,0);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(.68f,.68f,.68f);
        foreach(QuarryKind k in new[]{QuarryKind.Pig,QuarryKind.Boar,QuarryKind.Fox,QuarryKind.Rabbit,QuarryKind.Wolf})
        {
            var a = new GameObject(k.ToString()).AddComponent<Animal>();
            a.kind = AnimalKind.Game;
            a.quarry = k;
            a.gameObject.AddComponent<CapsuleCollider>();
            AnimalVisuals.Attach(a);
            int count = a.transform.childCount;
            AnimalVisuals.Attach(a);
            if(count != a.transform.childCount || !a.transform.Find("Head") || !a.transform.Find("LegHR/Knee") ||
                !a.transform.Find("CritterBody").GetComponent<Renderer>().sharedMaterial.mainTexture) throw new Exception("Rig or coat missing: "+k);
            var b = new Bounds();
            bool first=true;
            foreach(var r in a.GetComponentsInChildren<MeshRenderer>()) {if(first)b=r.bounds;else b.Encapsulate(r.bounds);first=false;}
            Debug.Log("Wildlife verification "+k+" bounds "+b+" feet "+b.min.y);
            if (Mathf.Abs(b.min.y)>.017f) throw new Exception("Foot height "+k);
            camera.orthographicSize = Mathf.Max(b.size.y*.68f,b.size.z*.40f);
            camera.transform.position = b.center + new Vector3(2.9f,.73f,1.4f);
            camera.transform.LookAt(b.center);
            var rt = RenderTexture.GetTemporary(800,540,24);
            var req = new RenderPipeline.StandardRequest { destination=rt };
            if(GraphicsSettings.currentRenderPipeline && RenderPipeline.SupportsRenderRequest(camera,req)) RenderPipeline.SubmitRenderRequest(camera,req);
            else {camera.targetTexture=rt;camera.Render();}
            RenderTexture.active=rt;
            var pixels = new Texture2D(800,540,TextureFormat.RGB24,false);
            pixels.ReadPixels(new Rect(0,0,800,540),0,0); pixels.Apply();
            File.WriteAllBytes("Temp/wildlife-"+k+".png",pixels.EncodeToPNG());
            RenderTexture.active=null; camera.targetTexture=null; RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.DestroyImmediate(pixels);UnityEngine.Object.DestroyImmediate(a.gameObject);
        }
        Debug.Log("Wildlife checks passed");
    }
}
