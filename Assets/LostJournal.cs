using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The Lost Hunter's Journal. Elias Varn, the valley's best tracker, vanished one autumn. His
/// diary was torn apart and scattered. One page at a time appears in the world, pinned to a stake
/// and fluttering, each one further out than the last. Read a page (E) to hear his story; the end
/// of each page tells you roughly where he went next. The eighth page leads to the cache he buried
/// before he disappeared.
/// </summary>
public class LostJournal : MonoBehaviour
{
    public const bool Enabled = true;

    static readonly string[] Pages =
    {
        "Day 1. The tanner pays double for a clean pelt, so I'm going further out than the others dare. Left a mark on the old ridge to the {0}. If anyone finds this, I went that way.",
        "Day 3. Deer tracks that just... stop. No blood, no prints leading off. As if the animal stepped into the air. I'm following the line of them {0}.",
        "Day 6. Something stood at the treeline last night. Taller than a man, antlers like dead branches. When I looked straight at it, there was only a bundle of sticks. Moving camp {0}, away from it.",
        "Day 9. Saw lights on the water and between the trees. They run when you chase them, but they lead somewhere. The old folk call them wisps. I went {0} after one.",
        "Day 12. The sky turned green and a white stag walked past my fire like I wasn't there. It went up to the stones on the hill. I think the stones are older than the castle. Heading {0}.",
        "Day 15. Blood on the moon tonight. The wolves sang until dawn. Hunting was easy, too easy, like the valley was giving the animals to me. I don't like owing it. Going {0}.",
        "Day 19. The stag again. It waited for me this time. I think it wants me to follow. I'm leaving the rest of my things buried, in case I don't come back. Last stretch, {0}.",
        "Day 20. Everything I own of value is buried here, under this page. Whoever reads this: take it, and hunt well. I'm going up to the stones tonight. I don't think I'll be cold anymore.",
    };

    int index;
    Vector3 spot;
    GameObject page;
    bool showing;
    float showUntil;
    string shownText = "";
    bool digging;
    float dig;
    bool done;
    Vector3 origin;
    Texture2D paper, dot;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Enabled && Object.FindAnyObjectByType<LostJournal>() == null)
            new GameObject("_LostJournal").AddComponent<LostJournal>();
    }

    System.Collections.IEnumerator Start()
    {
        paper = new Texture2D(1, 1);
        paper.SetPixel(0, 0, new Color(0.86f, 0.8f, 0.66f, 0.97f));
        paper.Apply();
        dot = new Texture2D(1, 1);
        dot.SetPixel(0, 0, Color.white);
        dot.Apply();
        yield return new WaitForSeconds(2f);
        GameObject tent = GameObject.Find("FCP_Tent_Type1_Color1");
        origin = tent != null ? tent.transform.position : PlayerView.Position();
        PlaceNext(origin, 45f, 75f);
    }

    // The next page, further out than the last, in a direction the previous page names.
    void PlaceNext(Vector3 from, float minDist, float maxDist)
    {
        for (int tries = 0; tries < 50; tries++)
        {
            Vector3 p = from + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(minDist, maxDist);
            if (!WorldGround.TryGetGround(p, out Vector3 g, out Vector3 n))
                continue;
            if (n.y < 0.8f || WaterBodies.InsideWater(g))
                continue;
            if (Physics.OverlapSphere(g + Vector3.up * 1.2f, 1.5f, ~0, QueryTriggerInteraction.Ignore).Length > 1)
                continue;
            spot = g;
            page = BuildPage(g, index == Pages.Length - 1);
            return;
        }
        // Nothing suitable there (water, buildings): fall back to open ground nearer camp.
        if (from != origin)
            PlaceNext(origin, 80f, 260f + index * 40f);
    }

    static GameObject BuildPage(Vector3 ground, bool last)
    {
        GameObject root = new GameObject("JournalPage");
        root.transform.position = ground;
        Material wood = MeshForge.Lit("PageStake", new Color(0.36f, 0.26f, 0.16f), 0.1f);
        Material paperMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "JournalPaper" };
        paperMat.color = new Color(0.9f, 0.85f, 0.7f);
        paperMat.EnableKeyword("_EMISSION");
        paperMat.SetColor("_EmissionColor", new Color(0.35f, 0.3f, 0.2f));

        GameObject stake = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(stake.GetComponent<Collider>());
        stake.transform.SetParent(root.transform, false);
        stake.transform.localPosition = Vector3.up * 0.6f;
        stake.transform.localScale = new Vector3(0.06f, 1.2f, 0.06f);
        stake.GetComponent<Renderer>().sharedMaterial = wood;

        GameObject sheet = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(sheet.GetComponent<Collider>());
        sheet.name = "Sheet";
        sheet.transform.SetParent(root.transform, false);
        sheet.transform.localPosition = new Vector3(0f, 1.05f, 0.04f);
        sheet.transform.localScale = new Vector3(0.24f, 0.32f, 1f);
        sheet.GetComponent<Renderer>().sharedMaterial = paperMat;

        if (last)
        {
            // The cache: disturbed earth around the stake.
            GameObject mound = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(mound.GetComponent<Collider>());
            mound.transform.SetParent(root.transform, false);
            mound.transform.localPosition = new Vector3(0f, -0.15f, 0.6f);
            mound.transform.localScale = new Vector3(1.6f, 0.5f, 1.3f);
            mound.GetComponent<Renderer>().sharedMaterial = MeshForge.Lit("DugEarth", new Color(0.33f, 0.24f, 0.15f), 0.05f);
        }

        Light l = new GameObject("PageGlow").AddComponent<Light>();
        l.transform.SetParent(root.transform, false);
        l.transform.localPosition = new Vector3(0f, 1.2f, 0.4f);
        l.color = new Color(1f, 0.85f, 0.6f);
        l.range = 3f;
        l.intensity = 0.8f;
        return root;
    }

    void Update()
    {
        if (done || page == null)
            return;

        // The sheet flutters on its stake.
        Transform sheet = page.transform.Find("Sheet");
        if (sheet != null)
            sheet.localRotation = Quaternion.Euler(Mathf.Sin(Time.time * 3.1f) * 8f, Mathf.Sin(Time.time * 1.7f) * 12f, 0f);

        Vector3 me = PlayerView.Position();
        float d = Vector3.Distance(Flat(me), Flat(spot));
        bool last = index == Pages.Length - 1;
        if (GameHUD.Instance != null && d < 30f)
            GameHUD.Instance.ShowWorldTag(spot + Vector3.up * 1.7f, last ? "ELIAS'S CACHE" : "TORN JOURNAL PAGE",
                d < 2.5f ? (last && digging ? "Keep holding E to dig" : last ? "E to read, hold E to dig" : "E to read") : Mathf.RoundToInt(d) + " m");

        Keyboard kb = Keyboard.current;
        if (kb == null || Inventory.IsOpen || d >= 2.5f)
        {
            dig = 0f;
            return;
        }

        if (kb.eKey.wasPressedThisFrame)
            Read();

        if (last && showing)
        {
            digging = kb.eKey.isPressed;
            dig = digging ? dig + Time.deltaTime : 0f;
            if (dig > 1.8f)
                OpenCache();
        }
    }

    void Read()
    {
        bool last = index == Pages.Length - 1;
        Vector3 nextDir = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
        shownText = "Page " + (index + 1) + " of " + Pages.Length + "\n\n" + string.Format(Pages[index], Compass(nextDir));
        showing = true;
        showUntil = Time.time + 14f;
        if (last)
            return;

        HuntProgress.AddXp(30);
        Destroy(page);
        index++;
        // The next page lies roughly in the direction this page names.
        Vector3 from = spot + nextDir * (80f + index * 35f);
        PlaceNext(from, 10f, 40f + index * 10f);
        Notice("Journal page " + index + " of " + Pages.Length + " found. +30 XP");
    }

    void OpenCache()
    {
        done = true;
        showing = false;
        if (Inventory.Instance != null)
            Inventory.Instance.AddCoins(220);
        HuntProgress.AddXp(400);
        NightVision.Owned = true;
        if (page != null) Destroy(page);
        Notice("Elias's cache: 220 coins, his night-vision goggles, and a carved stag token. +400 XP. Rest easy, Elias.");
    }

    static string Compass(Vector3 d)
    {
        float a = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        string[] names = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
        return names[Mathf.RoundToInt(Mathf.Repeat(a, 360f) / 45f) % 8];
    }

    void OnGUI()
    {
        if (!showing)
            return;
        if (Time.time > showUntil || (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame))
        {
            showing = false;
            return;
        }
        float w = Mathf.Min(560f, Screen.width - 80f), h = 250f;
        Rect r = new Rect((Screen.width - w) * 0.5f, Screen.height * 0.18f, w, h);
        GUI.color = new Color(0f, 0f, 0f, 0.35f);
        GUI.DrawTexture(new Rect(r.x + 6f, r.y + 6f, w, h), dot);
        GUI.color = Color.white;
        GUI.DrawTexture(r, paper);
        GUIStyle s = new GUIStyle(GUI.skin.label)
        {
            wordWrap = true,
            fontSize = 16,
            fontStyle = FontStyle.Italic,
            alignment = TextAnchor.UpperLeft,
            padding = new RectOffset(28, 28, 22, 22)
        };
        s.normal.textColor = new Color(0.22f, 0.15f, 0.08f);
        GUI.Label(r, shownText, s);
        GUIStyle hint = new GUIStyle(s) { fontSize = 11, fontStyle = FontStyle.Normal, alignment = TextAnchor.LowerRight };
        hint.normal.textColor = new Color(0.35f, 0.27f, 0.18f, 0.8f);
        GUI.Label(r, index == Pages.Length - 1 && !done ? "Hold E to dig up the cache   ·   right-click to close" : "right-click to close", hint);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static void Notice(string text)
    {
        if (Inventory.Instance != null)
            Inventory.Instance.ShowNotice(text);
    }
}
