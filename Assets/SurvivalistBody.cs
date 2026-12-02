using UnityEngine;

/// <summary>
/// Dresses the player as the Survivalist character pack model. The original rig keeps running
/// every animation, IK hand hold and script that targets its bones; it is just no longer drawn.
/// Mocap supplies relaxed forward locomotion. The aiming rig supplies held-weapon and action
/// poses, and blends in its directional gait for crouching, strafing and backpedalling.
/// </summary>
[DefaultExecutionOrder(2000)]
public class SurvivalistBody : MonoBehaviour
{
    public const string BodyName = "SurvivalistBody";

    Animator source;
    Transform body;
    /// <summary>The visible character's right hand bone.</summary>
    public Transform VisibleRightHand => dstHand;
    /// <summary>The visible character's animator (motion-capture clips).</summary>
    public Animator VisibleAnimator { get; private set; }
    HumanPoseHandler from;
    HumanPoseHandler to;
    HumanPose pose;
    HumanPose own;
    Animator moves;       // the Survivalist's own animator (idle / walk / run / jump mocap)
    CharacterController controller;
    bool[] upper;         // muscles taken from the aiming rig: spine, head, arms, fingers
    bool[] armMuscles;
    float speed;
    float airTime;
    float fullPoseWeight;
    float upperPoseWeight;
    float relaxedCrouchWeight;
    float soleBelowFoot;
    Vector3 localVelocity;
    SoleContact[] soleContacts = System.Array.Empty<SoleContact>();

    static readonly int SpeedId = Animator.StringToHash("Speed");
    static readonly int MotionSpeedId = Animator.StringToHash("MotionSpeed");
    static readonly int GroundedId = Animator.StringToHash("Grounded");
    static readonly int FreeFallId = Animator.StringToHash("FreeFall");
    static readonly int JumpId = Animator.StringToHash("Jump");

    /// <summary>
    /// Puts the Survivalist character model on the player. Returns false if the model can't be loaded.
    /// </summary>
    public static bool Apply(Transform player)
    {
        if (player == null || player.GetComponent<SurvivalistBody>() != null)
            return player != null;

        GameObject prefab = Resources.Load<GameObject>("Characters/Survivalist");
        if (prefab == null)
            return false;

        Animator src = null;
        foreach (Animator a in player.GetComponentsInChildren<Animator>(true))
        {
            if (a.avatar != null && a.avatar.isValid && a.avatar.isHuman)
            {
                src = a;
                break;
            }
        }
        if (src == null)
            return false;

        GameObject go = Instantiate(prefab, src.transform == player ? player : src.transform.parent, false);
        go.name = BodyName;
        go.transform.SetPositionAndRotation(src.transform.position, src.transform.rotation);

        Animator dst = go.GetComponentInChildren<Animator>(true);
        if (dst == null || dst.avatar == null || !dst.avatar.isValid || !dst.avatar.isHuman)
        {
            Destroy(go);
            return false;
        }

        // The new body runs its own mocap locomotion; only the upper body follows the aiming rig.
        RuntimeAnimatorController moveSet = Resources.Load<RuntimeAnimatorController>("Characters/SurvivalistMoves");
        dst.runtimeAnimatorController = moveSet;
        dst.applyRootMotion = false;
        dst.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        Transform[] dstFeet = Bones(dst);
        Transform dstHand = dst.GetBoneTransform(HumanBodyBones.RightHand);
        dst.enabled = moveSet != null;
        if (dst.GetComponent<AnimationEventSink>() == null)
            dst.gameObject.AddComponent<AnimationEventSink>();

        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            Destroy(c);
        PlayerCharacterAppearance.Configure(go.transform);

        // The old body stays animated but is never drawn.
        src.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        foreach (Renderer r in src.GetComponentsInChildren<Renderer>(true))
        {
            if (!r.transform.IsChildOf(go.transform) && !IsGun(r.transform))
                r.forceRenderingOff = true;
        }

        SurvivalistBody link = player.gameObject.AddComponent<SurvivalistBody>();
        link.source = src;
        link.body = dst.transform;
        link.from = new HumanPoseHandler(src.avatar, src.transform);
        link.to = new HumanPoseHandler(dst.avatar, dst.transform);
        link.pose = new HumanPose();
        link.srcFeet = Bones(src);
        link.dstFeet = dstFeet;
        link.dstPelvis = dst.GetBoneTransform(HumanBodyBones.Hips);
        link.leftThigh = dst.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        link.leftShin = dst.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        link.leftBoot = dst.GetBoneTransform(HumanBodyBones.LeftFoot);
        link.rightThigh = dst.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        link.rightShin = dst.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        link.rightBoot = dst.GetBoneTransform(HumanBodyBones.RightFoot);
        if (link.leftBoot != null && link.rightBoot != null)
        {
            link.leftBootRest = Quaternion.Inverse(player.rotation) * link.leftBoot.rotation;
            link.rightBootRest = Quaternion.Inverse(player.rotation) * link.rightBoot.rotation;
        }
        foreach (var part in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (part.name == "SK_Military_Backpack1") { link.packMesh = part; break; }
        link.dstRightLower = dst.GetBoneTransform(HumanBodyBones.RightLowerArm);
        link.dstHand = dstHand;
        link.dstLeftUpper = dst.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        link.dstLeftLower = dst.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        link.dstLeftHand = dst.GetBoneTransform(HumanBodyBones.LeftHand);
        link.dstRightUpper = dst.GetBoneTransform(HumanBodyBones.RightUpperArm);
        link.rightPalm = new CarryPalm(dstHand, dst.GetBoneTransform(HumanBodyBones.RightIndexProximal),
            dst.GetBoneTransform(HumanBodyBones.RightMiddleProximal), dst.GetBoneTransform(HumanBodyBones.RightLittleProximal), false);
        link.leftPalm = new CarryPalm(link.dstLeftHand, dst.GetBoneTransform(HumanBodyBones.LeftIndexProximal),
            dst.GetBoneTransform(HumanBodyBones.LeftMiddleProximal), dst.GetBoneTransform(HumanBodyBones.LeftLittleProximal), true);
        link.VisibleAnimator = dst;
        link.moves = moveSet != null ? dst : null;
        link.controller = player.GetComponent<CharacterController>();
        link.own = new HumanPose();
        link.soleBelowFoot = SoleBelowFoot(dstFeet, go.transform);
        link.soleContacts = CacheSoleContacts(dstFeet, go.transform);
        link.upper = new bool[HumanTrait.MuscleCount];
        link.armMuscles = new bool[HumanTrait.MuscleCount];
        for (int i = 0; i < HumanTrait.MuscleCount; i++)
        {
            string n = HumanTrait.MuscleName[i];
            link.upper[i] = !(n.Contains("Leg") || n.Contains("Foot") || n.Contains("Toes"));
            link.armMuscles[i] = IsArmMuscle(n);
        }
        return true;
    }

    Vector3 Feet()
    {
        if (controller != null)
            return transform.TransformPoint(controller.center) - transform.up * (controller.height * 0.5f * transform.lossyScale.y);
        return transform.position;
    }

    void Update()
    {
        if (moves == null || body == null)
            return;

        float dt = Time.deltaTime;
        // Controller velocity comes from the actual collision-limited move, so touching a wall
        // stops the gait and teleporting the root cannot make the character sprint in place.
        Vector3 velocity = controller != null && controller.enabled ? controller.velocity : Vector3.zero;
        bool riding = RideableHorse.IsRiding;
        if (riding || Inventory.IsOpen || PlayerMove.Frozen || CarcassBackCarry.IsHandling ||
            (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead))
            velocity = Vector3.zero;
        localVelocity = transform.InverseTransformDirection(velocity);
        Vector3 planar = Vector3.ProjectOnPlane(velocity, transform.up);
        float target = Mathf.Min(planar.magnitude, 12f);
        speed = Mathf.Lerp(speed, target, 1f - Mathf.Exp(-10f * dt));

        bool grounded = controller == null || controller.isGrounded;
        airTime = grounded ? 0f : airTime + dt;
        MotionState motion = EvaluateMotion(speed, velocity.y, grounded, airTime, riding);
        moves.SetFloat(SpeedId, motion.speed);
        moves.SetFloat(MotionSpeedId, motion.playback);
        moves.SetBool(GroundedId, motion.grounded);
        moves.SetBool(FreeFallId, motion.falling);
        moves.SetBool(JumpId, motion.jumping);
    }

    /// <summary>
    /// Parameters for the motion-capture locomotion clips: speed, playback rate and jump/fall state.
    /// </summary>
    public struct MotionState
    {
        public float speed, playback;
        public bool grounded, jumping, falling;
    }

    /// <summary>The locomotion clips are authored at 2 m/s walk and 6 m/s run.</summary>
    public static MotionState EvaluateMotion(float planarSpeed, float verticalSpeed, bool grounded,
        float airborneSeconds, bool riding)
    {
        if (riding)
            return new MotionState { speed = 0f, playback = 1f, grounded = true };
        planarSpeed = Mathf.Max(0f, planarSpeed);
        bool jumping = !grounded && verticalSpeed > 0.15f;
        return new MotionState
        {
            speed = planarSpeed < 0.1f ? 0f : Mathf.Min(planarSpeed, 6f),
            playback = Mathf.Max(1f, Mathf.Min(planarSpeed / 6f, 2f)),
            grounded = grounded || (!jumping && airborneSeconds < 0.12f),
            jumping = jumping,
            falling = !grounded && !jumping && airborneSeconds >= 0.12f,
        };
    }

    /// <summary>Use the aiming rig's directional steps while keeping the visible root facing aim.</summary>
    public static float DirectionalPoseWeight(Vector3 velocity)
    {
        velocity.y = 0f;
        if (velocity.sqrMagnitude < 0.01f) return 0f;
        return Mathf.Clamp01((1f - velocity.normalized.z) / 0.6f);
    }

    void LateUpdate()
    {
        if (source == null || body == null || from == null || to == null)
            return;
        // A paused Animator has not written a fresh mocap pose. Blending that already blended
        // pose again would keep changing the body while the game is stopped.
        if (Application.isPlaying && Time.deltaTime <= 0f)
            return;

        from.GetHumanPose(ref pose);
        body.SetPositionAndRotation(Feet(), transform.rotation);
        if (moves != null)
        {
            bool riding = RideableHorse.IsRiding;
            bool acting = PlayerBodyAnimation.IsActing();
            bool throwing = PlayerBodyAnimation.ThrowTime >= 0f;
            // Swimming has no mocap clip: the procedural stroke drives the whole body.
            bool swimming = PlayerMove.Swimming && !riding;
            float fullTarget = PlayerMove.IsCrouching || riding || swimming || (acting && !throwing)
                ? 1f : DirectionalPoseWeight(localVelocity);
            bool weapon = !riding && (PlayerShotgun.IsEquipped || Inventory.RodInHand ||
                (Inventory.AxeInHand && AxeSwing.HasAxe));
            float upperTarget = weapon || riding || swimming || acting || CarcassBackCarry.IsCarrying ||
                InventoryWorldDrop.CollectingWood ? 1f : 0f;
            var survival = HuntingGame.Survival.SurvivalStats.Current;
            if (survival != null && !PlayerMove.IsMoving)
                upperTarget = Mathf.Max(upperTarget, Mathf.Max(survival.Fatigue01, survival.Shiver01));
            float blend = 1f - Mathf.Exp(-12f * Time.deltaTime);
            fullPoseWeight = Mathf.Lerp(fullPoseWeight, fullTarget, blend);
            upperPoseWeight = Mathf.Lerp(upperPoseWeight, upperTarget, blend);
            relaxedCrouchWeight = Mathf.Lerp(relaxedCrouchWeight,
                PlayerMove.IsCrouching && !riding && !acting ? 1f : 0f, blend);

            // Keep the clip's spine twist and shoulder rhythm under a two-handed carry.
            float torsoWeight = upperPoseWeight;
            if (weapon && !acting && !InventoryWorldDrop.CollectingWood && !CarcassBackCarry.IsCarrying)
            {
                float gait = PlayerShotgun.IsEquipped ? PlayerShotgun.Instance.WalkingCarry :
                    Mathf.Clamp01(new Vector2(localVelocity.x, localVelocity.z).magnitude / PlayerMove.WalkSpeed);
                torsoWeight *= 1f - gait;
                if (survival != null && !PlayerMove.IsMoving) torsoWeight = Mathf.Max(torsoWeight, Mathf.Max(survival.Fatigue01, survival.Shiver01));
            }
            to.GetHumanPose(ref own);
            for (int i = 0; i < own.muscles.Length && i < pose.muscles.Length; i++)
            {
                float weight = armMuscles[i] ? upperPoseWeight :
                    upper[i] ? Mathf.Max(fullPoseWeight, torsoWeight) : fullPoseWeight;
                own.muscles[i] = Mathf.Lerp(own.muscles[i], pose.muscles[i], weight);
            }
            own.bodyPosition = Vector3.Lerp(own.bodyPosition, pose.bodyPosition, fullPoseWeight);
            own.bodyRotation = Quaternion.Slerp(own.bodyRotation, pose.bodyRotation, fullPoseWeight);
            // HumanPose uses center of mass. Moving both arms can rotate and move the
            // pelvis during conversion even though the feet are playing the idle clip.
            Vector3 gaitPelvis = dstPelvis.position;
            Quaternion gaitRotation = dstPelvis.rotation;
            to.SetHumanPose(ref own);
            if (weapon || throwing)
                dstPelvis.SetPositionAndRotation(Vector3.Lerp(gaitPelvis, dstPelvis.position, fullPoseWeight),
                    Quaternion.Slerp(gaitRotation, dstPelvis.rotation, fullPoseWeight));
        }
        else
            to.SetHumanPose(ref pose);

        // HumanPose stores root-space body translation; keep the visual anchored to the capsule.
        body.SetPositionAndRotation(Feet(), transform.rotation);
        StandOnGround();
        if (RideableHorse.Mounted != null && dstPelvis != null)
            FitRider(RideableHorse.Mounted);
        ApplyRelaxedCrouchArms();
        FollowHands();
        AnimateBottleSip();
        UpdatePackFinish();
        if (Application.isPlaying) UpdateTailorClothes();
        HideOldRig();
    }

    public const float DrinkDuration = 1.6f;
    Transform drinkBottle;
    Transform drinkHead;
    float drinkElapsed;

    /// <summary>Plays the drink-from-bottle animation.</summary>
    public void StartBottleSip()
    {
        if (dstHand == null || dstRightUpper == null || dstRightLower == null) return;
        if (drinkBottle == null)
        {
            drinkHead = VisibleAnimator.GetBoneTransform(HumanBodyBones.Head);
            if (drinkHead == null) return;
            drinkBottle = new GameObject("Water bottle").transform;
            drinkBottle.SetParent(transform, false);
            AddBottlePart("Body", 0f, 0.075f, 0.16f, new Color(0.12f, 0.49f, 0.67f));
            AddBottlePart("Neck", 0.095f, 0.036f, 0.036f, new Color(0.23f, 0.56f, 0.70f));
        }
        drinkElapsed = 0f;
        drinkBottle.gameObject.SetActive(true);
    }

    void AddBottlePart(string partName, float height, float diameter, float length, Color color)
    {
        var part = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        part.name = partName;
        var collider = part.GetComponent<Collider>();
        collider.enabled = false;
        Destroy(collider);
        part.transform.SetParent(drinkBottle, false);
        part.transform.localPosition = Vector3.up * height;
        part.transform.localScale = new Vector3(diameter, length * 0.5f, diameter);
        var tint = new MaterialPropertyBlock();
        tint.SetColor("_BaseColor", color);
        tint.SetColor("_Color", color);
        part.GetComponent<Renderer>().SetPropertyBlock(tint);
    }

    void AnimateBottleSip()
    {
        if (drinkBottle == null || !drinkBottle.gameObject.activeSelf) return;
        drinkElapsed += Time.deltaTime;
        if (drinkElapsed >= DrinkDuration || (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead))
        {
            drinkBottle.gameObject.SetActive(false);
            return;
        }

        float lift = Mathf.SmoothStep(0f, 1f, drinkElapsed / 0.55f)
            * Mathf.SmoothStep(0f, 1f, (DrinkDuration - drinkElapsed) / 0.55f);
        var forward = transform.forward;
        var up = transform.up;
        var orientation = Quaternion.AngleAxis(-100f * lift, transform.right) * transform.rotation;
        var mouth = drinkHead.position + forward * 0.10f + up * 0.035f;
        var grip = mouth - orientation * (Vector3.up * 0.113f);
        CarcassBackCarry.SolveArm(dstRightUpper, dstRightLower, dstHand, grip,
            transform.right - up, lift);
        drinkBottle.SetPositionAndRotation(dstHand.position, orientation);
    }

    GameObject woolCap, trailCloak, poncho, greatcoat;
    void FitOuterwear(ref GameObject garment, bool worn, bool wide)
    {
        if (worn && garment == null)
        {
            garment = new GameObject(wide ? "Amber rain poncho" : "Burgundy greatcoat", typeof(MeshFilter), typeof(MeshRenderer));
            garment.transform.SetParent(transform, false);
            const int sides = 16;
            var vertices = new Vector3[sides * 3];
            var triangles = new int[sides * 12];
            for (int i = 0; i < sides; i++)
            {
                float a = i * (2f * Mathf.PI / sides);
                Vector3 ring = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                vertices[i] = Vector3.Scale(ring, new Vector3(0.13f,0,0.13f)) + Vector3.up * 0.19f;
                vertices[i+sides] = Vector3.Scale(ring, new Vector3(0.27f,0,0.19f)) + Vector3.up * 0.09f;
                vertices[i+2*sides] = Vector3.Scale(ring, new Vector3(wide ? 0.44f : 0.31f,0,0.25f)) - Vector3.up * (wide ? 0.46f : 0.77f);
                for (int j = 0; j < 2; j++)
                {
                    int v = j*sides+i, next = j*sides+(i+1)%sides, k = i*12+j*6;
                    triangles[k]=v; triangles[k+1]=next; triangles[k+2]=v+sides;
                    triangles[k+3]=next; triangles[k+4]=next+sides; triangles[k+5]=v+sides;
                }
            }
            var mesh = new Mesh { vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            garment.GetComponent<MeshFilter>().sharedMesh = mesh;
            garment.GetComponent<Renderer>().sharedMaterial = MeshForge.Lit(garment.name, wide ? new Color(0.94f,0.62f,0.08f) : new Color(0.56f,0.12f,0.23f), 0.22f);
        }
        if (garment == null) return;
        garment.SetActive(worn && !PlayerView.IsFirstPerson());
        if (garment.activeSelf)
        {
            Transform chest = VisibleAnimator.GetBoneTransform(HumanBodyBones.Chest);
            if (chest != null) garment.transform.SetPositionAndRotation(chest.position, transform.rotation);
        }
    }
    GameObject scarf, sash, headband;

    void FitBand(ref GameObject model, bool worn, HumanBodyBones joint, float rise, Vector3 size, string label, Color color)
    {
        if (worn && model == null)
        {
            Transform bone = VisibleAnimator.GetBoneTransform(joint);
            if (bone == null) return;
            model = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            model.name = label;
            var collider = model.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            model.transform.SetPositionAndRotation(bone.position + transform.up * rise, transform.rotation);
            model.transform.localScale = size;
            model.transform.SetParent(bone, true);
            model.GetComponent<Renderer>().sharedMaterial = MeshForge.Lit(label, color, 0.12f);
        }
        if (model != null) model.SetActive(worn && !PlayerView.IsFirstPerson());
    }
    Transform capBone, cloakBone;
    Mesh cloakMesh;

    void UpdateTailorClothes()
    {
        var wearer = HuntingGame.Survival.SurvivalStats.Current;
        if (wearer == null || VisibleAnimator == null) return;
        FitBand(ref scarf, wearer.Wears(HuntingGame.Survival.ClothingPiece.Scarf), HumanBodyBones.Neck,
            0.015f, new Vector3(0.23f, 0.052f, 0.22f), "Rust wool scarf", new Color(0.62f, 0.22f, 0.12f));
        FitBand(ref sash, wearer.Wears(HuntingGame.Survival.ClothingPiece.Sash), HumanBodyBones.Hips,
            0.09f, new Vector3(0.37f, 0.055f, 0.28f), "Indigo waist sash", new Color(0.25f, 0.22f, 0.52f));
        FitBand(ref headband, wearer.Wears(HuntingGame.Survival.ClothingPiece.Headband), HumanBodyBones.Head,
            0.11f, new Vector3(0.23f, 0.019f, 0.25f), "Ochre headband", new Color(0.80f, 0.52f, 0.16f));
        FitOuterwear(ref poncho, wearer.Wears(HuntingGame.Survival.ClothingPiece.Poncho), true);
        FitOuterwear(ref greatcoat, wearer.Wears(HuntingGame.Survival.ClothingPiece.Greatcoat), false);
        bool cap = wearer.Wears(HuntingGame.Survival.ClothingPiece.WoolCap);
        bool cloak = wearer.Wears(HuntingGame.Survival.ClothingPiece.TrailCloak);
        if (cap && woolCap == null)
        {
            capBone = VisibleAnimator.GetBoneTransform(HumanBodyBones.Head);
            woolCap = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            woolCap.name = "Wool cap";
            var collider = woolCap.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            woolCap.transform.SetParent(transform, false);
            woolCap.transform.localScale = new Vector3(0.24f, 0.18f, 0.27f);
            woolCap.GetComponent<Renderer>().sharedMaterial = MeshForge.Lit("TailorWool", new Color(0.25f, 0.37f, 0.43f), 0.1f);
        }
        if (cloak && trailCloak == null)
        {
            cloakBone = VisibleAnimator.GetBoneTransform(HumanBodyBones.Chest);
            trailCloak = new GameObject("Trail cloak", typeof(MeshFilter), typeof(MeshRenderer));
            trailCloak.transform.SetParent(transform, false);
            var mesh = new Mesh { name = "Draped cloak" };
            mesh.vertices = new[] {
                new Vector3(-0.21f, 0.05f, 0f), new Vector3(0f, 0.07f, -0.09f), new Vector3(0.21f, 0.05f, 0f),
                new Vector3(-0.27f, -0.35f, -0.08f), new Vector3(0f, -0.35f, -0.22f), new Vector3(0.27f, -0.35f, -0.08f),
                new Vector3(-0.33f, -0.76f, -0.15f), new Vector3(0f, -0.80f, -0.24f), new Vector3(0.33f, -0.76f, -0.15f) };
            mesh.triangles = new[] { 0,1,3, 1,4,3, 1,2,4, 2,5,4, 3,4,6, 4,7,6, 4,5,7, 5,8,7 };
            mesh.RecalculateNormals();
            cloakMesh = mesh;
            trailCloak.GetComponent<MeshFilter>().sharedMesh = mesh;
            trailCloak.GetComponent<Renderer>().sharedMaterial = MeshForge.Lit("TailorCloak", new Color(0.23f, 0.34f, 0.22f), 0.12f);
        }
        bool visible = !PlayerView.IsFirstPerson();
        if (woolCap != null)
        {
            woolCap.SetActive(visible && cap && capBone != null);
            if (woolCap.activeSelf) woolCap.transform.SetPositionAndRotation(capBone.position + transform.up * 0.16f, transform.rotation);
        }
        if (trailCloak != null)
        {
            trailCloak.SetActive(visible && cloak && cloakBone != null);
            if (trailCloak.activeSelf) trailCloak.transform.SetPositionAndRotation(cloakBone.position + transform.up * 0.13f - transform.forward * 0.09f, transform.rotation);
        }
    }

    void ApplyRelaxedCrouchArms()
    {
        if (moves == null || RideableHorse.IsRiding || PlayerBodyAnimation.IsActing()) return;
        // Keep the mocap's relaxed palms while bringing hanging arms slightly forward of the
        // leaned torso. Weapon, carry and interaction arm poses remain authoritative.
        float weight = relaxedCrouchWeight * (1f - upperPoseWeight);
        if (weight <= 0.001f) return;
        Quaternion forward = Quaternion.AngleAxis(-15f * weight, transform.right);
        if (dstLeftUpper != null) dstLeftUpper.rotation = forward * dstLeftUpper.rotation;
        if (dstRightUpper != null) dstRightUpper.rotation = forward * dstRightUpper.rotation;
    }

    // Foot joints sit above the boot soles. Correct only a grounded body, never an airborne tuck
    // or a seated rider, and include the measured sole depth instead of sinking the boots.
    void StandOnGround()
    {
        RideableHorse horse = RideableHorse.Mounted;
        float weight = horse != null ? 1f - Mathf.SmoothStep(0f, 1f, horse.MountProgress / 0.24f) : 1f;
        // A swimmer floats: never pull the boots down onto the lake bed.
        if (weight <= 0f || PlayerMove.Swimming || (horse == null && controller != null && !controller.isGrounded))
            return;
        float low = LowestContact();
        if (float.IsPositiveInfinity(low))
            low = Lowest(dstFeet) - soleBelowFoot;
        if (float.IsPositiveInfinity(low))
            return;
        body.position += Vector3.up * ((Feet().y + 0.015f - low) * weight);
    }

    void FitRider(RideableHorse horse)
    {
        float p = horse.MountProgress;
        if (p <= 0f) return;
        Vector3 right = horse.transform.right, forward = horse.transform.forward;
        float lift = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.16f, 0.55f, p));
        // The capsule follows the mounting arc. Pin the pelvis relative to that moving
        // capsule so retargeting does not pull the character straight onto the saddle.
        Vector3 hips = Feet() + Vector3.up * (1.02f + horse.RiderLift);
        float stride = Mathf.Sin(horse.StrideAngle);
        hips += right * (0.022f * stride * horse.WalkBlend + 0.035f * horse.TurnLean);
        hips += forward * (0.035f * stride * horse.GallopBlend);
        body.position += (hips - dstPelvis.position) * lift;

        Vector3 seat = horse.SeatPosition;
        float side = horse.MountSide;
        float grip = Mathf.SmoothStep(0f, 1f, p / 0.22f);
        float seated = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.56f, 0.95f, p));
        Vector3 support = seat + right * (side * 0.16f) + Vector3.up * 0.045f;
        Vector3 hands = seat + forward * (0.34f + 0.06f * horse.GallopBlend) + Vector3.up * 0.32f;
        hands += forward * (0.025f * stride * horse.WalkBlend + 0.04f * stride * horse.GallopBlend);
        Vector3 left = Vector3.Lerp(support - forward * (side * 0.16f), hands - right * 0.12f, seated);
        Vector3 rightHand = Vector3.Lerp(support + forward * (side * 0.16f), hands + right * 0.12f, seated);
        CarcassBackCarry.SolveArm(dstLeftUpper, dstLeftLower, dstLeftHand, left, -right - Vector3.up, grip);
        CarcassBackCarry.SolveArm(dstRightUpper, dstRightLower, dstHand, rightHand, right - Vector3.up, grip);

        float legWidth = Mathf.Clamp((seat.y - horse.transform.position.y) * 0.25f, 0.27f, 0.40f);
        float nearFoot = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.39f, p));
        float farFoot = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.76f, 0.96f, p));
        FitRidingBoot(horse, leftThigh, leftShin, leftBoot, leftBootRest, -1f, legWidth, side < 0f ? nearFoot : farFoot);
        FitRidingBoot(horse, rightThigh, rightShin, rightBoot, rightBootRest, 1f, legWidth, side > 0f ? nearFoot : farFoot);

        // Guide the trailing boot up and behind the rider, then down the opposite flank.
        if (p <= 0.28f || p >= 0.94f) return;
        float cross = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.31f, 0.88f, p));
        float arc = Mathf.Sin(Mathf.PI * cross);
        Vector3 boot = seat + right * (side * Mathf.Lerp(0.56f, -0.37f, cross))
            - forward * (0.10f + 0.37f * arc) + Vector3.up * (-0.53f + 0.76f * arc);
        float guide = Mathf.SmoothStep(0f, 1f, (p - 0.28f) / 0.13f)
            * (1f - Mathf.SmoothStep(0f, 1f, (p - 0.79f) / 0.15f));
        bool useRight = side < 0f;
        CarcassBackCarry.SolveArm(useRight ? rightThigh : leftThigh, useRight ? rightShin : leftShin,
            useRight ? rightBoot : leftBoot, boot, forward - right * side, guide);
    }

    static void FitRidingBoot(RideableHorse horse, Transform thigh, Transform shin, Transform boot,
        Quaternion rest, float side, float width, float weight)
    {
        if (weight <= 0f || boot == null || thigh == null || shin == null) return;
        Transform frame = horse.transform;
        float length = Vector3.Distance(thigh.position, shin.position) + Vector3.Distance(shin.position, boot.position);
        Vector3 ankle = horse.SeatPosition + frame.right * (side * width) - frame.up * (length * 0.74f)
            + frame.forward * (0.035f + 0.035f * horse.GallopBlend);
        Quaternion before = boot.rotation;
        CarcassBackCarry.SolveArm(thigh, shin, boot, ankle, frame.forward + frame.right * (side * 0.67f), weight);
        boot.rotation = Quaternion.Slerp(before, frame.rotation * Quaternion.Euler(-5f, side * 8f, 0f) * rest, weight);
    }

    void UpdatePackFinish()
    {
        var bag = Inventory.Instance;
        if (packMesh == null || bag == null || lastPackFinish == bag.PackFinish) return;
        lastPackFinish = bag.PackFinish;
        if (packProperties == null) packProperties = new MaterialPropertyBlock();
        packMesh.GetPropertyBlock(packProperties, 0);
        Color tint = Inventory.PackFinishes[lastPackFinish].tint;
        packProperties.SetColor("_BaseColor", tint);
        packProperties.SetColor("_Color", tint);
        packMesh.SetPropertyBlock(packProperties, 0);
    }

    static bool IsArmMuscle(string name) => name.Contains("Shoulder") || name.Contains("Arm") ||
        name.Contains("Hand") || name.Contains("Finger") || name.Contains("Thumb") ||
        name.Contains("Index") || name.Contains("Middle") || name.Contains("Ring") ||
        name.Contains("Little");

    struct SoleContact
    {
        public Transform bone0, bone1, bone2, bone3;
        public Vector3 local0, local1, local2, local3;
        public BoneWeight weights;
        public long key;

        /// <summary>World position of this skinned point on the boot sole, from its bone weights.</summary>
        public Vector3 Position()
        {
            Vector3 p = Vector3.zero;
            if (bone0 != null && weights.weight0 > 0f) p += bone0.TransformPoint(local0) * weights.weight0;
            if (bone1 != null && weights.weight1 > 0f) p += bone1.TransformPoint(local1) * weights.weight1;
            if (bone2 != null && weights.weight2 > 0f) p += bone2.TransformPoint(local2) * weights.weight2;
            if (bone3 != null && weights.weight3 > 0f) p += bone3.TransformPoint(local3) * weights.weight3;
            return p;
        }
    }

    float LowestContact()
    {
        float low = float.PositiveInfinity;
        for (int i = 0; i < soleContacts.Length; i++)
            low = Mathf.Min(low, soleContacts[i].Position().y);
        return low;
    }

    static SoleContact[] CacheSoleContacts(Transform[] feet, Transform root)
    {
        // Keep the extrema in 26 directions for each foot/toe. These small support hulls move
        // with the original skin weights, including toe flex, without baking a mesh every frame.
        const int directions = 26;
        var best = new float[feet.Length * directions];
        var contacts = new SoleContact[best.Length];
        var found = new bool[best.Length];
        for (int i = 0; i < best.Length; i++) best[i] = float.NegativeInfinity;
        int skinIndex = 0;
        foreach (SkinnedMeshRenderer skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
        {
            skinIndex++;
            Mesh mesh = skin.sharedMesh;
            if (!skin.enabled || mesh == null || !mesh.isReadable) continue;
            Vector3[] vertices = mesh.vertices;
            BoneWeight[] weights = mesh.boneWeights;
            Matrix4x4[] bind = mesh.bindposes;
            Transform[] bones = skin.bones;
            if (weights.Length != vertices.Length || bind.Length != bones.Length) continue;
            for (int v = 0; v < vertices.Length; v++)
            {
                BoneWeight w = weights[v];
                int dominant = w.boneIndex0;
                float largest = w.weight0;
                if (w.weight1 > largest) { dominant = w.boneIndex1; largest = w.weight1; }
                if (w.weight2 > largest) { dominant = w.boneIndex2; largest = w.weight2; }
                if (w.weight3 > largest) dominant = w.boneIndex3;
                if (dominant < 0 || dominant >= bones.Length) continue;
                int foot = System.Array.IndexOf(feet, bones[dominant]);
                if (foot < 0 || feet[foot] == null) continue;
                var sample = new SoleContact
                {
                    bone0 = bones[w.boneIndex0], bone1 = bones[w.boneIndex1],
                    bone2 = bones[w.boneIndex2], bone3 = bones[w.boneIndex3],
                    local0 = bind[w.boneIndex0].MultiplyPoint3x4(vertices[v]),
                    local1 = bind[w.boneIndex1].MultiplyPoint3x4(vertices[v]),
                    local2 = bind[w.boneIndex2].MultiplyPoint3x4(vertices[v]),
                    local3 = bind[w.boneIndex3].MultiplyPoint3x4(vertices[v]),
                    weights = w, key = ((long)skinIndex << 32) | (uint)v,
                };
                Vector3 local = feet[foot].InverseTransformPoint(sample.Position());
                int direction = 0;
                for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                for (int z = -1; z <= 1; z++)
                {
                    if (x == 0 && y == 0 && z == 0) continue;
                    int index = foot * directions + direction++;
                    float dot = Vector3.Dot(local, new Vector3(x, y, z));
                    if (dot <= best[index]) continue;
                    best[index] = dot;
                    contacts[index] = sample;
                    found[index] = true;
                }
            }
        }
        var result = new System.Collections.Generic.List<SoleContact>();
        var unique = new System.Collections.Generic.HashSet<long>();
        for (int i = 0; i < contacts.Length; i++)
            if (found[i] && unique.Add(contacts[i].key)) result.Add(contacts[i]);
        return result.ToArray();
    }

    static float SoleBelowFoot(Transform[] feet, Transform root)
    {
        float joints = Lowest(feet);
        if (float.IsPositiveInfinity(joints)) return 0f;
        float sole = float.PositiveInfinity;
        Mesh baked = new Mesh();
        try
        {
            foreach (SkinnedMeshRenderer skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (!skin.enabled || skin.sharedMesh == null) continue;
                skin.BakeMesh(baked);
                foreach (Vector3 vertex in baked.vertices)
                    sole = Mathf.Min(sole, skin.transform.TransformPoint(vertex).y);
            }
        }
        finally
        {
            if (Application.isPlaying) Destroy(baked);
            else DestroyImmediate(baked);
        }
        return float.IsPositiveInfinity(sole) ? 0f : Mathf.Clamp(joints - sole, 0f, 0.25f);
    }

    // The held gun is placed by the old rig's hand; carry it over to the new body's hand.
    void FollowHands()
    {
        var playerGun = PlayerShotgun.Instance;
        Transform gun = playerGun != null ? playerGun.HandGun : null;
        if (playerGun == null || dstLeftUpper == null || dstRightUpper == null) return;
        bool held = gun != null && gun.gameObject.activeInHierarchy && !CarcassBackCarry.IsCarrying;
        if (held) gun.position += dstRightUpper.position - playerGun.ThirdPersonAnchor;
        Vector3 shoulders = (dstLeftUpper.position + dstRightUpper.position) * 0.5f;
        Vector3 bodyUp = (shoulders - dstPelvis.position).normalized;
        Vector3 forward = Vector3.Cross(dstRightUpper.position - dstLeftUpper.position, bodyUp);
        Quaternion torso = forward.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(forward, bodyUp) : transform.rotation;
        playerGun.PoseBackpackGuns(Inventory.Instance, shoulders, torso);
        if (!held || (RideableHorse.IsRiding && playerGun.PackTransfer <= 0f)) return;
        playerGun.GetGripTargets(out Vector3 right, out Vector3 left);
        float carry = playerGun.CarryGripWeight;
        rightPalm.Fit(dstHand, gun.rotation, carry, ref right);
        leftPalm.Fit(dstLeftHand, Quaternion.LookRotation(gun.right + gun.up * 0.45f, gun.forward), carry, ref left);
        float transfer = playerGun.PackTransfer;
        if (transfer > 0f && Inventory.Instance != null)
        {
            float support = 1f - Mathf.SmoothStep(0f, 1f, transfer / 0.55f);
            float grasp = Mathf.SmoothStep(0f, 1f, PlayerShotgun.GunPresent / 0.18f);
            Vector3 elbow = torso * Vector3.Lerp(Vector3.down, Vector3.back, transfer);
            Vector3 relaxed = torso * new Vector3(0f, -0.53f, 0.075f);
            right = Vector3.Lerp(dstRightUpper.position + relaxed, right, grasp);
            left = Vector3.Lerp(dstLeftUpper.position + relaxed, left, grasp);
            CarcassBackCarry.SolveArm(dstRightUpper, dstRightLower, dstHand, right, elbow + transform.right,
                playerGun.LeftPackLane ? support : 1f);
            CarcassBackCarry.SolveArm(dstLeftUpper, dstLeftLower, dstLeftHand, left, elbow - transform.right,
                playerGun.LeftPackLane ? 1f : support);
            return;
        }
        if (dstLeftUpper != null && dstLeftLower != null && dstLeftHand != null)
        {
            float reach = Vector3.Distance(dstLeftUpper.position, dstLeftLower.position)
                + Vector3.Distance(dstLeftLower.position, dstLeftHand.position) - 0.01f;
            Vector3 toGrip = left - dstLeftUpper.position;
            if (reach > 0f && toGrip.magnitude > reach)
            {
                Vector3 shift = Vector3.ClampMagnitude(toGrip.normalized * reach - toGrip, 0.10f);
                gun.position += shift;
                left += shift;
                right += shift;
            }
        }
        FitWeaponHand(dstRightUpper, dstRightLower, dstHand, right, transform.right * 0.6f - transform.up);
        FitWeaponHand(dstLeftUpper, dstLeftLower, dstLeftHand, left, -transform.right * 0.6f - transform.up);
    }

    // Calibrate to the visible mesh. A wrist joint at the grip leaves the
    // glove beside it, and imported hand bones have different local axes.
    struct CarryPalm
    {
        Quaternion frame;
        Vector3 offset;
        bool mapped;

        /// <summary>
        /// Measures how a hand's palm sits relative to its wrist bone, so held items can be gripped in the
        /// palm.
        /// </summary>
        public CarryPalm(Transform hand, Transform index, Transform middle, Transform little, bool left)
        {
            mapped = HandAxeGrip.TryPalmFrame(hand, index, middle, little, out Vector3 center, out Quaternion worldFrame, left);
            frame = mapped ? Quaternion.Inverse(hand.rotation) * worldFrame : Quaternion.identity;
            offset = mapped ? hand.InverseTransformPoint(center) : Vector3.zero;
        }

        /// <summary>
        /// Turns the hand toward a grip rotation and shifts the arm target so the palm, not the wrist,
        /// lands on the target.
        /// </summary>
        public void Fit(Transform hand, Quaternion grip, float weight, ref Vector3 target)
        {
            if (!mapped || weight <= 0f) return;
            hand.rotation = Quaternion.Slerp(hand.rotation, grip * Quaternion.Inverse(frame), weight);
            target -= hand.TransformVector(offset) * weight;
        }

        /// <summary>World position of the palm centre.</summary>
        public Vector3 Center(Transform hand) => hand.TransformPoint(offset);
    }

    CarryPalm rightPalm, leftPalm;

    /// <summary>
    /// Moves the visible right hand toward a point while building a campfire and returns where it reached.
    /// </summary>
    public Vector3 PlaceCampfireHand(Vector3 target, Quaternion grip, float weight)
    {
        if (dstHand == null) return target;
        rightPalm.Fit(dstHand, grip, weight, ref target);
        Quaternion rotation = dstHand.rotation;
        CarcassBackCarry.SolveArm(dstRightUpper, dstRightLower, dstHand, target,
            transform.right * 0.8f - transform.up, weight);
        dstHand.rotation = rotation;
        return rightPalm.Center(dstHand);
    }

    /// <summary>Puts the visible left hand on the fishing reel's crank knob.</summary>
    public void PlaceReelHand(Vector3 knob, Quaternion rotation)
    {
        if (dstLeftHand == null) return;
        leftPalm.Fit(dstLeftHand, rotation, 1f, ref knob);
        FitWeaponHand(dstLeftUpper, dstLeftLower, dstLeftHand, knob, -transform.right * 0.6f - transform.up);
    }

    static void FitWeaponHand(Transform upper, Transform lower, Transform hand, Vector3 target, Vector3 elbowHint)
    {
        if (hand == null) return;
        Quaternion palm = hand.rotation;
        CarcassBackCarry.SolveArm(upper, lower, hand, target, elbowHint, 1f);
        hand.rotation = palm;
    }

    /// <summary>
    /// True for renderers of the old placeholder rig that stay hidden under the visible character.
    /// </summary>
    public bool IsHiddenSourceRenderer(Renderer renderer)
    {
        return source != null && body != null && renderer.transform.IsChildOf(source.transform)
            && !renderer.transform.IsChildOf(body) && !IsGun(renderer.transform);
    }

    void HideOldRig()
    {
        // Things later added under the old rig (hats, held props) must stay hidden too.
        if (Time.frameCount % 30 == 0)
        {
            foreach (SkinnedMeshRenderer r in source.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (!r.forceRenderingOff && !r.transform.IsChildOf(body) && !IsGun(r.transform))
                    r.forceRenderingOff = true;
            }
        }
    }

    Transform dstPelvis, dstRightLower, dstHand;
    Transform leftThigh, leftShin, leftBoot, rightThigh, rightShin, rightBoot;
    Quaternion leftBootRest, rightBootRest;
    SkinnedMeshRenderer packMesh;
    int lastPackFinish = -1;
    MaterialPropertyBlock packProperties;
    Transform dstLeftUpper, dstLeftLower, dstLeftHand, dstRightUpper;
    Transform[] srcFeet = System.Array.Empty<Transform>();
    Transform[] dstFeet = System.Array.Empty<Transform>();

    static float Lowest(Transform[] feet)
    {
        float low = float.PositiveInfinity;
        for (int i = 0; i < feet.Length; i++)
            if (feet[i] != null && feet[i].position.y < low)
                low = feet[i].position.y;
        return low;
    }

    static Transform[] Bones(Animator a)
    {
        var list = new System.Collections.Generic.List<Transform>(4);
        HumanBodyBones[] ids = { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes };
        foreach (HumanBodyBones id in ids)
        {
            Transform b = a.GetBoneTransform(id);
            if (b != null)
                list.Add(b);
        }
        return list.ToArray();
    }

    static bool IsGun(Transform t)
    {
        for (; t != null; t = t.parent)
        {
            string n = t.name;
            if (n == "Shotgun" || n == "Rifle" || n == "Sniper" || n == "Pistol" || n == "SMG"
                || n == "HandAxe" || n == "FallingAxe" || n == "RightWeaponSlot")
                return true;
        }
        return false;
    }

    void OnDestroy()
    {
        if (poncho != null) Destroy(poncho.GetComponent<MeshFilter>().sharedMesh);
        if (greatcoat != null) Destroy(greatcoat.GetComponent<MeshFilter>().sharedMesh);
        if (cloakMesh != null) Destroy(cloakMesh);
        from?.Dispose();
        to?.Dispose();
    }
}


