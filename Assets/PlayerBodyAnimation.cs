using UnityEngine;

/// <summary>
/// Procedural body animation for the hunter's skeleton: walking and running strides, crouching, jumping,
/// riding and mounting, swimming (breaststroke and treading water), and action poses for chopping,
/// throwing, lighting fires, carrying and holding the shotgun, axe or fishing rod. Runs after other scripts
/// each frame and writes bone rotations directly.
/// </summary>
[DefaultExecutionOrder(100)]
public class PlayerBodyAnimation : MonoBehaviour
{
    public const float ThrowCock = 0.42f;
    public const float ThrowHold = 0.07f;
    public const float ThrowSnap = 0.16f;
    public const float ThrowRecover = 0.32f;
    public const float ThrowRelease = ThrowCock + ThrowHold + ThrowSnap * 0.8f;
    /// <summary>Seconds into the current axe throw, or -1 when not throwing.</summary>
    public static float ThrowTime => Instance != null ? Instance.throwTime : -1f;
    /// <summary>True while the fire-lighting animation is playing.</summary>
    public static bool IsLightingFire => Instance != null && Instance.lightTime >= 0f;
    public const float ChopWindup = 0.42f;
    public const float ChopStrike = 0.17f;
    public const float ChopContact = 0.12f;
    public const float ChopPull = 0.22f;
    public const float ChopRecover = 0.34f;

    /// <summary>The active player's body animator, or null before the player exists.</summary>
    public static PlayerBodyAnimation Instance { get; private set; }
    /// <summary>
    /// Current chop weights (x = lift, y = drive, z = release), or zero when not chopping.
    /// </summary>
    public static Vector3 CurrentChopPose => Instance != null && Instance.chopTime >= 0f ? Instance.chopPose : Vector3.zero;

    CharacterController controller;
    PlayerMove movement;
    Vector3 moveDirection = Vector3.forward;
    float crouchBlend;
    float cycle;
    float speedBlend;
    /// <summary>
    /// How much the legs are walking or running on the ground (0 standing, 1 walking, 2 running); zero
    /// while riding or airborne. Used to sway held items in step.
    /// </summary>
    public float GroundGait => RideableHorse.IsRiding ? 0f : speedBlend * (1f - airBlend);
    /// <summary>Current stride angle in radians, so held items can bob in time with the steps.</summary>
    public float StridePhase => cycle;
    float airBlend;
    float fatiguePoseWeight;
    float throwTime = -1f;
    float chopTime = -1f;
    Vector3 chopPose;
    float pickupBlend;
    float carryBlend;
    float lightTime = -1f;

    // Swimming: breaststroke while moving, treading water while still.
    float swimBlend;        // 0 on land, 1 in deep water
    float swimMove;         // 0 treading, 1 full stroke
    float swimRise;         // -1 diving, 1 surfacing
    float strokePhase;      // 0..1 through one breaststroke
    float treadAngle;       // radians, sculling and leg circles
    float swimBodyPitch;    // forward tilt of the whole body from the hips
    Vector3 swimArmR, swimForeR, swimArmL, swimForeL, swimPalmR, swimPalmL;
    Vector3[] swimFingerEuler;
    Vector3 swimChestUp = Vector3.up, swimChestRight = Vector3.right;
    float rodArmYaw;

    Transform hips;
    Transform spine;
    Transform spine1;
    Transform spine2;
    Transform neck;
    Transform leftShoulder;
    Transform rightShoulder;
    Transform leftUpLeg;
    Transform rightUpLeg;
    Transform leftLeg;
    Transform rightLeg;
    Transform leftFoot;
    Transform rightFoot;
    Transform leftArm;
    Transform rightArm;
    Transform leftForeArm;
    Transform rightForeArm;
    Transform leftHand;
    Transform rightHand;
    Transform[] leftFingers;
    Transform[] rightFingers;
    Quaternion[] leftFingerBind;
    Quaternion[] rightFingerBind;
    Vector3[] restFingerEuler;
    Vector3[] gripFingerEuler;

    Quaternion hipsRot;
    Quaternion spineRot;
    Quaternion spine1Rot;
    Quaternion spine2Rot;
    Quaternion neckRot;
    Quaternion leftShoulderRot;
    Quaternion rightShoulderRot;
    Quaternion leftUpLegRot;
    Quaternion rightUpLegRot;
    Quaternion leftLegRot;
    Quaternion rightLegRot;
    Quaternion leftFootRot;
    Quaternion rightFootRot;
    Quaternion leftArmRot;
    Quaternion rightArmRot;
    Quaternion leftForeArmRot;
    Quaternion rightForeArmRot;
    Quaternion leftHandRot;
    Quaternion rightHandRot;
    Vector3 hipsPos;
    Animator[] animators;
    bool ready;

    void Awake()
    {
        Instance = this;
        animators = GetComponentsInChildren<Animator>(true);
        for (int i = 0; i < animators.Length; i++)
            if (!IsVisibleBodyAnimator(animators[i])) animators[i].enabled = false;
    }

    static bool IsVisibleBodyAnimator(Animator animator)
    {
        for (Transform t = animator.transform; t != null; t = t.parent)
            if (t.name == SurvivalistBody.BodyName) return true;
        return false;
    }

    void Start()
    {
        controller = GetComponent<CharacterController>();
        movement = GetComponent<PlayerMove>();
        CachePose();
        ready = true;
    }

    /// <summary>
    /// Drives the axe-throw pose. Pass seconds since the throw began, or a negative value to end it.
    /// </summary>
    public static void SetThrowTime(float elapsed)
    {
        if (Instance == null)
            return;
        Instance.throwTime = elapsed;
        if (elapsed >= 0f) Instance.chopTime = -1f;
    }

    /// <summary>Starts the axe chop pose; the chop weights then come from <c>SetChopPose</c>.</summary>
    public static void PlayChop()
    {
        if (Instance == null)
            return;
        Instance.chopTime = 0f;
        Instance.chopPose = Vector3.zero;
        Instance.throwTime = -1f;
    }

    /// <summary>
    /// Sets the chop weights each frame: x = lift (wind-up), y = drive (strike), z = release (pull out and
    /// recover), each 0–1.
    /// </summary>
    public static void SetChopPose(Vector3 pose)
    {
        if (Instance == null) return;
        Instance.chopTime = 0f;
        Instance.chopPose = new Vector3(Mathf.Clamp01(pose.x), Mathf.Clamp01(pose.y), Mathf.Clamp01(pose.z));
    }

    /// <summary>Ends the chop pose and returns the arms to their carry pose.</summary>
    public static void EndChop()
    {
        if (Instance == null) return;
        Instance.chopTime = -1f;
        Instance.chopPose = Vector3.zero;
    }

    /// <summary>Starts the kneel-and-strike animation for lighting a campfire.</summary>
    public static void PlayLightFire()
    {
        if (Instance == null)
            return;
        Instance.lightTime = 0f;
        Instance.chopTime = -1f;
        Instance.throwTime = -1f;
    }

    /// <summary>
    /// Moves the right hand toward a point while building a campfire and returns where the hand actually
    /// reached.
    /// </summary>
    public Vector3 PlaceCampfireHand(Vector3 target, float weight)
    {
        if (rightHand == null) return target;
        CarcassBackCarry.SolveArm(rightArm, rightForeArm, rightHand, target, transform.right - transform.up, weight);
        return rightHand.position;
    }

    /// <summary>Stops the fire-lighting animation early.</summary>
    public static void EndLightFire()
    {
        if (Instance != null) Instance.lightTime = -1f;
    }

    /// <summary>True while an action (chop, throw or lighting a fire) owns the arms.</summary>
    public static bool IsActing()
    {
        return Instance != null && (Instance.chopTime >= 0f || Instance.throwTime >= 0f || Instance.lightTime >= 0f);
    }

    void LateUpdate()
    {
        UpdatePose(Time.deltaTime);
    }

    void UpdatePose(float dt)
    {
        if (!ready)
            return;

        if (animators != null)
        {
            for (int i = 0; i < animators.Length; i++)
            {
                if (animators[i] != null && animators[i].enabled)
                    if (!IsVisibleBodyAnimator(animators[i])) animators[i].enabled = false;
            }
        }

        float planar = 0f;
        bool grounded = true;
        Vector3 localVelocity = Vector3.zero;
        if (controller != null)
        {
            // Move is skipped during menus and interactions, so its last velocity can be stale.
            bool blocked = (Inventory.IsOpen && !CastleMarket.BeingEscorted) || PlayerMove.Frozen || CarcassBackCarry.IsHandling ||
                (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead);
            Vector3 velocity = controller.enabled && !blocked ? controller.velocity : Vector3.zero;
            planar = new Vector3(velocity.x, 0f, velocity.z).magnitude;
            localVelocity = transform.InverseTransformDirection(new Vector3(velocity.x, 0f, velocity.z));
            grounded = controller.isGrounded;
        }
        RideableHorse horse = RideableHorse.Mounted;
        bool riding = horse != null;
        if (riding)
        {
            planar = horse.ApproachSpeed;
            localVelocity = Vector3.forward * planar;
            grounded = true;
        }
        bool swimming = PlayerMove.Swimming && !riding;
        swimBlend = Mathf.MoveTowards(swimBlend, swimming ? 1f : 0f, dt * 2.5f);
        if (swimming)
        {
            float climb = controller != null && controller.enabled ? controller.velocity.y : 0f;
            swimMove = Mathf.Lerp(swimMove, Mathf.Clamp01((planar - 0.15f) / 2.2f), 1f - Mathf.Exp(-3f * dt));
            swimRise = Mathf.Lerp(swimRise, Mathf.Clamp(climb / 1.6f, -1f, 1f), 1f - Mathf.Exp(-4f * dt));
            // No walking stride and no jump tuck in the water.
            planar = 0f;
            localVelocity = Vector3.zero;
            grounded = true;
        }
        else
        {
            swimMove = Mathf.MoveTowards(swimMove, 0f, dt * 2f);
            swimRise = 0f;
        }
        if (planar > 0.12f)
            moveDirection = Vector3.Lerp(moveDirection, localVelocity / planar, 1f - Mathf.Exp(-12f * dt));

        bool crouch = PlayerMove.IsCrouching;
        crouchBlend = Mathf.MoveTowards(crouchBlend, crouch ? 1f : 0f, dt * 6f);
        float walkSpeed = movement != null ? Mathf.Max(0.2f, movement.speed) : PlayerMove.WalkSpeed;
        float runSpeed = movement != null ? Mathf.Max(walkSpeed + 0.1f, movement.runSpeed) : PlayerMove.RunSpeed;
        float speedParam = 0f;
        if (grounded && planar > 0.12f)
        {
            if (planar <= walkSpeed)
                speedParam = Mathf.InverseLerp(0.12f, walkSpeed, planar);
            else
                speedParam = 1f + Mathf.InverseLerp(walkSpeed, runSpeed, planar);
        }

        speedBlend = Mathf.MoveTowards(speedBlend, speedParam, dt * 5f);
        airBlend = Mathf.MoveTowards(airBlend, grounded ? 0f : 1f, dt * 6f);

        float idleW;
        float walkW;
        float runW;
        if (speedBlend <= 1f)
        {
            idleW = 1f - speedBlend;
            walkW = speedBlend;
            runW = 0f;
        }
        else
        {
            idleW = 0f;
            walkW = 2f - speedBlend;
            runW = speedBlend - 1f;
        }

        var survival = HuntingGame.Survival.SurvivalStats.Current;
        float poseTarget = grounded && !PlayerMove.IsMoving && !riding && !IsActing() ? 1f : 0f;
        fatiguePoseWeight = Mathf.MoveTowards(fatiguePoseWeight, poseTarget, dt * 6f);
        float fatiguePose = survival != null ? survival.Fatigue01 * fatiguePoseWeight : 0f;
        float shiverPose = survival != null ? survival.Shiver01 * fatiguePoseWeight : 0f;
        // Velocity already controls cadence. Shorten the step and compensate its frequency
        // together so fatigue does not simply slow the feet while the body slides forward.
        float stepScale = Mathf.Lerp(1f, 0.86f, fatiguePose);
        carryBlend = Mathf.MoveTowards(carryBlend, CarcassBackCarry.IsCarrying && !riding ? 1f : 0f, dt * 4f);
        stepScale *= Mathf.Lerp(1f, 0.82f, carryBlend);
        float stride = (walkW * 8.4f + runW * 12.6f) / stepScale;
        stride *= Mathf.Lerp(1f, 0.78f, crouchBlend);
        if (walkW + runW > 0.01f)
            cycle += dt * stride;

        float l = Mathf.Sin(cycle);
        float r = Mathf.Sin(cycle + Mathf.PI);
        float passL = Mathf.Max(0f, l);
        float passR = Mathf.Max(0f, r);
        float shift = Mathf.Sin(Time.time * 1.15f);
        float breathe = Mathf.Sin(Time.time * 1.7f);
        float tiredBreath = Mathf.Sin(Time.time * 2.5f) * fatiguePose;

        float leftThigh = (10f + shift * 4f) * idleW + l * 30f * walkW + l * 48f * runW;
        float rightThigh = (8f - shift * 4f) * idleW + r * 30f * walkW + r * 48f * runW;
        // Project the stride into movement direction while the torso continues facing the aim.
        // Backpedalling reverses the fore/aft swing; strafing steps across instead of moonwalking.
        float swing = 30f * walkW + 48f * runW;
        leftThigh += l * swing * (moveDirection.z - 1f);
        rightThigh += r * swing * (moveDirection.z - 1f);
        float leftThighRoll = l * swing * moveDirection.x * 0.65f;
        float rightThighRoll = r * swing * moveDirection.x * 0.65f;
        float leftKnee = -18f * idleW - passL * 48f * walkW - passL * 78f * runW;
        float rightKnee = -14f * idleW - passR * 48f * walkW - passR * 78f * runW;

        float hangL = 70f * idleW + 66f * walkW + 56f * runW;
        float hangR = -(70f * idleW + 66f * walkW + 56f * runW);
        float leftArmPitch = 16f * idleW - l * 28f * walkW - l * 48f * runW;
        float rightArmPitch = 16f * idleW - r * 28f * walkW - r * 48f * runW;
        float leftElbow = 34f * idleW + (30f + Mathf.Max(0f, -l) * 16f) * walkW + (24f + Mathf.Max(0f, -l) * 22f) * runW;
        float rightElbow = 34f * idleW + (30f + Mathf.Max(0f, -r) * 16f) * walkW + (24f + Mathf.Max(0f, -r) * 22f) * runW;
        float hipYaw = shift * 3f * idleW + l * 8f * walkW + l * 12f * runW;
        float hipRoll = shift * 4f * idleW;
        float spineTwist = -shift * 2f * idleW - l * 7f * walkW - l * 11f * runW;
        float spinePitch = breathe * 2.2f * idleW + 6f * walkW + 15f * runW;
        float hipBob = breathe * 0.012f * idleW + Mathf.Abs(l) * 0.035f * walkW + Mathf.Abs(l) * 0.07f * runW;

        leftThigh *= stepScale;
        rightThigh *= stepScale;
        leftThighRoll *= stepScale;
        rightThighRoll *= stepScale;
        leftKnee *= stepScale;
        rightKnee *= stepScale;
        leftArmPitch *= Mathf.Lerp(1f, 0.8f, fatiguePose);
        rightArmPitch *= Mathf.Lerp(1f, 0.8f, fatiguePose);
        spinePitch += fatiguePose * (crouch ? 3f : 7f) + tiredBreath * 1.5f;
        hipBob += tiredBreath * 0.005f * idleW;
        // Small torso tremor, never camera shake. Weapon and action poses remain authoritative.
        spineTwist += Mathf.Sin(Time.time * 24f) * shiverPose * (PlayerShotgun.IsAiming ? 0.08f : 0.45f);

        if (crouchBlend > 0f)
        {
            leftThigh += 18f * crouchBlend;
            rightThigh += 18f * crouchBlend;
            leftKnee -= 38f * crouchBlend;
            rightKnee -= 38f * crouchBlend;
            spinePitch += 12f * crouchBlend;
            hipBob -= 0.16f * crouchBlend;
            hangL -= 6f * crouchBlend;
            hangR += 6f * crouchBlend;
        }

        if (riding && horse.MountProgress > 0f)
        {
            float p = horse.MountProgress;
            float gather = Ease(p / 0.28f);
            float step = Ease(Mathf.InverseLerp(0.04f, 0.30f, p));
            float swingOver = Ease(Mathf.InverseLerp(0.30f, 0.74f, p));
            float arc = Mathf.Sin(swingOver * Mathf.PI);
            float brace = gather * (1f - Ease(Mathf.InverseLerp(0.62f, 1f, p)));
            float gallop = horse.GallopBlend;
            float sway = horse.WalkBlend * Mathf.Sin(horse.StrideAngle);
            float reach = gallop * Mathf.Sin(horse.StrideAngle);
            float compress = gallop * -Mathf.Cos(2f * horse.StrideAngle);
            bool fromLeft = horse.MountSide < 0f;
            float leftWeight = fromLeft ? step : swingOver;
            float rightWeight = fromLeft ? swingOver : step;
            float thigh = 56f + 9f * gallop + 4f * compress;
            float knee = -72f - 11f * gallop - 8f * compress;
            leftThigh = Mathf.Lerp(leftThigh, thigh + 2f * sway, leftWeight) - (fromLeft ? 0f : 34f * arc);
            rightThigh = Mathf.Lerp(rightThigh, thigh - 2f * sway, rightWeight) - (fromLeft ? 34f * arc : 0f);
            leftThighRoll = Mathf.Lerp(leftThighRoll, -28f, leftWeight) - (fromLeft ? 0f : 42f * arc);
            rightThighRoll = Mathf.Lerp(rightThighRoll, 28f, rightWeight) + (fromLeft ? 42f * arc : 0f);
            leftKnee = Mathf.Lerp(leftKnee, knee - 2f * sway, leftWeight) - (fromLeft ? 0f : 40f * arc);
            rightKnee = Mathf.Lerp(rightKnee, knee + 2f * sway, rightWeight) - (fromLeft ? 40f * arc : 0f);
            leftArmPitch = Mathf.Lerp(leftArmPitch, -22f - 9f * gallop - 4f * reach - 18f * brace, gather);
            rightArmPitch = Mathf.Lerp(rightArmPitch, -22f - 9f * gallop - 4f * reach - 18f * brace, gather);
            leftElbow = Mathf.Lerp(leftElbow, 60f - 5f * gallop - 6f * reach, gather);
            rightElbow = Mathf.Lerp(rightElbow, 60f - 5f * gallop - 6f * reach, gather);
            hangL = Mathf.Lerp(hangL, 84f, gather);
            hangR = Mathf.Lerp(hangR, -84f, gather);
            spinePitch = Mathf.Lerp(spinePitch, 5f + 12f * gallop + 4f * reach + 16f * brace, gather);
            spineTwist = Mathf.Lerp(spineTwist, -2f * sway + horse.MountSide * 13f * brace, gather);
            hipYaw = Mathf.Lerp(hipYaw, 3f * sway, gather);
            hipRoll = Mathf.Lerp(hipRoll, 2.5f * sway - 8f * horse.TurnLean + horse.MountSide * 11f * brace, gather);
            hipBob *= 1f - gather;
            idleW *= 1f - gather;
        }

        if (airBlend > 0.01f && !riding)
        {
            leftThigh = Mathf.Lerp(leftThigh, 22f, airBlend);
            rightThigh = Mathf.Lerp(rightThigh, 22f, airBlend);
            leftThighRoll *= 1f - airBlend;
            rightThighRoll *= 1f - airBlend;
            leftKnee = Mathf.Lerp(leftKnee, -58f, airBlend);
            rightKnee = Mathf.Lerp(rightKnee, -58f, airBlend);
            leftArmPitch = Mathf.Lerp(leftArmPitch, -18f, airBlend);
            rightArmPitch = Mathf.Lerp(rightArmPitch, -18f, airBlend);
            hangL = Mathf.Lerp(hangL, 55f, airBlend);
            hangR = Mathf.Lerp(hangR, -55f, airBlend);
            spinePitch = Mathf.Lerp(spinePitch, -8f, airBlend);
        }

        swimBodyPitch = 0f;
        if (swimBlend > 0.001f)
        {
            SwimPose(dt, out float sLThigh, out float sRThigh, out float sLRoll, out float sRRoll,
                out float sLKnee, out float sRKnee, out float sSpine, out float sBob, out swimBodyPitch);
            float w = swimBlend;
            leftThigh = Mathf.Lerp(leftThigh, sLThigh, w);
            rightThigh = Mathf.Lerp(rightThigh, sRThigh, w);
            leftThighRoll = Mathf.Lerp(leftThighRoll, sLRoll, w);
            rightThighRoll = Mathf.Lerp(rightThighRoll, sRRoll, w);
            leftKnee = Mathf.Lerp(leftKnee, sLKnee, w);
            rightKnee = Mathf.Lerp(rightKnee, sRKnee, w);
            spinePitch = Mathf.Lerp(spinePitch, sSpine, w);
            spineTwist *= 1f - w;
            hipYaw *= 1f - w;
            hipRoll *= 1f - w;
            hipBob = Mathf.Lerp(hipBob, sBob, w);
            idleW *= 1f - w;
        }

        bool holdingShotgun = !riding && PlayerShotgun.IsEquipped;
        bool holdingAxe = !riding && AxeSwing.HasAxe && !holdingShotgun && Inventory.AxeInHand;
        bool holdingRod = !riding && Inventory.RodInHand;
        rodArmYaw = 0f;
        if (holdingRod)
        {
            // Rest: rod hand at the belt in front, elbow bent. Once a line is out the hand
            // comes up a little so the rod tip stands at about 35 degrees.
            float back = RodFishing.CastBack, drive = RodFishing.CastDrive, follow = RodFishing.CastFollow;
            float fight = RodFishing.FightPose, kick = RodFishing.StrikeKick, strain = RodFishing.Tension01;
            float restPitch = RodFishing.LineOut ? -30f : -12f - r * (3f * walkW + 5f * runW);
            float restElbow = RodFishing.LineOut ? 80f : 70f;
            hangR = -64f + 24f * back + 16f * drive + 8f * follow;
            // Back cast: upper arm raised forward, forearm upright, hand beside the ear.
            // Forward cast: the arm drives out and extends. Follow-through: it lowers toward the float.
            rightArmPitch = restPitch + back * (-118f - restPitch) + drive * (-96f - restPitch) + follow * (-50f - restPitch);
            rightElbow = restElbow + back * (60f - restElbow) + drive * (14f - restElbow) + follow * (24f - restElbow);
            // Playing a fish: the rod is pumped high to gain line, then lowered while reeling in.
            float fightPitch = RodFishing.Reeling ? -50f - 10f * strain : -74f - 22f * strain;
            rightArmPitch = Mathf.Lerp(rightArmPitch, fightPitch, fight);
            rightElbow = Mathf.Lerp(rightElbow, 86f, fight);
            // The strike: a short, sharp upward sweep of the forearm.
            rightArmPitch -= 30f * kick;
            rightElbow += 18f * kick;
            rodArmYaw = RodFishing.RodYaw * 0.6f;

            // The body powers the cast: coil back with the shoulders, then rotate and lean into it.
            spineTwist += 13f * back - 9f * drive - 4f * follow;
            hipYaw += 5f * back - 4f * drive;
            spinePitch += -6f * back + 9f * drive + 5f * follow;
            // Weight rocks onto the back foot, then the front foot.
            leftThigh += 6f * drive - 4f * back;
            rightThigh += 5f * back - 4f * drive;
            // Leaning back against the fish, more as the line tightens.
            spinePitch -= (5f + 11f * strain) * fight + 6f * kick;
            // The free hand balances the cast.
            float balance = Mathf.Max(back, drive) * 0.8f;
            leftArmPitch = Mathf.Lerp(leftArmPitch, -30f, balance);
            leftElbow = Mathf.Lerp(leftElbow, 42f, balance);
            hangL = Mathf.Lerp(hangL, 60f, balance);
        }
        float shotgunMount = holdingShotgun ? PlayerShotgun.Mount : 0f;
        float shotgunRecoil = holdingShotgun ? PlayerShotgun.RecoilKick : 0f;
        float shotgunPump = holdingShotgun ? PlayerShotgun.PumpPull : 0f;
        if (holdingShotgun)
        {
            float carryLean = Mathf.Lerp(10f, 3f, Mathf.Clamp01(GroundGait));
            spinePitch += carryLean * (1f - shotgunMount) - 22f * shotgunRecoil;
            spineTwist += 7f * (1f - shotgunMount);
            hipRoll += shotgunRecoil * 5f;
            rightArmPitch -= 18f * shotgunRecoil;
            leftArmPitch -= 8f * shotgunRecoil;
            float low = 1f - PlayerShotgun.GunPresent;
            float caught = Mathf.SmoothStep(0.38f, 0.92f, PlayerShotgun.GunPresent);
            rightArmPitch = Mathf.Lerp(rightArmPitch, 46f, low);
            hangR = Mathf.Lerp(hangR, -4f, low);
            leftArmPitch = Mathf.Lerp(34f, leftArmPitch, caught);
            leftElbow = Mathf.Lerp(16f, leftElbow, caught);
        }
        if (holdingAxe)
        {
            hangR = -48f;
            rightArmPitch = -18f - r * 3f * walkW;
            rightElbow = 78f;
            if (crouch)
            {
                hangR = -40f;
                rightArmPitch = -12f;
                rightElbow = 70f;
            }

            float drawn = PlayerShotgun.AxePresent;
            hangR = Mathf.Lerp(6f, hangR, drawn);
            rightArmPitch = Mathf.Lerp(32f, rightArmPitch, drawn);
            rightElbow = Mathf.Lerp(14f, rightElbow, drawn);
        }

        float actionPitch = 0f;
        float actionElbow = 0f;
        float actionLean = 0f;
        float actionYaw = 0f;
        float actionHang = hangR;
        float actionHangL = hangL;
        float actionPitchL = leftArmPitch;
        float actionElbowL = leftElbow;
        float actionHipYaw = 0f;
        float actionSpineYaw = 0f;
        float actionLeftThigh = 0f;
        float actionRightThigh = 0f;
        bool acting = false;

        if (chopTime >= 0f)
        {
            acting = true;
            float lift, drive, release;
            ChopWeights(out lift, out drive, out release);
            actionHang = Mathf.Lerp(Mathf.Lerp(hangR, -18f, lift), -70f, drive);
            actionPitch = Mathf.Lerp(-40f * lift, 38f, drive);
            actionElbow = Mathf.Lerp(Mathf.Lerp(12f, 22f, lift), 8f, drive);
            // Small weight transfer and torso rotation power the axe; avoid a deep
            // backwards bend, especially on the visible retargeted character.
            actionLean = Mathf.Lerp(-3f * lift, 5f, drive);
            actionYaw = Mathf.Lerp(8f * lift, -6f, drive);
            actionHipYaw = Mathf.Lerp(4f * lift, -3f, drive) * (1f - release);
            actionSpineYaw = Mathf.Lerp(12f * lift, -9f, drive) * (1f - release);
            actionHang = Mathf.Lerp(actionHang, hangR, release);
            actionPitch = Mathf.Lerp(actionPitch, 0f, release);
            actionElbow = Mathf.Lerp(actionElbow, holdingAxe ? 12f : 0f, release);
            actionLean *= 1f - release;
            actionYaw *= 1f - release;
        }
        else if (throwTime >= 0f)
        {
            acting = true;
            float holdStart = ThrowCock;
            float snapStart = ThrowCock + ThrowHold;
            float recoverStart = snapStart + ThrowSnap;
            float total = recoverStart + ThrowRecover;
            if (throwTime < holdStart)
            {
                float k = Ease(throwTime / holdStart);
                actionHang = Mathf.Lerp(hangR, -22f, k);
                actionPitch = Mathf.Lerp(0f, -88f, k);
                actionElbow = Mathf.Lerp(holdingAxe ? 38f : 20f, 58f, k);
                actionYaw = Mathf.Lerp(0f, 16f, k);
                actionLean = Mathf.Lerp(0f, -20f, k);
                actionHangL = Mathf.Lerp(hangL, 48f, k);
                actionPitchL = Mathf.Lerp(leftArmPitch, 32f, k);
                actionElbowL = Mathf.Lerp(leftElbow, 18f, k);
                actionHipYaw = Mathf.Lerp(0f, 14f, k);
                actionSpineYaw = Mathf.Lerp(0f, 20f, k);
                actionRightThigh = Mathf.Lerp(0f, -10f, k);
                actionLeftThigh = Mathf.Lerp(0f, 12f, k);
            }
            else if (throwTime < snapStart)
            {
                actionHang = -22f;
                actionPitch = -88f;
                actionElbow = 58f;
                actionYaw = 16f;
                actionLean = -20f;
                actionHangL = 48f;
                actionPitchL = 32f;
                actionElbowL = 18f;
                actionHipYaw = 14f;
                actionSpineYaw = 20f;
                actionRightThigh = -10f;
                actionLeftThigh = 12f;
            }
            else if (throwTime < recoverStart)
            {
                float k = Ease((throwTime - snapStart) / ThrowSnap);
                actionHang = Mathf.Lerp(-22f, -32f, k);
                actionPitch = Mathf.Lerp(-88f, 58f, k);
                actionElbow = Mathf.Lerp(58f, 10f, k);
                actionYaw = Mathf.Lerp(16f, -10f, k);
                actionLean = Mathf.Lerp(-20f, 16f, k);
                actionHangL = Mathf.Lerp(48f, 62f, k);
                actionPitchL = Mathf.Lerp(32f, -14f, k);
                actionElbowL = Mathf.Lerp(18f, 28f, k);
                actionHipYaw = Mathf.Lerp(14f, -12f, k);
                actionSpineYaw = Mathf.Lerp(20f, -18f, k);
                actionRightThigh = Mathf.Lerp(-10f, 8f, k);
                actionLeftThigh = Mathf.Lerp(12f, -6f, k);
            }
            else if (throwTime < total)
            {
                float k = Ease((throwTime - recoverStart) / ThrowRecover);
                actionHang = Mathf.Lerp(-32f, hangR, k);
                actionPitch = Mathf.Lerp(58f, 0f, k);
                actionElbow = Mathf.Lerp(10f, holdingAxe ? 38f : 0f, k);
                actionYaw = Mathf.Lerp(-10f, 0f, k);
                actionLean = Mathf.Lerp(16f, 0f, k);
                actionHangL = Mathf.Lerp(62f, hangL, k);
                actionPitchL = Mathf.Lerp(-14f, leftArmPitch, k);
                actionElbowL = Mathf.Lerp(28f, leftElbow, k);
                actionHipYaw = Mathf.Lerp(-12f, 0f, k);
                actionSpineYaw = Mathf.Lerp(-18f, 0f, k);
                actionRightThigh = Mathf.Lerp(8f, 0f, k);
                actionLeftThigh = Mathf.Lerp(-6f, 0f, k);
            }
            else
            {
                acting = false;
            }
            // Each spine joint contributes to the turn. Keep the chest balanced over the feet.
            actionLean *= 0.45f;
            actionSpineYaw *= 0.65f;
        }
        else if (CampfireBuild.Active != null)
        {
            acting = true;
            float kneel = CampfireBuild.Active.Kneel;
            // Tuck the working knee low; keep the other knee forward to brace the free hand.
            actionLeftThigh = 83f * kneel;
            actionRightThigh = 35f * kneel;
            leftKnee = Mathf.Lerp(leftKnee, -109f, kneel);
            rightKnee = Mathf.Lerp(rightKnee, -132f, kneel);
            actionLean = 35f * kneel;
            actionSpineYaw = -5f * kneel;
            actionHangL = Mathf.Lerp(hangL, 9f, kneel);
            actionPitchL = Mathf.Lerp(leftArmPitch, 32f, kneel);
            actionElbowL = Mathf.Lerp(leftElbow, 24f, kneel);
            actionHang = Mathf.Lerp(hangR, -14f, kneel);
            actionPitch = Mathf.Lerp(rightArmPitch, 43f, kneel);
            actionElbow = Mathf.Lerp(rightElbow, 48f, kneel);
        }
        else if (lightTime >= 0f)
        {
            acting = true;
            lightTime += dt;
            const float place = 2.08f;
            const float flick = 0.75f;
            const float recover = 0.4f;
            float total = place + flick + recover;
            float crouchIn = Mathf.Clamp01(lightTime / 0.28f);
            float crouchOut = lightTime < place + flick ? 1f : 1f - Mathf.Clamp01((lightTime - place - flick) / recover);
            float kneel = Mathf.Min(crouchIn, crouchOut);
            actionLeftThigh = 36f * kneel;
            actionRightThigh = 36f * kneel;
            leftKnee = Mathf.Lerp(leftKnee, -72f, kneel);
            rightKnee = Mathf.Lerp(rightKnee, -72f, kneel);
            actionLean = 20f * kneel;

            if (lightTime < place)
            {
                float bob = Mathf.Sin(lightTime / 0.45f * Mathf.PI);
                actionHangL = Mathf.Lerp(hangL, 18f, kneel);
                actionPitchL = Mathf.Lerp(leftArmPitch, 58f, kneel) + bob * 10f;
                actionElbowL = Mathf.Lerp(leftElbow, 24f, kneel);
                actionHang = Mathf.Lerp(hangR, -20f, kneel);
                actionPitch = Mathf.Lerp(0f, 12f, kneel);
                actionElbow = Mathf.Lerp(rightElbow, 40f, kneel);
            }
            else if (lightTime < place + flick)
            {
                float k = Mathf.Clamp01((lightTime - place) / flick);
                float strike = k < 0.72f ? k / 0.72f : 1f - (k - 0.72f) / 0.28f;
                actionHang = -16f;
                actionPitch = Mathf.Lerp(18f, 64f, k);
                actionElbow = Mathf.Lerp(48f, 18f, strike);
                actionYaw = -8f * strike;
                actionHangL = 24f;
                actionPitchL = 40f;
                actionElbowL = 30f;
            }
            else if (lightTime < total)
            {
                float k = (lightTime - place - flick) / recover;
                actionHang = Mathf.Lerp(-16f, hangR, k);
                actionPitch = Mathf.Lerp(64f, 0f, k);
                actionElbow = Mathf.Lerp(18f, rightElbow, k);
                actionHangL = Mathf.Lerp(24f, hangL, k);
                actionPitchL = Mathf.Lerp(40f, leftArmPitch, k);
                actionElbowL = Mathf.Lerp(30f, leftElbow, k);
            }
            else
            {
                lightTime = -1f;
                acting = false;
            }
        }

        if (acting)
        {
            hangR = actionHang;
            hangL = actionHangL;
            rightArmPitch = actionPitch;
            leftArmPitch = actionPitchL;
            rightElbow = actionElbow;
            leftElbow = actionElbowL;
            spinePitch += actionLean;
            hipYaw += actionHipYaw;
            spineTwist += actionSpineYaw;
            leftThigh += actionLeftThigh;
            rightThigh += actionRightThigh;
        }

        pickupBlend = Mathf.MoveTowards(pickupBlend, !acting && InventoryWorldDrop.CollectingWood ? 1f : 0f, dt * 6f);
        spinePitch += 18f * pickupBlend;
        spinePitch += (CarcassBackCarry.IsHandling ? 24f : 11f) * carryBlend;
        hipBob -= 0.025f * carryBlend;
        // In the water the whole body tilts forward from the hips: nearly flat in the stroke,
        // almost upright while treading.
        Pose(hips, hipsRot, breathe * 1.2f * idleW + swimBodyPitch * swimBlend, hipYaw, hipRoll);
        if (hips != null)
            hips.localPosition = hipsPos + Vector3.up * hipBob;

        // actionLean was already added to spinePitch above. Applying it a second
        // time made chops jerk the torso twice as far as the authored pose.
        Pose(spine, spineRot, spinePitch, spineTwist + (acting ? actionYaw * 0.4f : 0f), 0f);
        Pose(spine1, spine1Rot, spinePitch * 0.45f, spineTwist * 0.5f, 0f);
        Pose(spine2, spine2Rot, 6f + spinePitch * 0.2f, spineTwist * 0.25f, 0f);
        float ridingWeight = riding ? Ease(horse.MountProgress / 0.35f) : 0f;
        float neckPitch = Mathf.Lerp(8f, -spinePitch, ridingWeight);
        // A swimmer keeps the face forward, above the water, however far the body tilts.
        float swimNeck = Mathf.Max(-58f, 8f - 0.85f * (swimBodyPitch + spinePitch * 1.65f));
        Pose(neck, neckRot, Mathf.Lerp(neckPitch, swimNeck, swimBlend), 0f, 0f);
        // Legs point down in the bind pose, opposite the torso. Their pitch must be
        // reversed so crouching brings knees forward and heels back rather than bending backwards.
        Pose(leftUpLeg, leftUpLegRot, -leftThigh, 0f, leftThighRoll);
        Pose(rightUpLeg, rightUpLegRot, -rightThigh, 0f, rightThighRoll);
        Pose(leftLeg, leftLegRot, -leftKnee, 0f, 0f);
        Pose(rightLeg, rightLegRot, -rightKnee, 0f, 0f);
        // A rider keeps the heel low as the knee absorbs the stride.
        float leftAnkle = Mathf.Lerp(leftThigh * 0.35f + leftKnee * 0.15f, leftThigh + leftKnee - 5f, ridingWeight);
        float rightAnkle = Mathf.Lerp(rightThigh * 0.35f + rightKnee * 0.15f, rightThigh + rightKnee - 5f, ridingWeight);
        Pose(leftFoot, leftFootRot, leftAnkle, 0f, -leftThighRoll * 0.7f);
        Pose(rightFoot, rightFootRot, rightAnkle, 0f, -rightThighRoll * 0.7f);
        PoseArmsAndHands(hangL, hangR, leftArmPitch, rightArmPitch, leftElbow, rightElbow,
            acting ? actionYaw : rodArmYaw, holdingAxe || holdingShotgun || holdingRod || CampfireBuild.Busy,
            holdingAxe && (!acting || throwTime >= 0f), holdingShotgun && !acting,
            shotgunMount, shotgunRecoil, shotgunPump);
    }

    void PoseArmsAndHands(
        float hangLDeg, float hangRDeg,
        float pitchL, float pitchR,
        float elbowL, float elbowR,
        float yawR, bool gripRight, bool holdAxeHigh, bool holdShotgun,
        float shotgunMount, float shotgunRecoil, float shotgunPump)
    {
        Vector3 down = -transform.up;
        Vector3 fwd = transform.forward;
        Vector3 right = transform.right;
        Vector3 up = transform.up;

        PointAlong(leftShoulder, leftShoulderRot, holdShotgun
            ? Vector3.Slerp(-right, fwd, 0.42f + 0.18f * shotgunMount)
            : Vector3.Slerp(-right, down, 0.32f));
        PointAlong(rightShoulder, rightShoulderRot, holdAxeHigh
            ? (right * 0.55f + down * 0.7f + fwd * 0.25f).normalized
            : holdShotgun
                ? Vector3.Slerp(right, fwd, 0.38f + 0.22f * shotgunMount)
                : Vector3.Slerp(right, down, 0.32f));

        Vector3 leftArmDir;
        Vector3 leftForeDir;
        Vector3 rightArmDir;
        Vector3 rightForeDir;
        if (holdShotgun)
        {
            Vector3 readyRightArm = (down * 0.2f + right * 0.48f + fwd * 0.62f).normalized;
            Vector3 readyRightFore = (fwd * 0.48f + right * 0.12f - up * 0.62f).normalized;
            Vector3 readyLeftArm = (fwd * 0.72f - up * 0.38f - right * 0.08f).normalized;
            Vector3 readyLeftFore = (fwd * 0.84f - up * 0.32f).normalized;

            Vector3 aimRightArm = (right * 0.58f + fwd * 0.62f + up * 0.08f).normalized;
            Vector3 aimRightFore = (fwd * 0.9f + up * 0.12f).normalized;
            Vector3 aimLeftArm = (fwd * 0.82f - right * 0.08f + up * 0.04f).normalized;
            Vector3 aimLeftFore = (fwd * 0.94f + up * 0.1f).normalized;

            rightArmDir = Vector3.Slerp(readyRightArm, aimRightArm, shotgunMount);
            rightForeDir = Vector3.Slerp(readyRightFore, aimRightFore, shotgunMount);
            leftArmDir = Vector3.Slerp(readyLeftArm, aimLeftArm, shotgunMount);
            leftForeDir = Vector3.Slerp(readyLeftFore, aimLeftFore, shotgunMount);

            rightForeDir = (rightForeDir + up * 0.28f * shotgunRecoil - fwd * 0.12f * shotgunRecoil).normalized;
            leftForeDir = (leftForeDir + up * 0.16f * shotgunRecoil + (down * 0.55f + fwd * 0.10f) * shotgunPump).normalized;
        }
        else if (holdAxeHigh)
        {
            leftArmDir = Vector3.Slerp(-right, down, Mathf.Clamp01(Mathf.Abs(hangLDeg) / 88f));
            leftArmDir = Quaternion.AngleAxis(pitchL, right) * leftArmDir;
            leftForeDir = Quaternion.AngleAxis(-elbowL, right) * leftArmDir;
            rightArmDir = (down + right * 0.28f + fwd * 0.18f).normalized;
            rightForeDir = (fwd + up * 0.16f + right * 0.12f).normalized;
        }
        else
        {
            leftArmDir = Vector3.Slerp(-right, down, Mathf.Clamp01(Mathf.Abs(hangLDeg) / 88f));
            leftArmDir = Quaternion.AngleAxis(pitchL, right) * leftArmDir;
            leftForeDir = Quaternion.AngleAxis(-elbowL, right) * leftArmDir;
            rightArmDir = Vector3.Slerp(right, down, Mathf.Clamp01(Mathf.Abs(hangRDeg) / 88f));
            rightArmDir = Quaternion.AngleAxis(pitchR, right) * rightArmDir;
            if (Mathf.Abs(yawR) > 0.01f)
                rightArmDir = Quaternion.AngleAxis(yawR, up) * rightArmDir;
            rightForeDir = Quaternion.AngleAxis(-elbowR, right) * rightArmDir;
        }

        if (chopTime >= 0f)
        {
            float lift, drive, release;
            ChopWeights(out lift, out drive, out release);
            Vector3 readyShoulder = (right * 0.55f + down * 0.7f + fwd * 0.25f).normalized;
            Vector3 raisedShoulder = (right * 0.7f + down * 0.25f - fwd * 0.12f).normalized;
            Vector3 strikingShoulder = (right * 0.48f + down * 0.52f + fwd * 0.45f).normalized;
            Vector3 shoulder = Vector3.Slerp(Vector3.Slerp(readyShoulder, raisedShoulder, lift), strikingShoulder, drive);
            PointAlong(rightShoulder, rightShoulderRot, Vector3.Slerp(shoulder, readyShoulder, release));
            Vector3 readyArm = (down + right * 0.28f + fwd * 0.18f).normalized;
            Vector3 readyFore = (fwd + up * 0.16f + right * 0.12f).normalized;
            // Fold the elbow during preparation and keep some flex at contact.
            // The old upper/forearm vectors nearly aligned into a rigid pole.
            Vector3 cockArm = (right * 0.52f + up * 0.25f - fwd * 0.55f).normalized;
            Vector3 cockFore = (up * 0.82f + fwd * 0.18f - right * 0.25f).normalized;
            Vector3 hitArm = (fwd * 0.80f + down * 0.52f + right * 0.20f).normalized;
            Vector3 hitFore = (fwd * 0.96f + up * 0.04f - right * 0.12f).normalized;
            rightArmDir = Vector3.Slerp(Vector3.Slerp(readyArm, cockArm, lift), hitArm, drive);
            rightForeDir = Vector3.Slerp(Vector3.Slerp(readyFore, cockFore, lift), hitFore, drive);
            // Pull the embedded blade back with a bent elbow, then lower it to
            // ready. This follows the driver's existing extraction/recovery phases.
            float pull = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(release / 0.35f));
            float relax = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((release - 0.35f) / 0.65f));
            Vector3 pulledArm = (down * 0.5f + fwd * 0.7f + right * 0.3f).normalized;
            Vector3 pulledFore = (up * 0.45f + fwd * 0.75f + right * 0.15f).normalized;
            if (drive <= 0.0001f)
            {
                // A cancelled windup has no embedded blade to extract.
                rightArmDir = Vector3.Slerp(rightArmDir, readyArm, release);
                rightForeDir = Vector3.Slerp(rightForeDir, readyFore, release);
            }
            else
            {
                rightArmDir = Vector3.Slerp(Vector3.Slerp(rightArmDir, pulledArm, pull), readyArm, relax);
                rightForeDir = Vector3.Slerp(Vector3.Slerp(rightForeDir, pulledFore, pull), readyFore, relax);
            }
            // The free hand stays clear of the blade and balances the torso.
            float balance = lift * (1f - release);
            leftArmDir = Vector3.Slerp(leftArmDir, (down - right * 0.3f - fwd * 0.12f).normalized, balance);
            leftForeDir = Vector3.Slerp(leftForeDir, (down * 0.6f + fwd * 0.35f - right * 0.2f).normalized, balance);
        }

        if (throwTime >= 0f)
        {
            float windup = Ease(throwTime / ThrowCock);
            float swing = Ease((throwTime - ThrowCock - ThrowHold) / ThrowSnap);
            float recovery = Ease((throwTime - ThrowCock - ThrowHold - ThrowSnap) / ThrowRecover);
            float weight = windup * (1f - recovery);
            Vector3 aim = CameraViewSwitcher.Instance != null && CameraViewSwitcher.Instance.PlayerCamera != null
                ? CameraViewSwitcher.Instance.PlayerCamera.transform.forward : fwd;
            Vector3 upper = Vector3.Slerp((right * 0.7f + up * 0.4f - fwd * 0.3f).normalized,
                (aim + right * 0.18f).normalized, swing);
            Vector3 fore = Vector3.Slerp((up - fwd * 0.25f).normalized,
                (aim + down * 0.18f).normalized, swing);
            rightArmDir = Vector3.Slerp(rightArmDir, upper, weight);
            rightForeDir = Vector3.Slerp(rightForeDir, fore, weight);
        }

        if (pickupBlend > 0f)
        {
            Vector3 reach = (fwd * 0.6f + down * 0.8f - right * 0.15f).normalized;
            if (leftArm != null && InventoryWorldDrop.CollectingWood)
                reach = (InventoryWorldDrop.PickupPoint - leftArm.position).normalized;
            leftArmDir = Vector3.Slerp(leftArmDir, reach, pickupBlend);
            leftForeDir = Vector3.Slerp(leftForeDir, reach, pickupBlend);
        }
        if (swimBlend > 0.001f)
        {
            // Shoulders follow the reaching arms; the arm targets were built in the tilted body frame.
            Vector3 chestRight = swimChestRight, chestUp = swimChestUp;
            float reach = Mathf.Clamp01(Vector3.Dot(swimArmR, chestUp));
            PointAlong(rightShoulder, rightShoulderRot, Vector3.Slerp(Vector3.Slerp(right, down, 0.32f),
                Vector3.Slerp(chestRight, chestUp, 0.12f + 0.25f * reach).normalized, swimBlend));
            PointAlong(leftShoulder, leftShoulderRot, Vector3.Slerp(Vector3.Slerp(-right, down, 0.32f),
                Vector3.Slerp(-chestRight, chestUp, 0.12f + 0.25f * reach).normalized, swimBlend));
            rightArmDir = Vector3.Slerp(rightArmDir, swimArmR, swimBlend);
            rightForeDir = Vector3.Slerp(rightForeDir, swimForeR, swimBlend);
            leftArmDir = Vector3.Slerp(leftArmDir, swimArmL, swimBlend);
            leftForeDir = Vector3.Slerp(leftForeDir, swimForeL, swimBlend);
        }
        PointAlong(leftArm, leftArmRot, leftArmDir);
        PointAlong(rightArm, rightArmRot, rightArmDir);
        PointAlong(leftForeArm, leftForeArmRot, leftForeDir);
        PointAlong(rightForeArm, rightForeArmRot, rightForeDir);

        Vector3 leftPalm = -fwd * 0.8f + right * 0.35f;
        Vector3 rightPalm = holdAxeHigh
            ? (-right * 0.9f + up * 0.12f - fwd * 0.2f)
            : holdShotgun
                ? (up * 0.2f - right * 0.15f)
                : (-fwd * 0.8f - right * 0.35f);
        Vector3 leftFingerDir = holdShotgun
            ? Vector3.Slerp((fwd * 0.82f - up * 0.18f).normalized, fwd, shotgunMount)
            : (leftForeDir * 0.7f + down * 0.3f - fwd * 0.1f).normalized;
        Vector3 rightFingerDir = holdAxeHigh
            ? (up * 0.5f + fwd * 0.72f).normalized
            : holdShotgun
                ? Vector3.Slerp((fwd * 0.90f - up * 0.16f).normalized, fwd, shotgunMount)
                : (rightForeDir * 0.7f + down * 0.3f - fwd * 0.1f).normalized;
        if (chopTime >= 0f)
        {
            float lift, drive, release;
            ChopWeights(out lift, out drive, out release);
            Vector3 readyGrip = (up * 0.5f + fwd * 0.72f).normalized;
            rightFingerDir = Vector3.Slerp(Vector3.Slerp(readyGrip, (up - fwd * 0.4f).normalized, lift),
                (fwd * 0.9f - up * 0.35f).normalized, drive);
            rightFingerDir = Vector3.Slerp(rightFingerDir, readyGrip, release);
            rightPalm = -right + up * 0.12f - fwd * 0.2f;
        }
        if (swimBlend > 0.001f)
        {
            // Flat hands carry on the line of the forearm; palms turn with each phase of the stroke.
            leftFingerDir = Vector3.Slerp(leftFingerDir, leftForeDir, swimBlend);
            rightFingerDir = Vector3.Slerp(rightFingerDir, rightForeDir, swimBlend);
            leftPalm = Vector3.Slerp(leftPalm, swimPalmL, swimBlend);
            rightPalm = Vector3.Slerp(rightPalm, swimPalmR, swimBlend);
        }
        AimBone(leftHand, leftHandRot, leftFingerDir, leftPalm);
        AimBone(rightHand, rightHandRot, rightFingerDir, rightPalm);

        if (swimBlend > 0.001f)
        {
            // Fingers together and nearly straight, like paddles.
            CurlFingers(leftFingers, leftFingerBind, swimFingerEuler, restFingerEuler, swimBlend);
            CurlFingers(rightFingers, rightFingerBind, swimFingerEuler, restFingerEuler, swimBlend);
        }
        else
        {
            CurlFingers(leftFingers, leftFingerBind, restFingerEuler);
            if (CampfireBuild.Active != null)
                CurlFingers(rightFingers, rightFingerBind, gripFingerEuler, restFingerEuler, CampfireBuild.Active.Grip);
            else
                CurlFingers(rightFingers, rightFingerBind, gripRight ? gripFingerEuler : restFingerEuler);
        }
    }

    static float Segment(float u, float start, float end)
    {
        return Ease((u - start) / (end - start));
    }

    /// <summary>
    /// Breaststroke while moving, treading water while still, blended by speed.
    /// Breaststroke (about 1.2–1.8 s a stroke): arms sweep out, pull in under the chest while the
    /// head lifts to breathe, hands meet under the chin and shoot forward; the legs draw up and
    /// whip-kick together as the arms extend; then a glide. Treading: an upright body, hands
    /// sculling side to side at chest height and the legs circling (eggbeater).
    /// Leg angles use this script's convention: thigh + = forward, knee − = bent,
    /// roll − on the left / + on the right = knees apart.
    /// </summary>
    void SwimPose(float dt, out float lThigh, out float rThigh, out float lRoll, out float rRoll,
        out float lKnee, out float rKnee, out float spineOut, out float bob, out float bodyPitch)
    {
        float stroke = Mathf.SmoothStep(0f, 1f, swimMove);
        strokePhase = Mathf.Repeat(strokePhase + dt * Mathf.Lerp(0.55f, 0.85f, swimMove), 1f);
        treadAngle = Mathf.Repeat(treadAngle + dt * 2f * Mathf.PI * 0.75f, 2f * Mathf.PI);
        float u = strokePhase;

        // ---- breaststroke timing
        float outSweep = Segment(u, 0f, 0.18f);
        float inSweep = Segment(u, 0.18f, 0.38f);
        float tuck = Segment(u, 0.38f, 0.48f);
        float shoot = Segment(u, 0.48f, 0.62f);
        float recover = Segment(u, 0.40f, 0.58f);
        float kick = Segment(u, 0.58f, 0.72f);
        float breath = Mathf.Sin(Mathf.PI * Mathf.Clamp01((u - 0.12f) / 0.4f));
        float glide = Segment(u, 0.70f, 0.85f) * (1f - Segment(u, 0.95f, 1f));

        float strokeThigh = -4f + 46f * recover * (1f - kick);
        float strokeKnee = -3f - 112f * recover * (1f - kick);
        float strokeRoll = 18f * recover * (1f - kick) + 24f * Mathf.Sin(Mathf.PI * kick);
        float strokePitch = 44f + 6f * glide - 12f * breath;
        float strokeSpine = 2f - 7f * breath;
        float strokeBob = 0.035f * breath - 0.03f * recover * (1f - kick);

        // ---- treading water
        float s = Mathf.Sin(treadAngle), c = Mathf.Cos(treadAngle);
        float treadPitch = 8f;
        float treadSpine = 3f;
        float treadBob = 0.03f * Mathf.Sin(2f * treadAngle);

        lThigh = Mathf.Lerp(38f + 12f * s, strokeThigh, stroke);
        rThigh = Mathf.Lerp(38f - 12f * s, strokeThigh, stroke);
        lKnee = Mathf.Lerp(-78f + 24f * c, strokeKnee, stroke);
        rKnee = Mathf.Lerp(-78f - 24f * c, strokeKnee, stroke);
        lRoll = -Mathf.Lerp(20f, strokeRoll, stroke);
        rRoll = Mathf.Lerp(20f, strokeRoll, stroke);
        spineOut = Mathf.Lerp(treadSpine, strokeSpine, stroke);
        bob = Mathf.Lerp(treadBob, strokeBob, stroke);
        bodyPitch = Mathf.Lerp(treadPitch, strokePitch, stroke);
        // Head-first when diving, more upright when kicking for the surface.
        bodyPitch += 30f * Mathf.Max(0f, -swimRise) - 10f * Mathf.Max(0f, swimRise);

        // Arm targets in the tilted chest frame (U = toward the head, F = where the chest faces).
        Quaternion tilt = Quaternion.AngleAxis((bodyPitch + spineOut * 1.65f) * swimBlend, transform.right);
        Vector3 U = tilt * transform.up, F = tilt * transform.forward, R = transform.right;
        swimChestUp = U;
        swimChestRight = R;
        StrokeArm(R, U, F, outSweep, inSweep, tuck, shoot, out Vector3 armR, out Vector3 foreR, out Vector3 palmR);
        StrokeArm(-R, U, F, outSweep, inSweep, tuck, shoot, out Vector3 armL, out Vector3 foreL, out Vector3 palmL);
        // Sculling: both hands sweep out and in together, palms angled down.
        Vector3 treadArmR = (R * 0.72f + F * 0.5f - U * 0.42f).normalized;
        Vector3 treadForeR = (F * 0.72f + R * (0.3f + 0.4f * s) - U * 0.18f).normalized;
        Vector3 treadArmL = (-R * 0.72f + F * 0.5f - U * 0.42f).normalized;
        Vector3 treadForeL = (F * 0.72f - R * (0.3f + 0.4f * s) - U * 0.18f).normalized;
        Vector3 treadPalmR = -F * 0.8f + (-U * 0.9f + R * 0.35f * s) * 0.35f;
        Vector3 treadPalmL = -F * 0.8f + (-U * 0.9f - R * 0.35f * s) * 0.35f;
        swimArmR = Vector3.Slerp(treadArmR, armR, stroke);
        swimForeR = Vector3.Slerp(treadForeR, foreR, stroke);
        swimArmL = Vector3.Slerp(treadArmL, armL, stroke);
        swimForeL = Vector3.Slerp(treadForeL, foreL, stroke);
        swimPalmR = Vector3.Slerp(treadPalmR, palmR, stroke);
        swimPalmL = Vector3.Slerp(treadPalmL, palmL, stroke);
    }

    /// <summary>
    /// One arm through the breaststroke. <paramref name="side"/> is the arm's outward direction.
    /// The palm vector follows this script's hand convention: −thumb × 0.8 + palm normal × 0.35.
    /// </summary>
    static void StrokeArm(Vector3 side, Vector3 U, Vector3 F, float outSweep, float inSweep, float tuck, float shoot,
        out Vector3 arm, out Vector3 fore, out Vector3 palm)
    {
        // Glide: arms straight ahead past the head, palms facing down to the bottom.
        Vector3 glideArm = (U * 0.97f + side * 0.12f + F * 0.18f).normalized;
        Vector3 glideFore = (U * 0.98f + side * 0.05f + F * 0.12f).normalized;
        Vector3 glidePalm = side * 0.8f + F * 0.35f;
        // Catch: hands sweep apart, palms turned outward.
        Vector3 catchArm = (U * 0.7f + side * 0.65f + F * 0.25f).normalized;
        Vector3 catchFore = (U * 0.6f + side * 0.55f + F * 0.55f).normalized;
        Vector3 catchPalm = F * 0.8f + side * 0.5f;
        // Insweep: elbows stay high, the hands pull in under the chest.
        Vector3 pullArm = (side * 0.8f + F * 0.5f + U * 0.15f).normalized;
        Vector3 pullFore = (F * 0.75f - side * 0.55f + U * 0.35f).normalized;
        Vector3 pullPalm = -U * 0.7f - F * 0.2f - side * 0.2f;
        // Tuck: hands meet under the chin, ready to shoot forward.
        Vector3 tuckArm = (F * 0.45f + U * 0.55f + side * 0.35f).normalized;
        Vector3 tuckFore = (U * 0.85f - side * 0.35f + F * 0.35f).normalized;
        Vector3 tuckPalm = -F * 0.8f - side * 0.35f;

        arm = Vector3.Slerp(Vector3.Slerp(Vector3.Slerp(Vector3.Slerp(glideArm, catchArm, outSweep), pullArm, inSweep), tuckArm, tuck), glideArm, shoot);
        fore = Vector3.Slerp(Vector3.Slerp(Vector3.Slerp(Vector3.Slerp(glideFore, catchFore, outSweep), pullFore, inSweep), tuckFore, tuck), glideFore, shoot);
        palm = Vector3.Lerp(Vector3.Lerp(Vector3.Lerp(Vector3.Lerp(glidePalm, catchPalm, outSweep), pullPalm, inSweep), tuckPalm, tuck), glidePalm, shoot);
    }

    void ChopWeights(out float lift, out float drive, out float release)
    {
        lift = chopPose.x;
        drive = chopPose.y;
        release = chopPose.z;
    }

    void PointAlong(Transform bone, Quaternion bind, Vector3 along)
    {
        if (bone == null || bone.parent == null || along.sqrMagnitude < 0.0001f)
            return;

        along.Normalize();
        Quaternion bindWorld = bone.parent.rotation * bind;
        Quaternion hang = Quaternion.FromToRotation(bindWorld * Vector3.up, along);
        bone.localRotation = Quaternion.Inverse(bone.parent.rotation) * (hang * bindWorld);
    }

    void AimBone(Transform bone, Quaternion bind, Vector3 along, Vector3 palm)
    {
        if (bone == null || bone.parent == null || along.sqrMagnitude < 0.0001f)
            return;

        along.Normalize();
        Quaternion bindWorld = bone.parent.rotation * bind;
        Quaternion hang = Quaternion.FromToRotation(bindWorld * Vector3.up, along);
        Quaternion hungWorld = hang * bindWorld;

        Vector3 wantPalm = Vector3.ProjectOnPlane(palm, along);
        Vector3 havePalm = Vector3.ProjectOnPlane(hungWorld * Vector3.forward, along);
        if (wantPalm.sqrMagnitude > 0.0001f && havePalm.sqrMagnitude > 0.0001f)
            hungWorld = Quaternion.FromToRotation(havePalm.normalized, wantPalm.normalized) * hungWorld;

        bone.localRotation = Quaternion.Inverse(bone.parent.rotation) * hungWorld;
    }

    static void CurlFingers(Transform[] bones, Quaternion[] bind, Vector3[] eulers,
        Vector3[] from = null, float weight = 1f)
    {
        if (bones == null)
            return;

        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] == null)
                continue;
            Vector3 e = from == null ? eulers[i] : Vector3.Lerp(from[i], eulers[i], weight);
            bones[i].localRotation = bind[i] * Quaternion.Euler(e.x, e.y, e.z);
        }
    }

    static float Ease(float t)
    {
        return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
    }

    void CachePose()
    {
        hips = FindBone("mixamorig:Hips");
        spine = FindBone("mixamorig:Spine");
        spine1 = FindBone("mixamorig:Spine1");
        spine2 = FindBone("mixamorig:Spine2");
        neck = FindBone("mixamorig:Neck");
        leftShoulder = FindBone("mixamorig:LeftShoulder");
        rightShoulder = FindBone("mixamorig:RightShoulder");
        leftUpLeg = FindBone("mixamorig:LeftUpLeg");
        rightUpLeg = FindBone("mixamorig:RightUpLeg");
        leftLeg = FindBone("mixamorig:LeftLeg");
        rightLeg = FindBone("mixamorig:RightLeg");
        leftFoot = FindBone("mixamorig:LeftFoot");
        rightFoot = FindBone("mixamorig:RightFoot");
        leftArm = FindBone("mixamorig:LeftArm");
        rightArm = FindBone("mixamorig:RightArm");
        leftForeArm = FindBone("mixamorig:LeftForeArm");
        rightForeArm = FindBone("mixamorig:RightForeArm");
        leftHand = FindBone("mixamorig:LeftHand");
        rightHand = FindBone("mixamorig:RightHand");

        hipsRot = Rot(hips);
        spineRot = Rot(spine);
        spine1Rot = Rot(spine1);
        spine2Rot = Rot(spine2);
        neckRot = Rot(neck);
        leftShoulderRot = Rot(leftShoulder);
        rightShoulderRot = Rot(rightShoulder);
        leftUpLegRot = Rot(leftUpLeg);
        rightUpLegRot = Rot(rightUpLeg);
        leftLegRot = Rot(leftLeg);
        rightLegRot = Rot(rightLeg);
        leftFootRot = Rot(leftFoot);
        rightFootRot = Rot(rightFoot);
        leftArmRot = Rot(leftArm);
        rightArmRot = Rot(rightArm);
        leftForeArmRot = Rot(leftForeArm);
        rightForeArmRot = Rot(rightForeArm);
        leftHandRot = Rot(leftHand);
        rightHandRot = Rot(rightHand);
        hipsPos = hips != null ? hips.localPosition : Vector3.zero;
        CacheHands();
    }

    void CacheHands()
    {
        string[] joints =
        {
            "HandIndex1", "HandIndex2", "HandIndex3",
            "HandMiddle1", "HandMiddle2", "HandMiddle3",
            "HandRing1", "HandRing2", "HandRing3",
            "HandPinky1", "HandPinky2", "HandPinky3",
            "HandThumb1", "HandThumb2", "HandThumb3"
        };

        restFingerEuler = new Vector3[]
        {
            new Vector3(24f, 0f, 0f), new Vector3(28f, 0f, 0f), new Vector3(16f, 0f, 0f),
            new Vector3(26f, 0f, 0f), new Vector3(30f, 0f, 0f), new Vector3(18f, 0f, 0f),
            new Vector3(24f, 0f, 0f), new Vector3(28f, 0f, 0f), new Vector3(16f, 0f, 0f),
            new Vector3(20f, 0f, 0f), new Vector3(24f, 0f, 0f), new Vector3(14f, 0f, 0f),
            new Vector3(10f, 16f, 0f), new Vector3(10f, 0f, 0f), new Vector3(8f, 0f, 0f)
        };
        gripFingerEuler = new Vector3[]
        {
            new Vector3(68f, 0f, 0f), new Vector3(78f, 0f, 0f), new Vector3(52f, 0f, 0f),
            new Vector3(70f, 0f, 0f), new Vector3(80f, 0f, 0f), new Vector3(54f, 0f, 0f),
            new Vector3(66f, 0f, 0f), new Vector3(76f, 0f, 0f), new Vector3(50f, 0f, 0f),
            new Vector3(58f, 0f, 0f), new Vector3(68f, 0f, 0f), new Vector3(44f, 0f, 0f),
            new Vector3(18f, 28f, 0f), new Vector3(14f, 0f, 0f), new Vector3(16f, 0f, 0f)
        };

        // Swimming: fingers together and nearly straight, thumb alongside.
        swimFingerEuler = new Vector3[restFingerEuler.Length];
        for (int i = 0; i < restFingerEuler.Length; i++)
            swimFingerEuler[i] = restFingerEuler[i] * (i >= 12 ? 0.6f : 0.25f);

        leftFingers = new Transform[joints.Length];
        rightFingers = new Transform[joints.Length];
        leftFingerBind = new Quaternion[joints.Length];
        rightFingerBind = new Quaternion[joints.Length];
        for (int i = 0; i < joints.Length; i++)
        {
            leftFingers[i] = FindBone("mixamorig:Left" + joints[i]);
            rightFingers[i] = FindBone("mixamorig:Right" + joints[i]);
            leftFingerBind[i] = Rot(leftFingers[i]);
            rightFingerBind[i] = Rot(rightFingers[i]);
        }
    }

    Transform FindBone(string boneName)
    {
        Transform[] bones = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i].name == boneName)
                return bones[i];
        }

        return null;
    }

    static Quaternion Rot(Transform bone)
    {
        return bone != null ? bone.localRotation : Quaternion.identity;
    }

    void Pose(Transform bone, Quaternion bind, float pitch, float yaw, float roll)
    {
        if (bone == null || bone.parent == null)
            return;

        Quaternion offset = Quaternion.identity;
        if (Mathf.Abs(roll) > 0.01f)
            offset = Quaternion.AngleAxis(roll, bone.parent.InverseTransformDirection(transform.forward)) * offset;
        if (Mathf.Abs(pitch) > 0.01f)
            offset = Quaternion.AngleAxis(pitch, bone.parent.InverseTransformDirection(transform.right)) * offset;
        if (Mathf.Abs(yaw) > 0.01f)
            offset = Quaternion.AngleAxis(yaw, bone.parent.InverseTransformDirection(transform.up)) * offset;

        bone.localRotation = offset * bind;
    }
}
