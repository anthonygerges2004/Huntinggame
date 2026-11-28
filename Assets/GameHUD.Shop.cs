using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Shop and world-label layer of the HUD, in the same style as everything else:
//   right of centre   the stall you are standing at: title, your wood, deal status, offers
//                     ("1  8 shotgun shells   2 wood" becomes key cap, label, price)
//   in the world      floating name tags (gun shop sign, working villagers)
// Callers ask every frame from Update or LateUpdate; anything not asked for is hidden.
public partial class GameHUD
{
    const int ShopRows = 14;
    const int WorldTags = 10;
    const float ShopRowH = 50f, ShopGap = 6f, ShopHeader = 92f, ShopFooter = 34f;

    // One item card: key badge, icon tile, name and detail, price pill, purchase flash.
    sealed class ShopRow
    {
        public RectTransform root;
        public Image bg, flash, cap, iconTile, pill;
        public TMP_Text key, label, detail, price;
        public RawImage picture;
        public string last;
        public float flashT;
    }

    CanvasGroup shopGroup;
    RectTransform shopPanel, shopGroupRect;
    Image shopBand, shopBandGlow, coinDot;
    TMP_Text shopTitle, shopStatus, shopWood, shopCoins, shopFooter;
    readonly List<ShopRow> shopRows = new List<ShopRow>();
    int shopAskedFrame = -10;
    string shopTitleWanted, shopStatusWanted, shopTitleShown;
    readonly List<string> shopLinesWanted = new List<string>();
    IReadOnlyList<Texture2D> shopIconsWanted;
    float shopOpenT;

    // Purchase receipt: slides in under the compass when something is bought.
    RectTransform receipt;
    CanvasGroup receiptGroup;
    RawImage receiptIcon;
    TMP_Text receiptTitle, receiptItem, receiptCost;
    float receiptT = -1f;
    int lastCoins = -1;
    float shopShownCoins = -1f;

    readonly List<(RectTransform root, TMP_Text title, TMP_Text detail, Image bg)> tags =
        new List<(RectTransform, TMP_Text, TMP_Text, Image)>();
    readonly List<(Vector3 world, string title, string detail)> tagRequests = new List<(Vector3, string, string)>();

    static readonly Regex KeyLine = new Regex(@"^(\S{1,10})\s{2,}(.+)$");
    static readonly Regex Cost = new Regex(@"^(\d+)\s+(wood|coins?)", RegexOptions.IgnoreCase);

    // ---------------------------------------------------------------- requests

    /// <summary>Shows the shop panel this frame. Lines look like "1  Label   price".</summary>
    public void ShowShop(string title, string status, IList<string> lines, IReadOnlyList<Texture2D> icons = null)
    {
        shopAskedFrame = Time.frameCount;
        shopTitleWanted = title;
        shopStatusWanted = status;
        shopIconsWanted = icons;
        shopLinesWanted.Clear();
        if (lines != null)
            shopLinesWanted.AddRange(lines);
    }

    /// <summary>Shows a floating label over a world position this frame.</summary>
    public void ShowWorldTag(Vector3 world, string title, string detail)
    {
        tagRequests.Add((world, title, detail));
    }

    // ---------------------------------------------------------------- build

    void BuildShop()
    {
        GameObject groupGo = new GameObject("Shop", typeof(RectTransform), typeof(CanvasGroup));
        groupGo.transform.SetParent(canvas.transform, false);
        shopGroupRect = groupGo.GetComponent<RectTransform>();
        Place(shopGroupRect, new Vector2(0.5f, 0.5f), new Vector2(0f, -20f), new Vector2(560f, 200f), new Vector2(0.5f, 0.5f));
        shopGroup = groupGo.GetComponent<CanvasGroup>();
        shopGroup.alpha = 0f;
        shopGroup.blocksRaycasts = false;

        // Drop shadow, then the card.
        Image shadow = Img(shopGroupRect, "Shadow", roundSprite, new Color(0f, 0f, 0f, 0.45f), 18f);
        Stretch(shadow.rectTransform);
        shadow.rectTransform.offsetMin = new Vector2(-6f, -10f);
        shadow.rectTransform.offsetMax = new Vector2(6f, 2f);
        shopPanel = Img(shopGroupRect, "Card", roundSprite, new Color(0.055f, 0.06f, 0.07f, 0.94f), 16f).rectTransform;
        Stretch(shopPanel);

        // Header band in the shop's colour, with a soft glow under it.
        shopBand = Img(shopPanel, "Band", roundSprite, new Color(0.6f, 0.3f, 0.2f, 1f), 16f);
        RectTransform band = shopBand.rectTransform;
        band.anchorMin = new Vector2(0f, 1f);
        band.anchorMax = new Vector2(1f, 1f);
        band.pivot = new Vector2(0.5f, 1f);
        band.sizeDelta = new Vector2(0f, 6f);
        band.anchoredPosition = Vector2.zero;
        shopBandGlow = Img(shopPanel, "BandGlow", roundSprite, new Color(0.6f, 0.3f, 0.2f, 0.12f), 16f);
        RectTransform glow = shopBandGlow.rectTransform;
        glow.anchorMin = new Vector2(0f, 1f);
        glow.anchorMax = new Vector2(1f, 1f);
        glow.pivot = new Vector2(0.5f, 1f);
        glow.sizeDelta = new Vector2(0f, ShopHeader - 8f);
        glow.anchoredPosition = Vector2.zero;

        shopTitle = Text(shopPanel, "", 26f, TextMain, TextAlignmentOptions.MidlineLeft, true);
        shopTitle.characterSpacing = 10f;
        Place(shopTitle.rectTransform, new Vector2(0f, 1f), new Vector2(24f, -20f), new Vector2(420f, 32f), new Vector2(0f, 1f));
        shopStatus = Text(shopPanel, "", 12.5f, TextDim, TextAlignmentOptions.MidlineLeft, false);
        shopStatus.characterSpacing = 3f;
        shopStatus.richText = true;
        shopStatus.fontStyle = FontStyles.Italic;
        Place(shopStatus.rectTransform, new Vector2(0f, 1f), new Vector2(26f, -56f), new Vector2(460f, 18f), new Vector2(0f, 1f));

        // Purse: coin disc + amount, and wood under it.
        coinDot = Img(shopPanel, "Coin", discSprite != null ? discSprite : roundSprite, Gold, 0f);
        Place(coinDot.rectTransform, new Vector2(1f, 1f), new Vector2(-150f, -24f), new Vector2(18f, 18f), new Vector2(0f, 1f));
        shopCoins = Text(shopPanel, "", 20f, Gold, TextAlignmentOptions.MidlineRight, true);
        Place(shopCoins.rectTransform, new Vector2(1f, 1f), new Vector2(-24f, -20f), new Vector2(120f, 26f), new Vector2(1f, 1f));
        shopWood = Text(shopPanel, "", 11.5f, TextDim, TextAlignmentOptions.MidlineRight, true);
        shopWood.characterSpacing = 4f;
        Place(shopWood.rectTransform, new Vector2(1f, 1f), new Vector2(-24f, -50f), new Vector2(160f, 16f), new Vector2(1f, 1f));

        Image rule = Img(shopPanel, "HeaderRule", null, new Color(1f, 1f, 1f, 0.07f));
        RectTransform rr = rule.rectTransform;
        rr.anchorMin = new Vector2(0f, 1f);
        rr.anchorMax = new Vector2(1f, 1f);
        rr.pivot = new Vector2(0.5f, 1f);
        rr.sizeDelta = new Vector2(-40f, 1f);
        rr.anchoredPosition = new Vector2(0f, -ShopHeader + 10f);

        for (int i = 0; i < ShopRows; i++)
            shopRows.Add(MakeShopRow(i));

        shopFooter = Text(shopPanel, "PRESS THE KEY TO BUY   \u00b7   WALK AWAY TO LEAVE", 10.5f, new Color(1f, 1f, 1f, 0.38f), TextAlignmentOptions.Center, true);
        shopFooter.characterSpacing = 5f;
        RectTransform fr = shopFooter.rectTransform;
        fr.anchorMin = new Vector2(0f, 0f);
        fr.anchorMax = new Vector2(1f, 0f);
        fr.pivot = new Vector2(0.5f, 0f);
        fr.sizeDelta = new Vector2(0f, 20f);
        fr.anchoredPosition = new Vector2(0f, 10f);

        BuildReceipt();

        for (int i = 0; i < WorldTags; i++)
        {
            Image bg = Img(canvas.transform, "WorldTag" + i, roundSprite, PanelColor, 8f);
            RectTransform root = bg.rectTransform;
            Place(root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(220f, 42f), new Vector2(0.5f, 0f));
            TMP_Text title = Text(root, "", 12f, Gold, TextAlignmentOptions.Center, true);
            title.characterSpacing = 4f;
            Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -5f), new Vector2(240f, 16f), new Vector2(0.5f, 1f));
            TMP_Text detail = Text(root, "", 11f, TextDim, TextAlignmentOptions.Center, false);
            Place(detail.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 5f), new Vector2(240f, 16f), new Vector2(0.5f, 0f));
            root.gameObject.SetActive(false);
            tags.Add((root, title, detail, bg));
        }
    }

    ShopRow MakeShopRow(int i)
    {
        var r = new ShopRow();
        r.bg = Img(shopPanel, "Item" + i, roundSprite, new Color(1f, 1f, 1f, 0.045f), 10f);
        r.root = r.bg.rectTransform;
        r.root.anchorMin = r.root.anchorMax = new Vector2(0f, 1f);
        r.root.pivot = new Vector2(0f, 1f);
        r.flash = Img(r.root, "Flash", roundSprite, new Color(0.96f, 0.77f, 0.4f, 0f), 10f);
        Stretch(r.flash.rectTransform);

        r.cap = Img(r.root, "Key", roundSprite, new Color(0.96f, 0.77f, 0.4f, 0.16f), 6f);
        Place(r.cap.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(28f, 28f), new Vector2(0f, 0.5f));
        r.key = Text(r.cap.rectTransform, "", 13f, Gold, TextAlignmentOptions.Center, true);
        Stretch(r.key.rectTransform);

        r.iconTile = Img(r.root, "IconTile", roundSprite, new Color(0f, 0f, 0f, 0.35f), 8f);
        Place(r.iconTile.rectTransform, new Vector2(0f, 0.5f), new Vector2(46f, 0f), new Vector2(40f, 40f), new Vector2(0f, 0.5f));
        r.picture = new GameObject("Picture", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        r.picture.transform.SetParent(r.iconTile.rectTransform, false);
        r.picture.raycastTarget = false;
        Stretch(r.picture.rectTransform);
        r.picture.rectTransform.offsetMin = new Vector2(3f, 3f);
        r.picture.rectTransform.offsetMax = new Vector2(-3f, -3f);

        r.label = Text(r.root, "", 14.5f, TextMain, TextAlignmentOptions.BottomLeft, true);
        r.label.overflowMode = TextOverflowModes.Ellipsis;
        r.label.richText = true;
        r.detail = Text(r.root, "", 11f, TextDim, TextAlignmentOptions.TopLeft, false);
        r.detail.overflowMode = TextOverflowModes.Ellipsis;

        r.pill = Img(r.root, "Price", roundSprite, new Color(0.96f, 0.77f, 0.4f, 0.18f), 12f);
        Place(r.pill.rectTransform, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(96f, 26f), new Vector2(1f, 0.5f));
        r.price = Text(r.pill.rectTransform, "", 11.5f, Gold, TextAlignmentOptions.Center, true);
        r.price.characterSpacing = 2f;
        Stretch(r.price.rectTransform);
        r.root.gameObject.SetActive(false);
        return r;
    }

    void BuildReceipt()
    {
        GameObject go = new GameObject("PurchaseReceipt", typeof(RectTransform), typeof(CanvasGroup));
        go.transform.SetParent(canvas.transform, false);
        receipt = go.GetComponent<RectTransform>();
        Place(receipt, new Vector2(0.5f, 1f), new Vector2(0f, -150f), new Vector2(380f, 74f), new Vector2(0.5f, 1f));
        receiptGroup = go.GetComponent<CanvasGroup>();
        receiptGroup.alpha = 0f;
        receiptGroup.blocksRaycasts = false;

        Image bg = Img(receipt, "Card", roundSprite, new Color(0.055f, 0.06f, 0.07f, 0.95f), 14f);
        Stretch(bg.rectTransform);
        Image edge = Img(receipt, "Edge", roundSprite, Gold, 14f);
        RectTransform er = edge.rectTransform;
        er.anchorMin = new Vector2(0f, 0f);
        er.anchorMax = new Vector2(0f, 1f);
        er.pivot = new Vector2(0f, 0.5f);
        er.sizeDelta = new Vector2(5f, -16f);
        er.anchoredPosition = new Vector2(8f, 0f);

        Image tile = Img(receipt, "IconTile", roundSprite, new Color(0f, 0f, 0f, 0.4f), 10f);
        Place(tile.rectTransform, new Vector2(0f, 0.5f), new Vector2(22f, 0f), new Vector2(52f, 52f), new Vector2(0f, 0.5f));
        receiptIcon = new GameObject("Icon", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        receiptIcon.transform.SetParent(tile.rectTransform, false);
        Stretch(receiptIcon.rectTransform);
        receiptIcon.rectTransform.offsetMin = new Vector2(4f, 4f);
        receiptIcon.rectTransform.offsetMax = new Vector2(-4f, -4f);

        receiptTitle = Text(receipt, "PURCHASED", 11f, Gold, TextAlignmentOptions.TopLeft, true);
        receiptTitle.characterSpacing = 6f;
        Place(receiptTitle.rectTransform, new Vector2(0f, 1f), new Vector2(88f, -14f), new Vector2(200f, 16f), new Vector2(0f, 1f));
        receiptItem = Text(receipt, "", 17f, TextMain, TextAlignmentOptions.TopLeft, true);
        receiptItem.overflowMode = TextOverflowModes.Ellipsis;
        Place(receiptItem.rectTransform, new Vector2(0f, 1f), new Vector2(88f, -32f), new Vector2(190f, 24f), new Vector2(0f, 1f));
        receiptCost = Text(receipt, "", 18f, WarnColor, TextAlignmentOptions.MidlineRight, true);
        Place(receiptCost.rectTransform, new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(110f, 26f), new Vector2(1f, 0.5f));
    }

    void ShowReceipt(string item, Texture2D icon, int spent)
    {
        receiptT = 0f;
        receiptItem.text = item;
        receiptIcon.texture = icon;
        receiptIcon.enabled = icon != null;
        receiptTitle.text = spent > 0 ? "PURCHASED" : spent < 0 ? "SOLD" : "ACQUIRED";
        receiptCost.text = spent > 0 ? "-" + spent : spent < 0 ? "+" + (-spent) : "FREE";
        receiptCost.color = spent > 0 ? WarnColor : new Color(0.62f, 0.95f, 0.66f);
        GameAudio.Purchase();
    }

    void AnimateReceipt(float dt)
    {
        if (receiptGroup == null) return;
        if (receiptT < 0f) { receiptGroup.alpha = 0f; return; }
        receiptT += dt;
        float a = Mathf.Clamp01(receiptT / 0.18f) * Mathf.Clamp01((2.6f - receiptT) / 0.4f);
        receiptGroup.alpha = a;
        float slide = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(receiptT / 0.25f));
        receipt.anchoredPosition = new Vector2(0f, -150f + slide * 30f);
        if (receiptT > 2.6f) receiptT = -1f;
    }

    static Color ShopAccent(string title)
    {
        string t = (title ?? "").ToUpperInvariant();
        if (t.Contains("GUN")) return new Color(0.78f, 0.32f, 0.22f);
        if (t.Contains("TANNER")) return new Color(0.86f, 0.6f, 0.26f);
        if (t.Contains("MEAT") || t.Contains("BUTCH")) return new Color(0.75f, 0.2f, 0.22f);
        if (t.Contains("CLOTH")) return new Color(0.3f, 0.48f, 0.82f);
        if (t.Contains("TIMBER") || t.Contains("WOOD")) return new Color(0.42f, 0.66f, 0.3f);
        if (t.Contains("TACK") || t.Contains("HORSE")) return new Color(0.62f, 0.42f, 0.24f);
        return Gold;
    }

    // ---------------------------------------------------------------- render (LateUpdate, after every caller)

    void LateUpdate()
    {
        if (!built)
        {
            tagRequests.Clear();
            return;
        }

        RenderShop(Time.unscaledDeltaTime);
        AnimateReceipt(Time.unscaledDeltaTime);
        RenderTags();
    }

    void RenderShop(float dt)
    {
        bool asked = shopAskedFrame >= Time.frameCount - 1 && !Inventory.IsOpen;
        shopOpenT = Mathf.MoveTowards(shopOpenT, asked ? 1f : 0f, dt * 6f);
        float e = Mathf.SmoothStep(0f, 1f, shopOpenT);
        shopGroup.alpha = e;
        shopGroupRect.localScale = Vector3.one * Mathf.Lerp(0.96f, 1f, e);
        if (!asked && shopOpenT <= 0f)
            return;
        if (!asked)
            return; // fading out: keep the last contents

        if (shopTitleWanted != shopTitleShown)
        {
            // A different stall: no stale flashes.
            shopTitleShown = shopTitleWanted;
            foreach (ShopRow r in shopRows) { r.last = null; r.flashT = 0f; }
        }

        Color accent = ShopAccent(shopTitleWanted);
        shopBand.color = accent;
        shopBandGlow.color = new Color(accent.r, accent.g, accent.b, 0.13f);
        shopTitle.text = shopTitleWanted ?? "";
        shopStatus.text = shopStatusWanted ?? "";
        int wood = Inventory.Instance != null ? Inventory.Instance.wood : 0;
        int coins = Inventory.Coins;
        if (shopShownCoins < 0f) shopShownCoins = coins;
        shopShownCoins = Mathf.MoveTowards(shopShownCoins, coins, Mathf.Max(30f, Mathf.Abs(coins - shopShownCoins) * 6f) * dt);
        shopCoins.text = Mathf.RoundToInt(shopShownCoins).ToString();
        int spentNow = lastCoins >= 0 && coins < lastCoins ? lastCoins - coins : 0;
        int earnedNow = lastCoins >= 0 && coins > lastCoins ? coins - lastCoins : 0;
        lastCoins = coins;
        string boughtLabel = null;
        Texture2D boughtIcon = null;
        shopWood.text = wood + " WOOD";

        // Collect the lines; two columns when there are many.
        var items = new List<(int index, string line)>();
        for (int i = 0; i < shopLinesWanted.Count && items.Count < shopRows.Count; i++)
            if (!string.IsNullOrEmpty(shopLinesWanted[i]))
                items.Add((i, shopLinesWanted[i]));
        int columns = items.Count > 7 ? 2 : 1;
        float colW = columns == 2 ? 400f : 500f;
        int perCol = Mathf.CeilToInt(items.Count / (float)columns);
        float width = 24f * 2f + colW * columns + (columns - 1) * 12f;
        float height = ShopHeader + perCol * (ShopRowH + ShopGap) + ShopFooter + 6f;
        shopGroupRect.sizeDelta = new Vector2(width, height);
        shopTitle.rectTransform.sizeDelta = new Vector2(width - 220f, 32f);
        shopStatus.rectTransform.sizeDelta = new Vector2(width - 220f, 18f);

        for (int n = 0; n < items.Count; n++)
        {
            ShopRow row = shopRows[n];
            string line = items[n].line;
            int col = n / perCol, slot = n % perCol;
            row.root.gameObject.SetActive(true);
            row.root.sizeDelta = new Vector2(colW, ShopRowH);
            row.root.anchoredPosition = new Vector2(24f + col * (colW + 12f), -ShopHeader - slot * (ShopRowH + ShopGap));

            Match m = KeyLine.Match(line);
            string key = m.Success ? m.Groups[1].Value : "";
            string rest = m.Success ? m.Groups[2].Value : line;
            string label = rest, price = "";
            int split = rest.LastIndexOf("   ", System.StringComparison.Ordinal);
            if (split > 0)
            {
                label = rest.Substring(0, split).Trim();
                price = rest.Substring(split).Trim();
            }
            // "Name \u00b7 detail" becomes a name with a detail line under it.
            string detail = "";
            int dot = label.IndexOf(" \u00b7 ", System.StringComparison.Ordinal);
            if (dot > 0)
            {
                detail = label.Substring(dot + 3).Trim();
                label = label.Substring(0, dot).Trim();
            }

            bool hasKey = key.Length > 0;
            row.bg.color = hasKey ? new Color(1f, 1f, 1f, 0.05f) : new Color(1f, 1f, 1f, 0.015f);
            row.cap.gameObject.SetActive(hasKey);
            row.key.text = key;

            Texture2D tex = shopIconsWanted != null && items[n].index < shopIconsWanted.Count
                ? shopIconsWanted[items[n].index] : ItemIcons.ShopPicture(label);
            row.picture.texture = tex;
            row.picture.color = Color.white;
            if (label.EndsWith(" backpack"))
                foreach (var finish in Inventory.PackFinishes)
                    if (label == finish.name + " backpack") row.picture.color = finish.tint;
            if (detail.Length > 0 && label.EndsWith("skin"))
                for (int skin = 1; skin < GunSkins.Count; skin++)
                    if (label.StartsWith(GunSkins.Name(skin))) row.picture.color = GunSkins.Tint(skin);
            bool hasIcon = tex != null;
            row.iconTile.gameObject.SetActive(hasIcon);

            float x = hasKey ? 46f : 14f;
            if (hasIcon) { row.iconTile.rectTransform.anchoredPosition = new Vector2(x, 0f); x += 50f; }
            float textW = colW - x - (price.Length > 0 ? 118f : 16f);
            bool twoLines = detail.Length > 0;
            Place(row.label.rectTransform, new Vector2(0f, 0.5f), new Vector2(x, twoLines ? 1f : -9f), new Vector2(textW, 20f), new Vector2(0f, 0f));
            row.label.alignment = twoLines ? TextAlignmentOptions.BottomLeft : TextAlignmentOptions.MidlineLeft;
            if (!twoLines) Place(row.label.rectTransform, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(textW, 22f), new Vector2(0f, 0.5f));
            Place(row.detail.rectTransform, new Vector2(0f, 0.5f), new Vector2(x, -1f), new Vector2(textW, 16f), new Vector2(0f, 1f));
            row.label.text = label;
            row.label.color = hasKey ? TextMain : TextDim;
            row.label.fontStyle = hasKey ? FontStyles.Bold : FontStyles.Italic;
            row.detail.text = detail;

            // Price pill, coloured by state.
            string up = price.ToUpperInvariant();
            Match cost = Cost.Match(price);
            int have = cost.Success && cost.Groups[2].Value.StartsWith("c", System.StringComparison.OrdinalIgnoreCase) ? coins : wood;
            int need = cost.Success ? int.Parse(cost.Groups[1].Value) : 0;
            Color pill, ink;
            string shown = up;
            if (price.Length == 0) { pill = Color.clear; ink = Color.clear; }
            else if (up.StartsWith("FREE")) { pill = new Color(0.36f, 0.75f, 0.42f, 0.22f); ink = new Color(0.62f, 0.95f, 0.66f); }
            else if (up.Contains("OWNED") || up.Contains("EQUIPPED") || up.Contains("WORN") || up.Contains("FITTED"))
            { pill = new Color(0.75f, 0.8f, 0.86f, 0.16f); ink = new Color(0.85f, 0.9f, 0.95f); }
            else if (cost.Success && need > have)
            { pill = new Color(1f, 0.35f, 0.3f, 0.18f); ink = WarnColor; shown = "NEED " + (need - have); }
            else if (up.StartsWith("+")) { pill = new Color(0.36f, 0.75f, 0.42f, 0.2f); ink = new Color(0.62f, 0.95f, 0.66f); }
            else { pill = new Color(0.96f, 0.77f, 0.4f, 0.18f); ink = Gold; }
            row.pill.gameObject.SetActive(price.Length > 0);
            row.pill.color = pill;
            row.price.text = shown;
            row.price.color = ink;
            row.pill.rectTransform.sizeDelta = new Vector2(Mathf.Clamp(row.price.preferredWidth + 22f, 70f, 160f), 26f);

            // A row whose price or label just changed was probably just bought: flash it gold.
            string signature = label + "|" + up;
            if (row.last != null && row.last != signature)
            {
                row.flashT = 1f;
                if (boughtLabel == null && !up.StartsWith("+")) { boughtLabel = label; boughtIcon = tex; }
            }
            row.last = signature;
            row.flashT = Mathf.MoveTowards(row.flashT, 0f, dt * 1.6f);
            row.flash.color = new Color(0.96f, 0.77f, 0.4f, row.flashT * 0.35f);
        }

        for (int i = items.Count; i < shopRows.Count; i++)
        {
            if (shopRows[i].root.gameObject.activeSelf)
                shopRows[i].root.gameObject.SetActive(false);
            shopRows[i].last = null;
        }

        // A purchase: coins dropped, or an offer turned into OWNED / EQUIPPED.
        if (earnedNow > 0)
            ShowReceipt(boughtLabel ?? "Sale", boughtIcon, -earnedNow);
        else if (spentNow > 0 || boughtLabel != null)
            ShowReceipt(boughtLabel ?? "Supplies", boughtIcon, spentNow);
    }

    void RenderTags()
    {
        bool show = !Inventory.IsOpen && cam != null && rootGroup.alpha > 0.01f;
        int used = 0;
        if (show)
        {
            RectTransform canvasRect = canvas.GetComponent<RectTransform>();
            for (int i = 0; i < tagRequests.Count && used < tags.Count; i++)
            {
                Vector3 screen = cam.WorldToScreenPoint(tagRequests[i].world);
                if (screen.z <= 0.3f)
                    continue;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screen, null, out Vector2 local))
                    continue;

                var tag = tags[used++];
                tag.root.gameObject.SetActive(true);
                tag.root.anchoredPosition = local;
                tag.title.text = tagRequests[i].title ?? "";
                tag.detail.text = tagRequests[i].detail ?? "";
                bool twoLines = !string.IsNullOrEmpty(tagRequests[i].detail);
                float w = Mathf.Max(tag.title.preferredWidth, twoLines ? tag.detail.preferredWidth : 0f) + 28f;
                tag.root.sizeDelta = new Vector2(Mathf.Clamp(w, 90f, 320f), twoLines ? 42f : 26f);
                tag.title.rectTransform.anchoredPosition = new Vector2(0f, twoLines ? -5f : -5f);
            }
        }

        for (int i = used; i < tags.Count; i++)
        {
            if (tags[i].root.gameObject.activeSelf)
                tags[i].root.gameObject.SetActive(false);
        }

        tagRequests.Clear();
    }
}
