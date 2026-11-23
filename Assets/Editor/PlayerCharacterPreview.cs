using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>Samples the real character rigs in an isolated preview scene; never saves the game scene.</summary>
[InitializeOnLoad]
public static class PlayerCharacterPreview
{
    const string Request = "Temp/player-character-preview-request.txt";
    const string Folder = "output/character-preview";
    const string SourcePath = "Assets/Unarmed Turn Left 90.fbx";
    const int Layer = 31;
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static double nextPoll;

    struct Sample
    {
        public string name;
        public float gait, nativeSpeed, phase, fullPose;
        public Vector3 direction;
        public bool crouch, airborne;
        public Sample(string name, float gait, float nativeSpeed, Vector3 direction, float fullPose = 0f,
            bool crouch = false, bool airborne = false)
        {
            this.name = name; this.gait = gait; this.nativeSpeed = nativeSpeed;
            this.direction = direction; this.fullPose = fullPose; this.crouch = crouch;
            this.airborne = airborne; phase = Mathf.PI * 0.32f;
        }
    }

    static readonly Sample[] Samples =
    {
        new Sample("09-smg-raised", 0f, 0f, Vector3.forward),
        new Sample("08-smg", 0f, 0f, Vector3.forward),
        new Sample("10-smg-walk-left", 1f, PlayerMove.WalkSpeed, Vector3.forward) { phase = 0.18f * 2f * Mathf.PI },
        new Sample("11-smg-walk-right", 1f, PlayerMove.WalkSpeed, Vector3.forward) { phase = 0.68f * 2f * Mathf.PI },
        new Sample("01-idle", 0f, 0f, Vector3.forward),
        new Sample("02-walk", 1f, 2f, Vector3.forward),
        new Sample("03-run", 2f, 6f, Vector3.forward),
        new Sample("04-crouch", 0f, 0f, Vector3.forward, 1f, true),
        new Sample("05-backward", 1f, 2f, Vector3.back, 1f),
        new Sample("06-strafe-right", 1f, 2f, Vector3.right, 1f),
        new Sample("07-jump", 0f, 0f, Vector3.forward, 0f, false, true),
    };

    static readonly Sample[] AxeSamples =
    {
        new Sample("axe-carry", 0f, 0f, Vector3.forward),
        new Sample("axe-walk", 1f, PlayerMove.WalkSpeed, Vector3.forward),
        new Sample("axe-run", 2f, PlayerMove.RunSpeed, Vector3.forward),
        new Sample("axe-windup", 0f, 0f, Vector3.forward),
        new Sample("axe-release", 0f, 0f, Vector3.forward),
    };

    static PlayerCharacterPreview() { EditorApplication.update += Poll; }

    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < nextPoll) return;
        nextPoll = EditorApplication.timeSinceStartup + 1d;
        if (!File.Exists(Request) || EditorApplication.isPlayingOrWillChangePlaymode ||
            EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        string mode = File.ReadAllText(Request).Trim();
        File.Delete(Request);
        if (mode == "first-person") RenderFirstPerson();
        else if (mode == "first-person-aim") RenderFirstPersonAim();
        else Render(mode == "axe" ? AxeSamples : Samples);
    }

    [MenuItem("Hunting Game/Preview Player Character")]
    public static void Render() => Render(Samples);

    [MenuItem("Hunting Game/Preview First Person Reloads")]
    public static void RenderFirstPerson() => RenderFirstPerson(false);

    [MenuItem("Hunting Game/Preview First Person Aim")]
    public static void RenderFirstPersonAim() => RenderFirstPerson(true);

    static void RenderFirstPerson(bool aiming)
    {
        string folder = aiming ? "Temp/first-person-aim" : "Temp/first-person-reloads";
        Directory.CreateDirectory(folder);
        Scene scene = EditorSceneManager.NewPreviewScene();
        var globals = new StaticState();
        var report = new StringBuilder();
        try
        {
            Camera camera = MakeCamera(scene);
            camera.fieldOfView = 65f;
            MakeLight(scene, "Key", Quaternion.Euler(40f, 155f, 0f), 2f, Color.white);
            MakeLight(scene, "Fill", Quaternion.Euler(30f, -30f, 0f), 1.1f, Color.white);
            GameObject root = new GameObject("View model preview");
            SceneManager.MoveGameObjectToScene(root, scene);
            var gun = root.AddComponent<PlayerShotgun>();
            Invoke(gun, "Awake");
            Set(gun, "cam", camera.transform);
            Invoke(gun, "BuildGuns");
            var rigs = (Array)typeof(PlayerShotgun).GetField("built", Private).GetValue(gun);
            Set(gun, "equipped", true);
            Set(gun, "reloadRounds", 3);
            foreach (object rig in rigs)
            {
                if (rig == null) continue;
                Type type = rig.GetType();
                Transform view = (Transform)type.GetField("view").GetValue(rig);
                Set(gun, "active", rig);
                Set(gun, "viewGun", view);
                view.gameObject.SetActive(true);
                SetLayer(camera.transform);
                float duration = (float)typeof(PlayerShotgun).GetMethod("ReloadSeconds", Private).Invoke(gun, null);
                // The scope overlay is drawn by OnGUI. Capture the model up to the optical handoff.
                float endPose = aiming && (bool)type.GetField("scope").GetValue(rig) ? 0.85f : 1f;
                foreach (float p in aiming ? new[] { 0f, 0.5f, endPose } : new[] { 0f, 0.36f, 0.56f, 0.72f, 1f })
                {
                    float reload = aiming ? 0f : p;
                    Set(gun, "mount", aiming ? p : 0f);
                    camera.fieldOfView = 65f * PlayerShotgun.ViewFovScale(true);
                    Set(gun, "reloading", reload > 0f && reload < 1f);
                    Set(gun, "fireTime", reload * duration);
                    view.GetComponent<GunReloadVisual>().Pose(reload > 0f && reload < 1f, reload, 3);
                    Invoke(gun, "PoseFirstPerson");
                    var sampleHands = FirstPersonGunHands.Create(camera.transform, 1.7f);
                    Set(gun, "viewHands", sampleHands);
                    SetLayer(sampleHands.transform);
                    Invoke(gun, "PoseViewHands");
                    string label = view.name + "-" + Mathf.RoundToInt(p * 100f);
                    Capture(camera, folder + "/" + label + ".png", 768, 432);
                    Animator avatar = sampleHands.GetComponent<Animator>();
                    HandAxeGrip.TryPalmFrame(avatar.GetBoneTransform(HumanBodyBones.RightHand),
                        avatar.GetBoneTransform(HumanBodyBones.RightIndexProximal), avatar.GetBoneTransform(HumanBodyBones.RightMiddleProximal),
                        avatar.GetBoneTransform(HumanBodyBones.RightLittleProximal), out Vector3 rightPalm, out _);
                    float error = Vector3.Distance(rightPalm, view.TransformPoint((Vector3)type.GetField("rightGrip").GetValue(rig)));
                    Transform support = (Transform)type.GetField("viewLeftGrip").GetValue(rig);
                    Vector3 target = view.GetComponent<GunReloadVisual>().SupportContact(support.position, reload);
                    float leftError = Vector3.Distance(LeftPalm(avatar), target);
                    report.AppendLine($"{label} palm errors in metres: right {error:F4}, left {leftError:F4}");
                    Object.DestroyImmediate(sampleHands.gameObject);
                }
                view.gameObject.SetActive(false);
            }
            Set(gun, "viewHands", null);
            report.AppendLine("PASS");
        }
        catch (Exception ex) { report.AppendLine(ex.ToString()); Debug.LogException(ex); }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            globals.Restore();
            File.WriteAllText(folder + "/results.txt", report.ToString());
        }
    }

    static void Render(Sample[] samples)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("Exit Play Mode before rendering character previews.");
            return;
        }
        Directory.CreateDirectory(Folder);
        var report = new StringBuilder("Player character pose preview\nSource rig: " + SourcePath +
            "\nVisible model: Resources/Characters/Survivalist\n" +
            "Manually sampled production procedural poses, retargeting, and authored locomotion.\n");
        Scene preview = default;
        var globals = new StaticState();
        try
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath);
            if (source == null) throw new InvalidOperationException("Player's source rig was not found: " + SourcePath);
            preview = EditorSceneManager.NewPreviewScene();
            Camera camera = MakeCamera(preview);
            MakeLight(preview, "Key", Quaternion.Euler(35f, -35f, 0f), 2.2f, new Color(1f, 0.95f, 0.87f));
            MakeLight(preview, "Fill", Quaternion.Euler(25f, 140f, 0f), 1.2f, new Color(0.78f, 0.87f, 1f));
            MakeLight(preview, "Rim", Quaternion.Euler(55f, 190f, 0f), 1.8f, Color.white);
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            SceneManager.MoveGameObjectToScene(floor, preview);
            floor.name = "Preview floor"; floor.layer = Layer;
            floor.transform.localScale = Vector3.one * 2f;
            Object.DestroyImmediate(floor.GetComponent<Collider>());
            Material floorMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            floorMat.color = new Color(0.22f, 0.25f, 0.28f);
            floor.GetComponent<Renderer>().sharedMaterial = floorMat;
            try
            {
                foreach (Sample sample in samples)
                    RenderSample(preview, source, camera, sample, report);
            }
            finally { Object.DestroyImmediate(floorMat); }
            report.AppendLine("PASS: captured " + samples.Length + " poses.");
            Debug.Log("Player character previews: " + Path.GetFullPath(Folder));
        }
        catch (Exception error)
        {
            report.AppendLine("FAIL: " + error);
            Debug.LogException(error);
        }
        finally
        {
            if (preview.IsValid()) EditorSceneManager.ClosePreviewScene(preview);
            globals.Restore();
            File.WriteAllText(Folder + (samples == AxeSamples ? "/axe-measurements.txt" : "/measurements.txt"), report.ToString());
        }
    }

    static void RenderSample(Scene preview, GameObject sourcePrefab, Camera camera, Sample sample, StringBuilder report)
    {
        GameObject root = new GameObject("Player preview " + sample.name);
        SceneManager.MoveGameObjectToScene(root, preview);
        try
        {
            // Show an airborne pose above the studio floor, as the moving capsule would be.
            if (sample.airborne) root.transform.position = Vector3.up * 1.2f;
            GameObject rig = Object.Instantiate(sourcePrefab, root.transform, false);
            rig.name = "Source pose rig";
            foreach (Animator animator in rig.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
            PlayerBodyAnimation procedural = root.AddComponent<PlayerBodyAnimation>();
            procedural.enabled = false;
            Invoke(procedural, "Start");
            if (!SurvivalistBody.Apply(root.transform)) throw new InvalidOperationException("Survivalist retargeting could not initialize.");
            SurvivalistBody link = root.GetComponent<SurvivalistBody>();
            link.enabled = false;
            CharacterController airborneController = null;
            if (sample.airborne)
            {
                airborneController = root.AddComponent<CharacterController>();
                airborneController.enabled = false;
                airborneController.center = Vector3.up;
                airborneController.height = 2f;
            }
            bool armed = sample.name.Contains("smg");
            PlayerShotgun gun = armed ? PreviewSmg(root) : null;
            if (armed)
            {
                Invoke(procedural, "Awake");
                Set(gun, "mount", sample.name.EndsWith("raised") ? 1f : 0f);
            }
            Animator visible = link.VisibleAnimator;
            visible.Rebind();
            HandAxeGrip axe = null;
            if (sample.name.StartsWith("axe-"))
            {
                AxeSwing.HasAxe = true;
                Invoke(procedural, "Awake");
                Transform hand = link.VisibleRightHand;
                var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/RealisticAxe/FellingAxe.obj");
                axe = Object.Instantiate(model, hand, false).AddComponent<HandAxeGrip>();
                axe.Setup(hand, root.transform, 0.3f);
                float time = sample.name == "axe-windup" ? PlayerBodyAnimation.ThrowCock :
                    sample.name == "axe-release" ? PlayerBodyAnimation.ThrowRelease : -1f;
                PlayerBodyAnimation.SetThrowTime(time);
            }
            visible.SetFloat("Speed", sample.nativeSpeed);
            visible.SetFloat("MotionSpeed", 1f);
            visible.SetBool("Grounded", !sample.airborne);
            visible.SetBool("Jump", sample.airborne);
            visible.SetBool("FreeFall", false);
            visible.Play(sample.airborne ? "JumpStart" : "Idle Walk Run Blend", 0, 0.18f);
            visible.Update(0f);
            bool axeGait = axe != null && sample.gait > 0f;
            float maxGripError = 0f, backStep = float.MaxValue, frontStep = float.MinValue;
            int frames = axeGait ? 16 : 6;
            for (int i = 0; i < frames; i++)
            {
                // Each simulated frame starts with a fresh native pose, as it does in play.
                float phase = armed && sample.gait > 0f ? sample.phase / (2f * Mathf.PI) : 0.18f;
                if (axeGait) phase = Mathf.Repeat(0.18f + (i + 1f) / frames, 1f);
                visible.Play(sample.airborne ? "JumpStart" : "Idle Walk Run Blend", 0, phase);
                visible.Update(0f);
                PlayerMove.SetGait(sample.gait > 0f, sample.gait > 1f, sample.crouch, 1f);
                Set(procedural, "controller", null);
                Set(procedural, "speedBlend", sample.gait);
                Set(procedural, "crouchBlend", sample.crouch ? 1f : 0f);
                Set(procedural, "airBlend", sample.airborne ? 1f : 0f);
                Set(procedural, "moveDirection", sample.direction);
                Set(procedural, "cycle", sample.phase);
                typeof(PlayerBodyAnimation).GetMethod("UpdatePose", Private).Invoke(procedural, new object[] { 0f });
                Set(link, "controller", airborneController);
                Set(link, "localVelocity", sample.direction * sample.nativeSpeed);
                Set(link, "fullPoseWeight", sample.fullPose);
                if (armed) Invoke(gun, "PoseInHand");
                Set(link, "upperPoseWeight", armed || axe != null ? 1f : 0f);
                Set(link, "relaxedCrouchWeight", sample.crouch ? 1f : 0f);
                Invoke(link, "LateUpdate");
                if (axe != null) Invoke(axe, "LateUpdate");
                if (axeGait || sample.name == "axe-carry")
                {
                    maxGripError = Mathf.Max(maxGripError, Vector3.Distance(LeftPalm(visible), axe.SupportGripWorldPoint));
                    Vector3 left = visible.GetBoneTransform(HumanBodyBones.LeftFoot).position;
                    Vector3 right = visible.GetBoneTransform(HumanBodyBones.RightFoot).position;
                    float step = Vector3.Dot(left - right, root.transform.forward);
                    frontStep = Mathf.Max(step, frontStep);
                    backStep = Mathf.Min(step, backStep);
                }
            }
            if (axeGait || sample.name == "axe-carry")
                report.AppendLine($"{sample.name}: maximum support grip error {maxGripError:F4} m, foot separation {backStep:F3} to {frontStep:F3} m");
            if (axe != null)
            {
                HandAxeGrip.TryPalmFrame(link.VisibleRightHand, visible.GetBoneTransform(HumanBodyBones.RightIndexProximal),
                    visible.GetBoneTransform(HumanBodyBones.RightMiddleProximal), visible.GetBoneTransform(HumanBodyBones.RightLittleProximal),
                    out Vector3 palm, out _);
                report.AppendLine($"{sample.name} grip error: {Vector3.Distance(palm, axe.transform.TransformPoint(axe.GripLocalPoint)):F4} m");
            }
            if (armed)
            {
                gun.GetGripTargets(out Vector3 right, out Vector3 left);
                Vector3 rightContact = visible.GetBoneTransform(HumanBodyBones.RightHand).position;
                Vector3 leftContact = visible.GetBoneTransform(HumanBodyBones.LeftHand).position;
                if (gun.CarryGripWeight >= 0.999f)
                {
                    HandAxeGrip.TryPalmFrame(visible.GetBoneTransform(HumanBodyBones.RightHand),
                        visible.GetBoneTransform(HumanBodyBones.RightIndexProximal), visible.GetBoneTransform(HumanBodyBones.RightMiddleProximal),
                        visible.GetBoneTransform(HumanBodyBones.RightLittleProximal), out rightContact, out _);
                    leftContact = LeftPalm(visible);
                }
                report.AppendLine($"{sample.name} grip error in metres: right {Vector3.Distance(rightContact, right):F3}, left {Vector3.Distance(leftContact, left):F3}");
            }
            SetLayer(root.transform);
            Bounds bounds = VisibleBounds(visible.transform);
            Bounds framing = bounds;
            if (axe != null)
                foreach (Renderer renderer in axe.GetComponentsInChildren<Renderer>())
                    framing.Encapsulate(renderer.bounds);
            Vector3 center = framing.center;
            float span = Mathf.Max(framing.size.y, Mathf.Max(framing.size.x, framing.size.z));
            float distance = Mathf.Max(2.5f, span * 0.65f / Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f));
            camera.transform.position = center + new Vector3(0.65f, 0.12f, 1f).normalized * distance;
            camera.transform.LookAt(center);
            Capture(camera, Folder + "/" + sample.name + ".png");
            camera.transform.position = center + new Vector3(1f, 0.12f, 0.12f).normalized * distance;
            camera.transform.LookAt(center);
            Capture(camera, Folder + "/" + sample.name + "-side.png");
            if (armed || axe != null)
            {
                camera.transform.position = center + new Vector3(0.48f, 0.18f, -1f).normalized * distance;
                camera.transform.LookAt(center);
                Capture(camera, Folder + "/" + sample.name + "-rear.png");
            }
            report.AppendLine(sample.name + ": visible bounds=" + bounds.size.ToString("F3") +
                ", sole minimum Y=" + bounds.min.y.ToString("F4") + " m");
            foreach (HumanBodyBones id in new[] { HumanBodyBones.Head, HumanBodyBones.Hips,
                HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes })
            {
                Transform bone = visible.GetBoneTransform(id);
                report.AppendLine("  " + id + " root-local=" + (bone != null
                    ? root.transform.InverseTransformPoint(bone.position).ToString("F4") : "unmapped"));
            }
        }
        finally { Object.DestroyImmediate(root); }
    }

    static Vector3 LeftPalm(Animator avatar)
    {
        Vector3 wrist = avatar.GetBoneTransform(HumanBodyBones.LeftHand).position;
        Vector3 index = avatar.GetBoneTransform(HumanBodyBones.LeftIndexProximal).position;
        Vector3 middle = avatar.GetBoneTransform(HumanBodyBones.LeftMiddleProximal).position;
        Vector3 little = avatar.GetBoneTransform(HumanBodyBones.LeftLittleProximal).position;
        Vector3 normal = Vector3.Cross(index - little, middle - wrist).normalized;
        return Vector3.Lerp(wrist, (index + middle + little) / 3f, 0.85f) + normal * 0.015f;
    }

    static PlayerShotgun PreviewSmg(GameObject root)
    {
        var hold = root.AddComponent<WeaponHold>();
        Invoke(hold, "Awake");
        var gun = root.AddComponent<PlayerShotgun>();
        Invoke(gun, "Awake");
        WeaponModel model = WeaponVisual.Build(HuntWeapon.SMG, root.transform);
        var left = new GameObject("LeftGrip").transform;
        left.SetParent(model.root.transform, false);
        left.localPosition = model.leftGrip;
        Type rigType = typeof(PlayerShotgun).GetNestedType("Rig", BindingFlags.NonPublic);
        object rig = Activator.CreateInstance(rigType);
        rigType.GetField("id").SetValue(rig, HuntWeapon.SMG);
        rigType.GetField("stock").SetValue(rig, model.stock);
        rigType.GetField("scale").SetValue(rig, model.scale);
        Set(gun, "active", rig);
        Set(gun, "handGun", model.root.transform);
        Set(gun, "leftGrip", left);
        Set(gun, "rightGripLocal", model.rightGrip);
        Set(gun, "equipped", true);
        return gun;
    }

    static Bounds VisibleBounds(Transform model)
    {
        bool any = false;
        Bounds bounds = default;
        foreach (SkinnedMeshRenderer skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (!skin.enabled || !skin.gameObject.activeInHierarchy || skin.forceRenderingOff) continue;
            var baked = new Mesh();
            try
            {
                skin.BakeMesh(baked);
                foreach (Vector3 vertex in baked.vertices)
                {
                    Vector3 point = skin.transform.TransformPoint(vertex);
                    if (!any) { bounds = new Bounds(point, Vector3.zero); any = true; }
                    else bounds.Encapsulate(point);
                }
            }
            finally { Object.DestroyImmediate(baked); }
        }
        if (!any) throw new InvalidOperationException("No visible character mesh was available to render.");
        return bounds;
    }

    static Camera MakeCamera(Scene scene)
    {
        Camera camera = new GameObject("Character preview camera").AddComponent<Camera>();
        SceneManager.MoveGameObjectToScene(camera.gameObject, scene);
        camera.enabled = false; camera.scene = scene; camera.cullingMask = 1 << Layer;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.10f, 0.13f, 0.17f);
        camera.fieldOfView = 34f; camera.nearClipPlane = 0.03f; camera.farClipPlane = 30f;
        return camera;
    }

    static void MakeLight(Scene scene, string name, Quaternion rotation, float intensity, Color color)
    {
        Light light = new GameObject("Character preview " + name).AddComponent<Light>();
        SceneManager.MoveGameObjectToScene(light.gameObject, scene);
        light.type = LightType.Directional; light.intensity = intensity; light.color = color;
        light.cullingMask = 1 << Layer; light.shadows = LightShadows.None;
        light.transform.rotation = rotation;
    }

    static void SetLayer(Transform root)
    {
        root.gameObject.layer = Layer;
        for (int i = 0; i < root.childCount; i++) SetLayer(root.GetChild(i));
    }

    static void Capture(Camera camera, string path, int width = 1100, int height = 1100)
    {
        RenderTexture rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
        Texture2D pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
        RenderTexture previous = RenderTexture.active;
        try
        {
            var request = new RenderPipeline.StandardRequest { destination = rt };
            if (GraphicsSettings.currentRenderPipeline != null && RenderPipeline.SupportsRenderRequest(camera, request))
                RenderPipeline.SubmitRenderRequest(camera, request);
            else { camera.targetTexture = rt; camera.Render(); }
            RenderTexture.active = rt;
            pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
            File.WriteAllBytes(path, pixels.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = null; RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt); Object.DestroyImmediate(pixels);
        }
    }

    static void Set(object target, string field, object value) => target.GetType().GetField(field, Private).SetValue(target, value);
    static void Invoke(object target, string method) => target.GetType().GetMethod(method, Private).Invoke(target, null);

    sealed class StaticState
    {
        readonly Dictionary<FieldInfo, object> fields = new Dictionary<FieldInfo, object>();
        readonly bool moving = PlayerMove.IsMoving, sprinting = PlayerMove.IsSprinting, crouching = PlayerMove.IsCrouching;
        readonly float noise = PlayerMove.SurfaceNoise;
        public StaticState()
        {
            Save(typeof(WeaponHold), "<Instance>k__BackingField");
            Save(typeof(PlayerShotgun), "<GunPresent>k__BackingField", 1f);
            Save(typeof(Inventory), "Instance"); Save(typeof(PlayerShotgun), "<Instance>k__BackingField");
            Save(typeof(PlayerBodyAnimation), "<Instance>k__BackingField");
            Save(typeof(RideableHorse), "<Mounted>k__BackingField");
            Save(typeof(HuntingGame.Survival.SurvivalStats), "<Current>k__BackingField");
            Save(typeof(AxeSwing), "HasAxe", false);
            Save(typeof(HandAxeGrip), "<Instance>k__BackingField");
        }
        void Save(Type type, string name, object temporary = null)
        {
            FieldInfo field = type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            fields.Add(field, field.GetValue(null)); field.SetValue(null, temporary);
        }
        public void Restore()
        {
            foreach (var pair in fields) pair.Key.SetValue(null, pair.Value);
            PlayerMove.SetGait(moving, sprinting, crouching, noise);
        }
    }
}
