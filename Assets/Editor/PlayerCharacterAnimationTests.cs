using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public class PlayerCharacterAnimationTests
{
    [Test]
    public void FishingRod_StaysInTheVisiblePalmThroughoutAWalkingStride()
    {
        var character = Object.Instantiate(Resources.Load<GameObject>("Characters/Survivalist"));
        try
        {
            Animator avatar = character.GetComponentInChildren<Animator>();
            avatar.runtimeAnimatorController = Resources.Load<RuntimeAnimatorController>("Characters/SurvivalistMoves");
            avatar.Rebind();
            avatar.SetFloat("Speed", PlayerMove.WalkSpeed);
            avatar.SetFloat("MotionSpeed", 1f);
            avatar.SetBool("Grounded", true);
            Transform hand = avatar.GetBoneTransform(HumanBodyBones.RightHand);
            Transform index = avatar.GetBoneTransform(HumanBodyBones.RightIndexProximal);
            Transform middle = avatar.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            Transform little = avatar.GetBoneTransform(HumanBodyBones.RightLittleProximal);
            Transform rod = new GameObject("Cork grip").transform;
            rod.SetParent(hand, false);
            WeaponHold.SetWorldScale(rod, 1f);
            for (int frame = 0; frame < 12; frame++)
            {
                float phase = frame / 12f;
                avatar.Play("Idle Walk Run Blend", 0, phase);
                avatar.Update(0f);
                Quaternion carry = character.transform.rotation * Quaternion.Euler(-24f, 8f + Mathf.Sin(phase * 2f * Mathf.PI), 0f);
                RodFishing.PlaceGrip(rod, carry, hand, index, middle, little);
                Assert.IsTrue(HandAxeGrip.TryPalmFrame(hand, index, middle, little, out Vector3 palm, out Quaternion frameRotation));
                Assert.Less(Vector3.Distance(rod.position, palm), 0.002f);
                Assert.Less(Vector3.Angle(rod.forward, frameRotation * Vector3.up), 0.2f);
                Assert.AreEqual(1.87f, Vector3.Distance(rod.position, rod.TransformPoint(Vector3.forward * 1.87f)), 0.01f);
            }
        }
        finally { Object.DestroyImmediate(character); }
    }

    [Test]
    public void ForwardLocomotion_UsesPhysicalSpeedWithoutFastWalkPlayback()
    {
        var idle = SurvivalistBody.EvaluateMotion(0f, 0f, true, 0f, false);
        var walking = SurvivalistBody.EvaluateMotion(PlayerMove.WalkSpeed, 0f, true, 0f, false);
        var running = SurvivalistBody.EvaluateMotion(PlayerMove.RunSpeed, 0f, true, 0f, false);
        Assert.AreEqual(0f, idle.speed);
        Assert.AreEqual(1f, idle.playback);
        Assert.AreEqual(2f, walking.speed);
        Assert.AreEqual(1f, walking.playback);
        Assert.AreEqual(6f, running.speed);
        Assert.AreEqual(1f, running.playback, 0.00001f);
        Assert.AreEqual(8.5f / 6f, SurvivalistBody.EvaluateMotion(8.5f, 0f, true, 0f, false).playback, 0.00001f);
    }

    [Test]
    public void LocomotionCadence_RemainsContinuousAroundIdleAndRunThresholds()
    {
        foreach (float boundary in new[] { 0.1f, 2f, 5f, 6f })
        {
            var before = SurvivalistBody.EvaluateMotion(boundary - 0.0001f, 0f, true, 0f, false);
            var after = SurvivalistBody.EvaluateMotion(boundary + 0.0001f, 0f, true, 0f, false);
            Assert.AreEqual(before.playback, after.playback, 0.0001f);
        }
    }

    [Test]
    public void JumpStart_IsImmediateOnUpwardTakeoffAndNeverGroundedAtTheSameTime()
    {
        var takeoff = SurvivalistBody.EvaluateMotion(3f, 5f, false, 0.01f, false);
        Assert.IsTrue(takeoff.jumping);
        Assert.IsFalse(takeoff.grounded);
        Assert.IsFalse(takeoff.falling);
        var rising = SurvivalistBody.EvaluateMotion(3f, 1f, false, 0.3f, false);
        Assert.IsTrue(rising.jumping);
        Assert.IsFalse(rising.falling);
    }

    [Test]
    public void Falling_HasSmallStepGraceAndLandingClearsBothAirStates()
    {
        var edge = SurvivalistBody.EvaluateMotion(3f, -1f, false, 0.05f, false);
        Assert.IsTrue(edge.grounded);
        Assert.IsFalse(edge.falling);
        var falling = SurvivalistBody.EvaluateMotion(3f, -4f, false, 0.2f, false);
        Assert.IsFalse(falling.grounded);
        Assert.IsTrue(falling.falling);
        Assert.IsFalse(falling.jumping);
        var landed = SurvivalistBody.EvaluateMotion(3f, -2f, true, 0f, false);
        Assert.IsTrue(landed.grounded);
        Assert.IsFalse(landed.falling);
        Assert.IsFalse(landed.jumping);
    }

    [Test]
    public void Riding_NeverPlaysWalkingOrAirborneLocomotion()
    {
        var mounted = SurvivalistBody.EvaluateMotion(10f, 3f, false, 2f, true);
        Assert.AreEqual(0f, mounted.speed);
        Assert.AreEqual(1f, mounted.playback);
        Assert.IsTrue(mounted.grounded);
        Assert.IsFalse(mounted.jumping);
        Assert.IsFalse(mounted.falling);
    }

    [Test]
    public void Riding_PlantedHoovesHoldTheirGroundAtWalkAndGallop()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ithappy/Animals_FREE/Prefabs/Horse_001.prefab");
        var horse = Object.Instantiate(prefab);
        var rider = new GameObject("Rider").AddComponent<PlayerMove>();
        bool moving = PlayerMove.IsMoving, sprinting = PlayerMove.IsSprinting, crouching = PlayerMove.IsCrouching;
        float noise = PlayerMove.SurfaceNoise;
        try
        {
            var mount = horse.AddComponent<RideableHorse>();
            typeof(RideableHorse).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(mount, null);
            var animator = horse.GetComponent<Animator>();
            animator.Rebind();
            mount.Mount(rider);
            mount.Drive(Vector2.zero, false, 5f);
            var bones = horse.GetComponentsInChildren<Transform>();
            string[] toes = { "toe.R", "toe.L", "front_toe.R", "front_toe.L" };
            foreach (bool run in new[] { false, true })
            {
                mount.Drive(Vector2.up, run, 1f);
                float[] touchdown = run ? new[] { 0.11f, 0.26f, 0.50f, 0.66f } : new[] { 0.03f, 0.53f, 0.28f, 0.78f };
                for (int leg = 0; leg < toes.Length; leg++)
                {
                    var hoof = System.Array.Find(bones, b => b.name == toes[leg]);
                    animator.Play("Base Layer.Blend Tree", 0, touchdown[leg] + 0.06f);
                    animator.Update(0f);
                    Vector3 planted = hoof.position;
                    for (int i = 0; i < 6; i++)
                    {
                        mount.Drive(Vector2.up, run, 1f / 120f);
                        animator.Update(1f / 120f);
                        Assert.Less(Vector3.Distance(planted, hoof.position), 0.055f, $"{toes[leg]}, running {run}");
                    }
                }
            }
        }
        finally
        {
            Object.DestroyImmediate(horse);
            Object.DestroyImmediate(rider.gameObject);
            PlayerMove.SetGait(moving, sprinting, crouching, noise);
        }
    }

    [Test]
    public void Riding_SeatStaysOnTheAnimatedBackAtEachGait()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ithappy/Animals_FREE/Prefabs/Horse_001.prefab");
        var horse = Object.Instantiate(prefab);
        var mesh = new Mesh();
        try
        {
            var mount = horse.AddComponent<RideableHorse>();
            typeof(RideableHorse).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(mount, null);
            var animator = horse.GetComponent<Animator>();
            animator.Rebind();
            var skin = horse.GetComponentInChildren<SkinnedMeshRenderer>();
            var surface = skin.gameObject.AddComponent<MeshCollider>();
            foreach (Vector2 gait in new[] { Vector2.zero, Vector2.right, Vector2.one })
            {
                animator.SetFloat("Vert", gait.x);
                animator.SetFloat("State", gait.y);
                for (int phase = 0; phase < 4; phase++)
                {
                    animator.Play("Base Layer.Blend Tree", 0, phase / 4f);
                    animator.Update(0f);
                    skin.BakeMesh(mesh);
                    surface.sharedMesh = null;
                    surface.sharedMesh = mesh;
                    Ray ray = new Ray(mount.SeatPosition + Vector3.up, Vector3.down);
                    Assert.IsTrue(surface.Raycast(ray, out RaycastHit hit, 2f));
                    Assert.AreEqual(hit.point.y, mount.SeatPosition.y, 0.055f, $"Gait {gait}, phase {phase}");
                }
            }
        }
        finally
        {
            Object.DestroyImmediate(horse);
            Object.DestroyImmediate(mesh);
        }
    }

    [Test]
    public void Riding_MountsFromEitherFlankBeforeRespondingToSteering()
    {
        CheckMountFromSide(-1f);
        CheckMountFromSide(1f);
    }

    static void CheckMountFromSide(float side)
    {
        var horse = new GameObject("Horse").AddComponent<RideableHorse>();
        var player = new GameObject("Rider", typeof(CharacterController), typeof(PlayerMove));
        bool moving = PlayerMove.IsMoving, sprinting = PlayerMove.IsSprinting, crouching = PlayerMove.IsCrouching;
        float noise = PlayerMove.SurfaceNoise;
        try
        {
            typeof(RideableHorse).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(horse, null);
            Vector3 start = new Vector3(side * 2f, 1f, -0.8f);
            player.transform.position = start;
            horse.Mount(player.GetComponent<PlayerMove>());
            Assert.AreEqual(start, player.transform.position);
            Assert.AreEqual(side, horse.MountSide);
            Assert.IsTrue(horse.IsMounting);
            float peak = start.y;
            Vector3 last = start;
            for (int frame = 0; frame < 240 && horse.IsMounting; frame++)
            {
                horse.Drive(Vector2.one, true, 1f / 60f);
                Vector3 now = player.transform.position;
                Assert.Less(Vector3.Distance(last, now), 0.12f, "Discontinuous mount trajectory");
                if (horse.MountProgress < 0.35f) Assert.Greater(now.x * side, 0.35f);
                peak = Mathf.Max(peak, now.y);
                last = now;
            }
            Assert.IsFalse(horse.IsMounting);
            Assert.Greater(peak - last.y, 0.15f, "Hips should rise before settling onto the back.");
            Assert.AreEqual(horse.SeatPosition.x, last.x, 0.001f);
            Assert.AreEqual(Vector3.zero, horse.transform.position);
            Assert.AreEqual(0f, horse.transform.eulerAngles.y);
            Assert.AreEqual(1f, horse.Stamina01);
            horse.Drive(new Vector2(side, 1f), true, 0.5f);
            Assert.Greater(horse.TurnLean * side, 0.2f);
            horse.Drive(Vector2.zero, false, 1f);
            Assert.Less(Mathf.Abs(horse.TurnLean), 0.01f);
        }
        finally
        {
            horse.Dismount();
            Object.DestroyImmediate(horse.gameObject);
            Object.DestroyImmediate(player);
            PlayerMove.SetGait(moving, sprinting, crouching, noise);
        }
    }

    [Test]
    public void Riding_LongGallopSpendsOnlyTheMountedHorsesStamina()
    {
        var first = new GameObject("First horse").AddComponent<RideableHorse>();
        var second = new GameObject("Second horse").AddComponent<RideableHorse>();
        var player = new GameObject("Rider").AddComponent<PlayerMove>();
        bool moving = PlayerMove.IsMoving, sprinting = PlayerMove.IsSprinting, crouching = PlayerMove.IsCrouching;
        float noise = PlayerMove.SurfaceNoise;
        float riderStamina = PlayerMove.Stamina01;
        try
        {
            const BindingFlags lifecycle = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(RideableHorse).GetMethod("Awake", lifecycle).Invoke(first, null);
            typeof(RideableHorse).GetMethod("Awake", lifecycle).Invoke(second, null);
            first.Mount(player);
            first.Drive(Vector2.zero, false, 5f);
            for (int i = 0; i < 90; i++)
                first.Drive(Vector2.up, true, 1f);
            Assert.AreEqual(0.5f, first.Stamina01, 0.001f);
            Assert.IsTrue(PlayerMove.IsMovingFast);
            Assert.IsFalse(PlayerMove.IsSprinting);
            Assert.AreEqual(riderStamina, PlayerMove.Stamina01);

            first.Dismount();
            player.transform.position = second.transform.position + Vector3.left;
            second.Mount(player);
            Assert.AreEqual(1f, second.Stamina01);
            second.Dismount();
            player.transform.position = first.transform.position + Vector3.left;
            first.Mount(player);
            Assert.AreEqual(0.5f, first.Stamina01, 0.001f);
            first.Drive(Vector2.zero, false, 5f);
            first.Drive(Vector2.up, true, first.gallopDurationSeconds);
            first.Drive(Vector2.up, true, 1f);
            Assert.AreEqual(0f, first.GallopBlend);
            first.Drive(Vector2.zero, false, 12f);
            first.Drive(Vector2.up, true, 1f);
            Assert.AreEqual(1f, first.GallopBlend);
            first.Drive(Vector2.up, false, 60f);
            Assert.AreEqual(1f, first.Stamina01);
        }
        finally
        {
            if (RideableHorse.IsRiding) RideableHorse.Mounted.Dismount();
            Object.DestroyImmediate(first.gameObject);
            Object.DestroyImmediate(second.gameObject);
            Object.DestroyImmediate(player.gameObject);
            PlayerMove.SetGait(moving, sprinting, crouching, noise);
        }
    }

    [Test]
    public void Riding_SteersBacksUpAndKeepsTheMountedGaitThroughTheGrazingUpdate()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ithappy/Animals_FREE/Prefabs/Horse_001.prefab");
        var horse = Object.Instantiate(prefab);
        var player = new GameObject("Rider", typeof(CharacterController), typeof(PlayerMove));
        bool wasMoving = PlayerMove.IsMoving, wasSprinting = PlayerMove.IsSprinting, wasCrouching = PlayerMove.IsCrouching;
        float noise = PlayerMove.SurfaceNoise;
        try
        {
            horse.transform.localScale = Vector3.one * 1.65f;
            var grazer = horse.AddComponent<AmbientCreature>();
            const BindingFlags lifecycle = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(AmbientCreature).GetMethod("Start", lifecycle).Invoke(grazer, null);
            var mount = horse.GetComponent<RideableHorse>();
            typeof(RideableHorse).GetMethod("Awake", lifecycle).Invoke(mount, null);
            var animator = horse.GetComponent<Animator>();
            animator.Rebind();
            mount.Mount(player.GetComponent<PlayerMove>());
            mount.Drive(Vector2.zero, false, 5f);
            Vector3 start = horse.transform.position;
            mount.Drive(Vector2.right, false, 0.25f);
            Assert.AreEqual(30f, horse.transform.eulerAngles.y, 0.01f);
            Assert.Less(Vector3.ProjectOnPlane(horse.transform.position - start, Vector3.up).magnitude, 0.001f);
            mount.Drive(Vector2.down, true, 0.25f);
            Assert.AreEqual(-mount.walkSpeed * 0.25f, Vector3.Dot(horse.transform.position - start, horse.transform.forward), 0.001f);
            Assert.AreEqual(-1f, animator.GetFloat("PlaybackDirection"));

            mount.Drive(Vector2.up, true, 0.25f);
            Assert.Less(animator.GetFloat("State"), 1f, "Backing up should blend through walking speed before a gallop.");
            mount.Drive(Vector2.up, true, 0.8f);
            typeof(AmbientCreature).GetMethod("Update", lifecycle).Invoke(grazer, null);
            Assert.AreEqual(1f, animator.GetFloat("Vert"));
            Assert.AreEqual(1f, animator.GetFloat("State"));
            Assert.AreEqual(1f, animator.GetFloat("PlaybackDirection"));
            Assert.Greater(animator.speed, 1f);

            animator.Play("Base Layer.Blend Tree", 0, 0f);
            animator.Update(0f);
            typeof(RideableHorse).GetMethod("LateUpdate", lifecycle).Invoke(mount, null);
            float liftedSeat = mount.RiderLift;
            animator.Play("Base Layer.Blend Tree", 0, 0.25f);
            animator.Update(0f);
            typeof(RideableHorse).GetMethod("LateUpdate", lifecycle).Invoke(mount, null);
            Assert.Greater(liftedSeat - mount.RiderLift, 0.04f, "The rider should absorb the rise of the animated back.");

            Vector3 seat = mount.SeatPosition;
            var back = horse.transform.Find("Horse_001_rig/Root/spine.005/spine.006");
            back.position += Vector3.up * 0.2f;
            Vector3 riderPosition = player.transform.position;
            typeof(RideableHorse).GetMethod("LateUpdate", lifecycle).Invoke(mount, null);
            Assert.AreEqual(0.2f, mount.SeatPosition.y - seat.y, 0.001f);
            Assert.AreEqual(0.2f, player.transform.position.y - riderPosition.y, 0.001f);
            mount.Dismount();
            Assert.IsTrue(player.GetComponent<CharacterController>().enabled);
            Assert.IsFalse(grazer.PauseWander);
            Assert.AreEqual(0f, animator.GetFloat("Vert"));
        }
        finally
        {
            Object.DestroyImmediate(horse);
            Object.DestroyImmediate(player);
            PlayerMove.SetGait(wasMoving, wasSprinting, wasCrouching, noise);
        }
    }

    [Test]
    public void StrafeAndBackpedal_UseDirectionalStepsWithoutTurningTheBodyRoot()
    {
        Assert.AreEqual(0f, SurvivalistBody.DirectionalPoseWeight(Vector3.zero));
        Assert.AreEqual(0f, SurvivalistBody.DirectionalPoseWeight(Vector3.forward * 5f));
        Assert.AreEqual(1f, SurvivalistBody.DirectionalPoseWeight(Vector3.right * 5f));
        Assert.AreEqual(1f, SurvivalistBody.DirectionalPoseWeight(Vector3.left * 5f));
        Assert.AreEqual(1f, SurvivalistBody.DirectionalPoseWeight(Vector3.back * 5f));
        float diagonal = SurvivalistBody.DirectionalPoseWeight(new Vector3(1f, 0f, 1f));
        Assert.That(diagonal, Is.InRange(0.1f, 0.9f));
        Assert.AreEqual(diagonal, SurvivalistBody.DirectionalPoseWeight(new Vector3(-1f, 8f, 1f)), 0.0001f);
    }

    [Test]
    public void Grounding_MeasuresTheBootSoleInsteadOfUsingTheFootJointAsTheGround()
    {
        GameObject root = new GameObject("CharacterSoleTest");
        Mesh mesh = new Mesh();
        try
        {
            root.transform.position = new Vector3(100f, 25f, 0f);
            Transform foot = new GameObject("FootJoint").transform;
            foot.SetParent(root.transform, false);
            foot.localPosition = Vector3.up * 0.1f;
            var skin = root.AddComponent<SkinnedMeshRenderer>();
            mesh.vertices = new[] { Vector3.zero, Vector3.right * 0.1f, Vector3.forward * 0.1f };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.bindposes = new[] { foot.worldToLocalMatrix * root.transform.localToWorldMatrix };
            var weight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            mesh.boneWeights = new[] { weight, weight, weight };
            skin.bones = new[] { foot };
            skin.rootBone = foot;
            skin.sharedMesh = mesh;
            var method = typeof(SurvivalistBody).GetMethod("SoleBelowFoot", BindingFlags.Static | BindingFlags.NonPublic);
            float measured = (float)method.Invoke(null, new object[] { new[] { foot }, root.transform });
            Assert.AreEqual(0.1f, measured, 0.001f);
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
        }
    }

    [Test]
    public void SourceAvatar_ReversesBackwardsStrideAndStepsSideways()
    {
        GameObject root = new GameObject("CharacterDirectionalRigTest");
        root.SetActive(false);
        bool previousCrouch = PlayerMove.IsCrouching;
        bool previousAxe = AxeSwing.HasAxe;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            InitializeSourceRig(root);
            var animation = root.AddComponent<PlayerBodyAnimation>();
            typeof(PlayerBodyAnimation).GetMethod("Start", flags).Invoke(animation, null);
            Transform thigh = (Transform)typeof(PlayerBodyAnimation).GetField("leftUpLeg", flags).GetValue(animation);
            Transform knee = (Transform)typeof(PlayerBodyAnimation).GetField("leftLeg", flags).GetValue(animation);
            Assert.IsNotNull(thigh);
            Assert.IsNotNull(knee);
            Assert.That(Vector3.Distance(thigh.position, knee.position), Is.GreaterThan(0.1f),
                "The imported source rig must be initialized before sampling its leg pose.");
            PlayerMove.IsCrouching = false;
            AxeSwing.HasAxe = false;
            Vector3 forward = SampleLeg(animation, thigh, knee, Vector3.forward);
            Vector3 backward = SampleLeg(animation, thigh, knee, Vector3.back);
            Vector3 left = SampleLeg(animation, thigh, knee, Vector3.left);
            Vector3 right = SampleLeg(animation, thigh, knee, Vector3.right);
            Assert.That(Mathf.Abs(forward.z - backward.z), Is.GreaterThan(0.2f),
                "Backpedalling must reverse the actual avatar's fore/aft thigh swing.");
            Assert.That(Mathf.Abs(left.x - right.x), Is.GreaterThan(0.2f),
                "Left/right strafing must produce different lateral steps on the actual rig.");
        }
        finally
        {
            PlayerMove.IsCrouching = previousCrouch;
            AxeSwing.HasAxe = previousAxe;
            Object.DestroyImmediate(root);
        }
    }

    static Vector3 SampleLeg(PlayerBodyAnimation animation, Transform thigh, Transform knee, Vector3 direction)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PlayerBodyAnimation).GetField("speedBlend", flags).SetValue(animation, 1f);
        typeof(PlayerBodyAnimation).GetField("cycle", flags).SetValue(animation, Mathf.PI * 0.5f);
        typeof(PlayerBodyAnimation).GetField("moveDirection", flags).SetValue(animation, direction);
        typeof(PlayerBodyAnimation).GetMethod("UpdatePose", flags).Invoke(animation, new object[] { 0f });
        return animation.transform.InverseTransformDirection((knee.position - thigh.position).normalized);
    }

    [Test]
    public void SupportHand_FollowsTheTranslatedGunGripWithoutStretchingOrTwistingThePalm()
    {
        GameObject root = new GameObject("CharacterSupportHandTest");
        root.SetActive(false);
        try
        {
            Transform upper = new GameObject("Visible upper arm").transform;
            upper.SetParent(root.transform, false);
            Transform lower = new GameObject("Visible forearm").transform;
            lower.SetParent(upper, false);
            lower.localPosition = Vector3.down * 0.4f;
            Transform hand = new GameObject("Visible left palm").transform;
            hand.SetParent(lower, false);
            hand.localPosition = Vector3.down * 0.35f;
            hand.rotation = Quaternion.Euler(40f, 20f, -35f);
            Transform source = new GameObject("Source grip").transform;
            source.SetParent(root.transform, false);
            source.position = new Vector3(0.25f, -0.5f, 0.15f);
            float upperLength = Vector3.Distance(upper.position, lower.position);
            float foreLength = Vector3.Distance(lower.position, hand.position);
            Quaternion palm = hand.rotation;
            Vector3 gunDelta = new Vector3(0.05f, 0.1f, 0.05f);
            typeof(SurvivalistBody).GetMethod("FitWeaponHand", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { upper, lower, hand, source.position + gunDelta, Vector3.left });
            Assert.That(Vector3.Distance(hand.position, source.position + gunDelta), Is.LessThan(0.001f));
            Assert.AreEqual(upperLength, Vector3.Distance(upper.position, lower.position), 0.0001f);
            Assert.AreEqual(foreLength, Vector3.Distance(lower.position, hand.position), 0.0001f);
            Assert.That(Quaternion.Angle(palm, hand.rotation), Is.LessThan(0.01f));
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void CrouchedSourceAvatar_BendsBothKneesForward()
    {
        GameObject root = new GameObject("CharacterCrouchRigTest");
        root.SetActive(false);
        bool previousCrouch = PlayerMove.IsCrouching;
        bool previousAxe = AxeSwing.HasAxe;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            InitializeSourceRig(root);
            var animation = root.AddComponent<PlayerBodyAnimation>();
            typeof(PlayerBodyAnimation).GetMethod("Start", flags).Invoke(animation, null);
            PlayerMove.IsCrouching = true;
            AxeSwing.HasAxe = false;
            typeof(PlayerBodyAnimation).GetField("crouchBlend", flags).SetValue(animation, 1f);
            typeof(PlayerBodyAnimation).GetMethod("UpdatePose", flags).Invoke(animation, new object[] { 0f });
            foreach (string side in new[] { "left", "right" })
            {
                Transform thigh = (Transform)typeof(PlayerBodyAnimation).GetField(side + "UpLeg", flags).GetValue(animation);
                Transform knee = (Transform)typeof(PlayerBodyAnimation).GetField(side + "Leg", flags).GetValue(animation);
                Assert.That(Vector3.Dot(root.transform.forward, knee.position - thigh.position), Is.GreaterThan(0.05f),
                    side + " knee must bend toward the character's forward direction when crouched.");
            }
        }
        finally
        {
            PlayerMove.IsCrouching = previousCrouch;
            AxeSwing.HasAxe = previousAxe;
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void CachedBootContacts_FollowFootRotationWithoutBakingEveryFrame()
    {
        GameObject root = new GameObject("CharacterRotatingSoleTest");
        Mesh mesh = new Mesh();
        Mesh baked = new Mesh();
        try
        {
            root.transform.position = Vector3.up * 3f;
            Transform foot = new GameObject("FootJoint").transform;
            foot.SetParent(root.transform, false);
            foot.localPosition = Vector3.up * 0.1f;
            var skin = root.AddComponent<SkinnedMeshRenderer>();
            var points = new Vector3[8];
            for (int i = 0; i < points.Length; i++)
                points[i] = new Vector3((i & 1) == 0 ? -0.1f : 0.1f,
                    (i & 2) == 0 ? 0f : 0.1f, (i & 4) == 0 ? -0.2f : 0.2f);
            mesh.vertices = points;
            mesh.triangles = new[] { 0, 1, 2, 1, 3, 2, 4, 6, 5, 5, 6, 7 };
            mesh.bindposes = new[] { foot.worldToLocalMatrix * root.transform.localToWorldMatrix };
            var weights = new BoneWeight[points.Length];
            for (int i = 0; i < weights.Length; i++) weights[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            mesh.boneWeights = weights;
            skin.bones = new[] { foot };
            skin.rootBone = foot;
            skin.sharedMesh = mesh;
            var visible = root.AddComponent<SurvivalistBody>();
            const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object contacts = typeof(SurvivalistBody).GetMethod("CacheSoleContacts", staticFlags)
                .Invoke(null, new object[] { new[] { foot }, root.transform });
            typeof(SurvivalistBody).GetField("soleContacts", flags).SetValue(visible, contacts);
            foreach (float pitch in new[] { 0f, 35f, -65f })
            {
                foot.localRotation = Quaternion.Euler(pitch, 20f, 15f);
                skin.BakeMesh(baked);
                float actual = float.PositiveInfinity;
                foreach (Vector3 vertex in baked.vertices)
                    actual = Mathf.Min(actual, skin.transform.TransformPoint(vertex).y);
                float cached = (float)typeof(SurvivalistBody).GetMethod("LowestContact", flags).Invoke(visible, null);
                Assert.AreEqual(actual, cached, 0.001f,
                    "Cached sole contact must track the deformed boot at pitch " + pitch);
            }
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(baked);
        }
    }

    [Test]
    public void ImportedSurvivalistAvatar_MapsHipsToThePelvisAboveItsFeet()
    {
        GameObject prefab = Resources.Load<GameObject>("Characters/Survivalist");
        Assert.IsNotNull(prefab);
        GameObject character = Object.Instantiate(prefab);
        try
        {
            Animator animator = character.GetComponentInChildren<Animator>(true);
            Assert.IsNotNull(animator);
            Assert.IsNotNull(animator.avatar);
            Assert.IsTrue(animator.avatar.isValid);
            Assert.IsTrue(animator.avatar.isHuman);
            animator.Rebind();
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            Assert.IsNotNull(hips);
            Assert.IsNotNull(head);
            Assert.AreEqual("pelvis", hips.name,
                "The humanoid hips must reference the pelvis, never the floor-level root bone.");
            float hipsHeight = character.transform.InverseTransformPoint(hips.position).y;
            float headHeight = character.transform.InverseTransformPoint(head.position).y;
            Assert.That(hipsHeight, Is.GreaterThan(0.5f), "The pelvis must be above the feet.");
            Assert.That(headHeight - hipsHeight, Is.GreaterThan(0.4f));
        }
        finally { Object.DestroyImmediate(character); }
    }

    static void InitializeSourceRig(GameObject root)
    {
        // Imported humanoid joints need one active initialization before an offline sample.
        // The actual game and preview both instantiate this rig active, while these tests keep
        // the procedural component inactive to avoid changing its live singleton.
        root.SetActive(true);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Unarmed Turn Left 90.fbx");
        Assert.IsNotNull(prefab);
        GameObject rig = Object.Instantiate(prefab, root.transform);
        foreach (Animator animator in rig.GetComponentsInChildren<Animator>(true))
        {
            animator.Rebind();
            animator.enabled = false;
        }
        root.SetActive(false);
    }
}
