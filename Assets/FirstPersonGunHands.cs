using UnityEngine;
using UnityEngine.Rendering;

// One camera-space arm rig follows whichever view model is currently equipped.
public sealed class FirstPersonGunHands : MonoBehaviour
{
    Arm right, left;
    readonly Transform[] fingers = new Transform[15];
    readonly Quaternion[] open = new Quaternion[15], closed = new Quaternion[15];

    public static FirstPersonGunHands Create(Transform camera, float scale)
    {
        var prefab = Resources.Load<GameObject>("Characters/Survivalist");
        GameObject model = Instantiate(prefab, camera, false);
        model.name = "First Person Gun Hands";
        var animator = model.GetComponent<Animator>();
        animator.Rebind();
        animator.enabled = false;
        Transform sleeves = model.transform.Find("FPS_HANDS");
        foreach (Renderer mesh in model.GetComponentsInChildren<Renderer>(true))
        {
            mesh.enabled = mesh.transform.IsChildOf(sleeves) && !mesh.name.EndsWith("FPS_Arms");
            if (mesh.enabled)
            {
                mesh.shadowCastingMode = ShadowCastingMode.Off;
                ((SkinnedMeshRenderer)mesh).updateWhenOffscreen = true;
            }
        }
        sleeves.gameObject.SetActive(true);
        var hands = model.AddComponent<FirstPersonGunHands>();
        for (int i = 0; i < hands.fingers.Length; i++)
        {
            var joint = animator.GetBoneTransform((HumanBodyBones)((int)HumanBodyBones.LeftThumbProximal + i));
            hands.fingers[i] = joint;
            if (joint != null) hands.open[i] = joint.localRotation;
        }

        // Use humanoid finger muscles so each glove curls around the prop in its own bone axes.
        using (var handler = new HumanPoseHandler(animator.avatar, animator.transform))
        {
            var pose = new HumanPose();
            handler.GetHumanPose(ref pose);
            for (int i = 0; i < pose.muscles.Length; i++)
            {
                string muscle = HumanTrait.MuscleName[i];
                if (muscle.Contains("Stretched"))
                    pose.muscles[i] = muscle.Contains("Thumb") ? -0.48f : -0.62f;
            }
            handler.SetHumanPose(ref pose);
        }
        WeaponHold.SetWorldScale(model.transform, scale);
        for (int i = 0; i < hands.fingers.Length; i++)
            if (hands.fingers[i] != null) hands.closed[i] = hands.fingers[i].localRotation;
        hands.right = new Arm(animator, false);
        hands.left = new Arm(animator, true);
        Vector3 shoulders = (hands.left.upper.position + hands.right.upper.position) * 0.5f;
        model.transform.position += camera.TransformPoint(new Vector3(0.06f, -0.23f, 0.05f)) - shoulders;
        return hands;
    }

    public void Pose(Transform gun, Vector3 rightGrip, Vector3 leftContact, Quaternion leftRotation, float release)
    {
        Transform camera = transform.parent;
        right.Place(gun.TransformPoint(rightGrip), gun.rotation, camera.right * 0.65f - camera.up);
        left.Place(leftContact, leftRotation, -camera.right * 0.65f - camera.up);
        for (int i = 0; i < fingers.Length; i++)
            if (fingers[i] != null) fingers[i].localRotation = Quaternion.Slerp(closed[i], open[i], release);
    }

    sealed class Arm
    {
        public readonly Transform upper;
        readonly Transform lower, hand;
        readonly Quaternion palmFrame;
        readonly Vector3 palmOffset;

        public Arm(Animator avatar, bool left)
        {
            upper = avatar.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            lower = avatar.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            hand = avatar.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            HandAxeGrip.TryPalmFrame(hand,
                avatar.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal),
                avatar.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal),
                avatar.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal),
                out Vector3 palm, out Quaternion frame, left);
            palmFrame = Quaternion.Inverse(frame) * hand.rotation;
            palmOffset = hand.InverseTransformPoint(palm);
        }

        public void Place(Vector3 target, Quaternion frame, Vector3 elbow)
        {
            Quaternion rotation = frame * palmFrame;
            Vector3 wrist = target - rotation * Vector3.Scale(palmOffset, hand.lossyScale);
            CarcassBackCarry.SolveArm(upper, lower, hand, wrist, elbow, 1f);
            hand.rotation = rotation;
        }
    }
}
