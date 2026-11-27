using System.Collections.Generic;
using UnityEngine;

/// <summary>Ground wildlife in metres, facing local +Z. Head and leg pivots are shared with the gait and fall poses.</summary>
public static class GroundCritterVisual
{
    public const string BodyName = "CritterBody";

    // Distance along the body, half-width, underside and topline.
    static Vector4 Ring(float z, float width, float bottom, float top) => new Vector4(z, width, bottom, top);

    static readonly CritterContour PigBody = new CritterContour(
        Ring(-.49f,.012f,.38f,.42f), Ring(-.455f,.11f,.28f,.51f), Ring(-.36f,.196f,.21f,.577f),
        Ring(-.19f,.218f,.19f,.61f), Ring(.03f,.224f,.17f,.625f), Ring(.18f,.207f,.19f,.624f),
        Ring(.275f,.16f,.245f,.589f), Ring(.35f,.096f,.33f,.526f), Ring(.39f,.018f,.40f,.445f));
    static readonly CritterContour BoarBody = new CritterContour(
        Ring(-.49f,.012f,.38f,.42f), Ring(-.43f,.123f,.265f,.514f), Ring(-.32f,.176f,.213f,.562f),
        Ring(-.13f,.187f,.218f,.605f), Ring(.06f,.216f,.169f,.67f), Ring(.18f,.219f,.163f,.688f),
        Ring(.288f,.156f,.231f,.623f), Ring(.37f,.084f,.326f,.505f), Ring(.39f,.014f,.38f,.416f));
    static readonly CritterContour PigHead = new CritterContour(
        Ring(-.09f,.065f,-.065f,.095f), Ring(-.01f,.143f,-.121f,.142f), Ring(.08f,.159f,-.139f,.133f),
        Ring(.16f,.129f,-.121f,.098f), Ring(.23f,.089f,-.114f,.046f), Ring(.31f,.059f,-.096f,.003f),
        Ring(.36f,.051f,-.088f,-.012f));
    static readonly CritterContour DogBody = new CritterContour(
        Ring(-.46f,.012f,-.01f,.018f), Ring(-.41f,.092f,-.09f,.10f), Ring(-.30f,.133f,-.116f,.144f),
        Ring(-.15f,.112f,-.09f,.146f), Ring(.035f,.145f,-.142f,.153f), Ring(.16f,.15f,-.168f,.159f),
        Ring(.25f,.115f,-.115f,.191f), Ring(.32f,.088f,-.006f,.215f), Ring(.365f,.052f,.066f,.198f));
    static readonly CritterContour DogHead = new CritterContour(
        Ring(-.10f,.055f,-.052f,.078f), Ring(-.045f,.104f,-.084f,.115f), Ring(.03f,.115f,-.091f,.113f),
        Ring(.106f,.087f,-.076f,.081f), Ring(.157f,.064f,-.065f,.036f),
        Ring(.222f,.044f,-.056f,.021f), Ring(.252f,.031f,-.043f,.012f));
    static readonly CritterContour RabbitBody = new CritterContour(
        Ring(-.218f,.016f,.127f,.17f), Ring(-.186f,.081f,.073f,.239f), Ring(-.123f,.11f,.058f,.288f),
        Ring(-.052f,.112f,.065f,.298f), Ring(.036f,.087f,.085f,.269f), Ring(.103f,.073f,.119f,.256f),
        Ring(.153f,.045f,.17f,.253f));
    static readonly CritterContour RabbitHead = new CritterContour(
        Ring(-.049f,.041f,-.053f,.043f), Ring(-.008f,.068f,-.072f,.074f), Ring(.044f,.065f,-.065f,.077f),
        Ring(.08f,.05f,-.059f,.047f), Ring(.108f,.034f,-.047f,.015f), Ring(.126f,.013f,-.029f,-.004f));

    // These smaller contours use unit length; their scales set the thickness and reach of each part.
    static readonly CritterContour Ear = new CritterContour(
        Ring(0,.25f,-.22f,.19f), Ring(.2f,.49f,-.45f,.38f), Ring(.48f,.44f,-.4f,.38f),
        Ring(.78f,.245f,-.19f,.21f), Ring(1,.012f,-.012f,.012f));
    static readonly CritterContour Thigh = new CritterContour(
        Ring(-.17f,.12f,-.12f,.12f), Ring(.02f,.46f,-.5f,.50f), Ring(.26f,.50f,-.52f,.54f),
        Ring(.69f,.38f,-.36f,.40f), Ring(.98f,.27f,-.27f,.25f), Ring(1.09f,.12f,-.12f,.12f));
    static readonly CritterContour Shin = new CritterContour(
        Ring(-.08f,.21f,-.20f,.21f), Ring(.03f,.44f,-.46f,.49f), Ring(.35f,.32f,-.34f,.34f),
        Ring(.74f,.247f,-.29f,.28f), Ring(.94f,.32f,-.32f,.32f), Ring(1,.23f,-.23f,.23f));
    static readonly CritterContour Brush = new CritterContour(
        Ring(0,.12f,-.14f,.14f), Ring(.16f,.28f,-.33f,.31f), Ring(.43f,.48f,-.56f,.44f),
        Ring(.64f,.49f,-.54f,.44f), Ring(.83f,.34f,-.31f,.35f), Ring(1,.015f,-.01f,.02f));
    static readonly CritterContour Tusk = new CritterContour(
        Ring(0,.009f,-.009f,.01f), Ring(.019f,.012f,-.006f,.017f), Ring(.037f,.009f,.003f,.021f),
        Ring(.05f,.006f,.015f,.028f), Ring(.059f,.001f,.037f,.04f));
    static readonly CritterContour Hoof = new CritterContour(
        Ring(-.5f,.24f,0,.57f), Ring(-.2f,.48f,0,.97f), Ring(.2f,.44f,0,.76f), Ring(.5f,.22f,0,.31f));
    static readonly Dictionary<QuarryKind, Material> pelts = new Dictionary<QuarryKind, Material>();
    static Material foxBrush;

    public static void Build(Transform parent, QuarryKind kind)
    {
        if (kind == QuarryKind.None)
            kind = QuarryKind.Pig;
        Material coat = Pelt(kind);
        switch (kind)
        {
            case QuarryKind.Fox:
            case QuarryKind.Wolf:
                BuildCanine(parent, coat, kind == QuarryKind.Fox);
                break;
            case QuarryKind.Rabbit:
                BuildRabbit(parent, coat);
                break;
            default:
                BuildPig(parent, coat, kind == QuarryKind.Boar);
                break;
        }

        if (!parent.TryGetComponent(out CritterGait gait))
            gait = parent.gameObject.AddComponent<CritterGait>();
        gait.hop = kind == QuarryKind.Rabbit;
        gait.amplitude = gait.hop ? 34f : kind == QuarryKind.Pig ? 17f : 24f;
    }

    static Material Pelt(QuarryKind kind)
    {
        if (!pelts.TryGetValue(kind, out Material material) || material == null)
        {
            material = new Material(CreatureForm.Fur(Color.white)) { name = kind + " coat" };
            material.mainTexture = Resources.Load<Texture2D>("WildlifeCoats/" + kind);
            pelts[kind] = material;
        }
        return material;
    }

    static Transform Part(Transform parent, string name, CritterContour contour, Material mat,
        Vector3 position, Vector3 scale, Quaternion rotation = default)
    {
        return CreatureForm.Add(parent, contour.Surface, mat, name, position,
            rotation == default ? Quaternion.identity : rotation, scale).transform;
    }

    static void Oval(Transform parent, string name, Material mat, Vector3 position, Vector3 scale)
    {
        CreatureForm.Add(parent, CreatureForm.Shape.Ball, mat, name, position, scale);
    }

    static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

    static void BuildPig(Transform parent, Material coat, bool boar)
    {
        float s = boar ? 1.14f : 1f;
        Color skin = boar ? new Color(.29f,.203f,.17f) : new Color(.59f,.385f,.344f);
        Material leather = CreatureForm.Keratin(skin);
        Material horn = CreatureForm.Keratin(new Color(.19f,.155f,.13f));
        Material innerEar = CreatureForm.Fur(skin * .83f);
        Part(parent, BodyName, boar ? BoarBody : PigBody, coat, Vector3.zero, Vector3.one * s);
        Transform head = Part(parent, "Head", PigHead, coat, V(0,.443f,.233f) * s,
            V(1,1,boar ? 1.1f : 1f) * s);
        Oval(head, "Snout disc", leather, V(0,-.049f,.359f), V(.126f,.095f,.044f));
        for (int side = -1; side <= 1; side += 2)
        {
            Oval(head, "Nostril", EyeMaterial, V(side*.031f,-.049f,.378f), V(.019f,.027f,.008f));
            Oval(head, "Eye", EyeMaterial, V(side*.139f,.043f,.133f), V(.023f,.024f,.030f));
            Pinna(head, coat, innerEar, V(side*.098f,.092f,.014f), V(.127f,.047f,boar ? .117f : .143f),
                Quaternion.Euler(boar ? -101f : -69f, side*22f, -side*(boar ? 22f : 41f)));
            if (boar)
                Part(head, "Tusk", Tusk, CreatureForm.Keratin(new Color(.83f,.77f,.60f)),
                    V(side*.068f,-.091f,.249f), Vector3.one, Quaternion.Euler(-18f,side*68f,0));
        }
        for (int side = -1; side <= 1; side += 2)
        {
            Leg(parent, side, false, V(side*.144f,.386f,.194f)*s, .137f*s, .015f*s, -.033f*s, coat, horn, true);
            Leg(parent, side, true, V(side*.144f,.413f,-.306f)*s, .163f*s, .069f*s, -.040f*s, coat, horn, true);
        }
        Transform tail = Joint(parent, "Tail", V(0,.461f,-.449f)*s);
        tail.localScale = Vector3.one*s;
        if (boar)
        {
            Segment(tail, "Tail stem", Shin, coat, Vector3.zero, V(.014f,-.167f,-.053f), .029f,.032f);
            Part(tail, "Tail tuft", Brush, coat, V(.014f,-.147f,-.050f), V(.052f,.052f,.092f), Quaternion.Euler(108f,0,0));
        }
        else
        {
            Vector3 from = Vector3.zero;
            for (int i = 1; i <= 14; i++)
            {
                float t = i / 14f;
                float angle = t * 2.35f * Mathf.PI;
                float radius = .04f * (1f - .48f*t);
                Vector3 to = V(.03f*t, radius*Mathf.Sin(angle), -.04f + radius*Mathf.Cos(angle) - .044f*t);
                Segment(tail, "Curl", Shin, leather, from, to, .023f-.012f*t,.023f-.012f*t);
                from = to;
            }
        }
    }

    static Material EyeMaterial => CreatureForm.Eye(new Color(.055f,.044f,.038f));

    static void Pinna(Transform head, Material coat, Material inside, Vector3 pos, Vector3 size, Quaternion angle)
    {
        Transform ear = Part(head, "Ear", Ear, coat, pos, size, angle);
        Part(ear, "Inner ear", Ear, inside, V(0,-.21f,.13f), V(.72f,.61f,.73f));
    }

    static void BuildCanine(Transform parent, Material coat, bool fox)
    {
        Vector3 size = fox ? V(.77f,.76f,.75f) : Vector3.one;
        float shoulder = fox ? .353f : .495f;
        Part(parent, BodyName, DogBody, coat, V(0,shoulder,0), size);
        Transform head = Part(parent, "Head", DogHead, coat,
            V(0,shoulder+.128f*size.y,.319f*size.z), size);
        Material nose = CreatureForm.Keratin(new Color(.105f,.089f,.079f));
        Material pads = CreatureForm.Fur(fox ? new Color(.195f,.14f,.11f) : new Color(.44f,.39f,.315f));
        Oval(head, "Nose", nose, V(0,-.012f,.252f), V(.071f,.048f,.037f));
        Material iris = CreatureForm.Eye(new Color(.47f,.335f,.16f));
        for (int side = -1; side <= 1; side += 2)
        {
            Oval(head, "Iris", iris, V(side*.094f,.043f,.094f), V(.023f,.025f,.032f));
            Oval(head, "Pupil", EyeMaterial, V(side*.101f,.044f,.100f), V(.014f,.017f,.020f));
            Pinna(head, coat, CreatureForm.Fur(new Color(.35f,.259f,.225f)), V(side*.061f,.077f,-.029f),
                V(.097f,.042f,fox ? .154f : .125f), Quaternion.Euler(-100f,side*13f,-side*12f));
            Leg(parent, side, false, V(side*.095f*size.x,shoulder,.173f*size.z), .09f*size.x,
                -.03f*size.z,-.015f*size.z,coat,pads,false);
            Leg(parent, side, true, V(side*.092f*size.x,shoulder+.01f,-.302f*size.z), .14f*size.x,
                .09f*size.z,-.056f*size.z,coat,pads,false);
        }
        if (fox && foxBrush == null)
        {
            foxBrush = new Material(coat) { name = "Fox brush", mainTexture = Resources.Load<Texture2D>("WildlifeCoats/FoxBrush") };
        }
        Part(parent, "Tail", Brush, fox ? foxBrush : coat, V(0,shoulder+.049f*size.y,-.393f*size.z),
            fox ? V(.128f,.139f,.41f) : V(.122f,.137f,.43f), Quaternion.Euler(fox ? 19f : 40f,180f,0));
    }

    static void BuildRabbit(Transform parent, Material coat)
    {
        Material paw = CreatureForm.Fur(new Color(.57f,.489f,.392f));
        Material innerEar = CreatureForm.Fur(new Color(.60f,.414f,.367f));
        Part(parent, BodyName, RabbitBody, coat, Vector3.zero, Vector3.one);
        Transform head = Part(parent, "Head", RabbitHead, coat, V(0,.248f,.113f), Vector3.one);
        Oval(head, "Nose", CreatureForm.Keratin(new Color(.465f,.32f,.286f)), V(0,-.014f,.123f), V(.030f,.019f,.016f));
        for (int side = -1; side <= 1; side += 2)
        {
            Oval(head, "Eye", EyeMaterial, V(side*.059f,.018f,.058f), V(.026f,.031f,.032f));
            Pinna(head, coat, innerEar, V(side*.029f,.057f,-.014f), V(.049f,.022f,.151f),
                Quaternion.Euler(-111f + side*5f,side*10f,-side*11f));
            Leg(parent, side, false, V(side*.054f,.173f,.081f), .047f,-.018f,0,coat,paw,false);
            Leg(parent, side, true, V(side*.068f,.192f,-.118f), .107f,.047f,-.038f,coat,paw,false,true);
        }
        Part(parent, "Tail", Brush, CreatureForm.Fur(new Color(.80f,.76f,.67f)), V(0,.146f,-.175f),
            V(.063f,.071f,.083f), Quaternion.Euler(-28f,180f,0));
    }

    static Transform Joint(Transform parent, string name, Vector3 position)
    {
        Transform joint = new GameObject(name).transform;
        joint.SetParent(parent, false);
        joint.localPosition = position;
        return joint;
    }

    static void Segment(Transform parent, string name, CritterContour contour, Material material,
        Vector3 from, Vector3 to, float width, float depth)
    {
        Vector3 axis = to - from;
        Quaternion rotation = Quaternion.LookRotation(axis, Vector3.Cross(axis, Vector3.right));
        Part(parent, name, contour, material, from, V(width,depth,axis.magnitude), rotation);
    }

    static void Leg(Transform parent, int side, bool hind, Vector3 hip, float width, float kneeZ,
        float ankleZ, Material coat, Material footMat, bool hoof, bool longFoot = false)
    {
        string name = hind ? (side < 0 ? "LegHL" : "LegHR") : (side < 0 ? "LegFL" : "LegFR");
        Transform leg = Joint(parent, name, hip);
        Vector3 kneePos = V(0,-hip.y*(hind ? .46f : .50f),kneeZ);
        Segment(leg,"Upper",Thigh,coat,Vector3.zero,kneePos,width,width*(hind ? 1.26f : .92f));
        Transform knee = Joint(leg,"Knee",kneePos);
        float footHeight = Mathf.Min(width*.45f, hip.y*.15f);
        Vector3 ankle = V(0,-hip.y + footHeight,ankleZ) - kneePos;
        Vector3 hock = Vector3.Lerp(Vector3.zero,ankle,.56f);
        hock.z -= hind ? hip.y*.15f : 0f;
        Segment(knee,"Lower",Shin,coat,Vector3.zero,hock,width*.70f,width*.75f);
        Segment(knee,"Pastern",Shin,hoof ? coat : footMat,hock,ankle,width*.50f,width*.54f);
        if (hoof)
        {
            for (int toe = -1; toe <= 1; toe += 2)
                Part(knee,"Hoof",Hoof,footMat,ankle + V(toe*width*.121f,-footHeight,width*.09f),
                    V(width*.245f,footHeight*1.18f,width*.68f),Quaternion.Euler(0,toe*5f,0));
        }
        else
        {
            float reach = longFoot ? .112f : width*.87f;
            Oval(knee,"Paw",footMat,ankle + V(0,-footHeight*.48f,reach*.26f),
                V(width*.62f,footHeight*1.04f,reach));
        }
    }
}
