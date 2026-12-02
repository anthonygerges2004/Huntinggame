using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public partial class GameHUD
{
    Villager partner;
    Canvas conversationCanvas;
    TMP_Text conversationTitle, hunterLine, npcLine;
    TMP_InputField messageField;
    string pendingAnswer;
    float answerAfter, closeAfter = -1f;
    // One-click questions suited to whoever the player is talking to.
    readonly Button[] topicButtons = new Button[4];
    readonly TMP_Text[] topicLabels = new TMP_Text[4];
    string[] topics = new string[0];
    static int closedConversationFrame = -1;
    public static Villager ConversationPartner => Instance != null ? Instance.partner : null;
    public static bool ConversationInput => ConversationPartner != null || closedConversationFrame == Time.frameCount;

    public void BeginConversation(Villager npc)
    {
        if (!built || npc == null || Inventory.IsOpen || npc.Down || npc.Sleeping) return;
        if (conversationCanvas == null) BuildConversation();
        partner = npc;
        conversationCanvas.gameObject.SetActive(true);
        conversationTitle.text = npc.SpeakerName;
        hunterLine.text = "";
        npcLine.text = npc.Greet();
        closeAfter = -1f;
        RefreshTopics();
        messageField.SetTextWithoutNotify("");
        messageField.ActivateInputField();
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    void SendConversationLine(string text)
    {
        string words = text.Trim();
        if (partner == null || words.Length == 0 || pendingAnswer != null) return;
        partner.StopGreeting();
        hunterLine.text = "You   " + words;
        npcLine.text = "";
        pendingAnswer = partner.ReplyTo(words);
        answerAfter = Time.unscaledTime + 0.35f;
        VillageSpeech.Say(words, true);
        messageField.SetTextWithoutNotify("");
    }

    void TickConversation()
    {
        if (partner == null || !partner.isActiveAndEnabled || partner.Down || partner.Sleeping ||
            PlayerView.Body() == null || Vector3.Distance(PlayerView.Position(), partner.transform.position) > 5f ||
            CastleMarket.InCustody || GamePause.Active || (PlayerHealth.Instance != null && PlayerHealth.Instance.isDead) ||
            (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame))
        {
            EndConversation();
            return;
        }
        if (pendingAnswer != null && Time.unscaledTime >= answerAfter &&
            (!VillageSpeech.Busy || Time.unscaledTime > answerAfter + 25f))
        {
            npcLine.text = partner.SpeakerName + "   " + pendingAnswer;
            VillageSpeech.Say(pendingAnswer);
            pendingAnswer = null;
            // After a goodbye the card stays up just long enough to read the reply.
            if (partner.Farewell) closeAfter = Time.unscaledTime + 2.2f;
            else messageField.ActivateInputField();
            RefreshTopics();
        }
        else if (closeAfter > 0f && pendingAnswer == null && Time.unscaledTime >= closeAfter)
            EndConversation();
    }

    void RefreshTopics()
    {
        topics = partner != null ? partner.Topics() : new string[0];
        for (int i = 0; i < topicButtons.Length; i++)
        {
            if (topicButtons[i] == null) continue;
            bool shown = i < topics.Length;
            topicButtons[i].gameObject.SetActive(shown);
            if (shown) topicLabels[i].text = topics[i];
        }
    }

    void AskTopic(int index)
    {
        if (index < topics.Length) SendConversationLine(topics[index]);
    }

    public void EndConversation()
    {
        if (partner != null) partner.StopGreeting();
        VillageSpeech.Stop();
        partner = null;
        pendingAnswer = null;
        closeAfter = -1f;
        closedConversationFrame = Time.frameCount;
        if (conversationCanvas != null) conversationCanvas.gameObject.SetActive(false);
    }

    void BuildConversation()
    {
        var root = new GameObject("Village conversation", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        conversationCanvas = root.GetComponent<Canvas>();
        conversationCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        conversationCanvas.sortingOrder = 85;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(RefWidth, RefHeight);
        scaler.matchWidthOrHeight = 0.5f;
        var card = Panel(root.transform, "Conversation", new Vector2(0.5f, 0), new Vector2(0, 30),
            new Vector2(710, 306), new Color(0.055f, 0.06f, 0.065f, 0.97f), 14f);
        card.pivot = new Vector2(0.5f, 0);
        conversationTitle = ConversationText(card, 20, 16, 34, Gold);
        hunterLine = ConversationText(card, 17, 55, 55, TextDim);
        npcLine = ConversationText(card, 19, 113, 68, TextMain);
        MakeButton(card, "LEAVE", new Vector2(594, -12), new Vector2(96, 34), EndConversation, out _);
        var field = Img(card, "Message", roundSprite, new Color(0.15f, 0.16f, 0.17f), 6);
        Place(field.rectTransform, Vector2.up, new Vector2(20, -193), new Vector2(550, 48), Vector2.up);
        field.raycastTarget = true;
        messageField = field.gameObject.AddComponent<TMP_InputField>();
        var viewport = new GameObject("Text area", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
        viewport.SetParent(field.transform, false);
        Stretch(viewport);
        viewport.offsetMin = new Vector2(12, 2); viewport.offsetMax = new Vector2(-12, -2);
        var input = (TextMeshProUGUI)Text(viewport, "", 18, TextMain, TextAlignmentOptions.MidlineLeft, false);
        var hint = Text(viewport, "Ask anything, or pick a question below…", 18, TextDim, TextAlignmentOptions.MidlineLeft, false);
        Stretch(input.rectTransform); Stretch(hint.rectTransform);
        messageField.textViewport = viewport;
        messageField.textComponent = input;
        messageField.placeholder = hint;
        messageField.targetGraphic = field;
        messageField.richText = false;
        messageField.characterLimit = 160;
        messageField.lineType = TMP_InputField.LineType.SingleLine;
        messageField.onSubmit.AddListener(SendConversationLine);
        MakeButton(card, "SAY", new Vector2(584, -193), new Vector2(106, 48),
            () => SendConversationLine(messageField.text), out _);
        for (int i = 0; i < topicButtons.Length; i++)
        {
            int index = i;
            topicButtons[i] = MakeButton(card, "", new Vector2(20 + i * 170, -252), new Vector2(160, 38), () => AskTopic(index), out TMP_Text label);
            label.characterSpacing = 0f;
            label.enableAutoSizing = true;
            label.fontSizeMin = 10f;
            label.fontSizeMax = 14f;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.color = Gold;
            topicLabels[i] = label;
        }
    }

    TMP_Text ConversationText(RectTransform card, float size, float top, float height, Color color)
    {
        var label = Text(card, "", size, color, TextAlignmentOptions.TopLeft, false);
        label.textWrappingMode = TextWrappingModes.Normal;
        label.overflowMode = TextOverflowModes.Ellipsis;
        Place(label.rectTransform, Vector2.up, new Vector2(20, -top), new Vector2(670, height), Vector2.up);
        return label;
    }
}
