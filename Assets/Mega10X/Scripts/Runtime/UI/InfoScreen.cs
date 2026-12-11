using System;
using System.Collections.Generic;
using System.Linq;
using Mega10X.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>
    /// The rules popup (port of InfoScreen.tsx + shared GameInfoPopup): three tabs — Paytable (every
    /// paying combination at the current bet, from the live RTP config), Payline, Controls.
    /// </summary>
    public class InfoScreen : MonoBehaviour
    {
        private static readonly Color Accent = Ui.Hex(0xfbbf24);
        private static readonly Color Gold = Ui.Hex(0xfcd34d);
        private const string MoneyTag = "#fcd34d";
        private const string AccentTag = "#fde68a";

        private struct Row
        {
            public TierKey Key;
            public string Name;
            public Sym[] Icons;
            public Row(TierKey key, string name, params Sym[] icons) { Key = key; Name = name; Icons = icons; }
        }

        /// <summary>Every paying combination, each tied to the live RTP tier that pays it.</summary>
        private static readonly Row[] Rows =
        {
            new Row(TierKey.tenX, "3 × 10X Pay", Sym.TEN_X, Sym.TEN_X, Sym.TEN_X),
            new Row(TierKey.threeX, "3 × 3X Pay", Sym.THREE_X, Sym.THREE_X, Sym.THREE_X),
            new Row(TierKey.cherry, "3 Cherries", Sym.CHERRY, Sym.CHERRY, Sym.CHERRY),
            new Row(TierKey.seven, "3 Sevens", Sym.SEVEN, Sym.SEVEN, Sym.SEVEN),
            new Row(TierKey.sevenBar, "3 Seven Bars", Sym.SEVEN_BAR, Sym.SEVEN_BAR, Sym.SEVEN_BAR),
            new Row(TierKey.oneCherry, "1 Cherry on the line", Sym.CHERRY),
            new Row(TierKey.tripleBar, "3 Triple Bars", Sym.TRIPLE_BAR, Sym.TRIPLE_BAR, Sym.TRIPLE_BAR),
            new Row(TierKey.any3SevenSevenBar, "Any 3 Sevens / Seven Bars", Sym.SEVEN, Sym.SEVEN_BAR, Sym.SEVEN),
            new Row(TierKey.doubleBar, "3 Double Bars", Sym.DOUBLE_BAR, Sym.DOUBLE_BAR, Sym.DOUBLE_BAR),
            new Row(TierKey.any3BarFamilyMix, "Any 3 Bars (mixed)", Sym.SINGLE_BAR, Sym.DOUBLE_BAR, Sym.TRIPLE_BAR),
            new Row(TierKey.singleBar, "3 Single Bars", Sym.SINGLE_BAR, Sym.SINGLE_BAR, Sym.SINGLE_BAR),
            new Row(TierKey.any3SingleBarSevenBar, "Any 3 Single Bars / Seven Bars", Sym.SINGLE_BAR, Sym.SEVEN_BAR, Sym.SINGLE_BAR),
            new Row(TierKey.twoCherry, "2 Cherries on the line", Sym.CHERRY, Sym.CHERRY),
            new Row(TierKey.anyWild, "10X Pay / 3X Pay on the line", Sym.TEN_X, Sym.THREE_X),
        };

        private Dictionary<Sym, Sprite> _symbols;
        private RtpConfig _config;
        private double _bet;
        private Action _onClose;
        private float _panelWidth;
        private readonly List<Image> _tabBacks = new List<Image>();
        private readonly List<Text> _tabLabels = new List<Text>();
        private RectTransform _content;
        private Text _title;
        private ScrollRect _scroll;

        public static InfoScreen Create(RectTransform overlayParent, Dictionary<Sym, Sprite> symbols, RtpConfig config, double bet, Action onClose)
        {
            var root = Ui.Rect("InfoScreen", overlayParent).Stretch();
            var info = root.gameObject.AddComponent<InfoScreen>();
            info._symbols = symbols;
            info._config = config;
            info._bet = bet;
            info._onClose = onClose;
            info.Build(root, overlayParent.rect.size);
            return info;
        }

        private double Payout(TierKey key) { return _config.Payout(key); }

        private void Build(RectTransform root, Vector2 screen)
        {
            // Dimmed backdrop: a click outside the panel closes it.
            var dim = Ui.Image("Dim", root, ProcSprites.White, new Color(0, 0, 0, 0.7f), true);
            dim.rectTransform.Stretch();
            var dimBtn = dim.gameObject.AddComponent<CanvasGroup>();
            dimBtn.blocksRaycasts = true;
            var closer = dim.gameObject.AddComponent<PressButton>();
            closer.Face = dim.rectTransform;
            closer.PressDepth = 0;
            closer.OnClick = Close;

            _panelWidth = Mathf.Min(896f, screen.x - 32f);
            float panelHeight = Mathf.Min(660f, screen.y * 0.92f);
            var panel = Ui.Rect("Panel", root);
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(_panelWidth, panelHeight);
            panel.anchoredPosition = Vector2.zero;

            Ui.Image("Shadow", panel, ProcSprites.SoftRect(16, 14), new Color(0, 0, 0, 0.6f)).rectTransform.Stretch(-42, -42, -42, -50);
            Ui.Image("Border", panel, ProcSprites.RoundedBox(16, Accent, Color.clear, 0), Color.white, true).rectTransform.Stretch();
            Ui.Image("Background", panel, ProcSprites.RadialPanel(_panelWidth - 4, panelHeight - 4, 14, new Vector2(0.5f, 0f),
                Ui.Hex(0x5b1446), Ui.Hex(0x260a1f), Ui.Hex(0x0b0409), 1.0f), Color.white, true).rectTransform.Stretch(2, 2, 2, 2);

            // Header: tabs + close
            const float headerH = 56f, footerH = 64f;
            var header = Ui.Rect("Header", panel);
            header.anchorMin = new Vector2(0, 1); header.anchorMax = new Vector2(1, 1); header.pivot = new Vector2(0.5f, 1);
            header.sizeDelta = new Vector2(0, headerH); header.anchoredPosition = Vector2.zero;
            string[] tabs = { "Paytable", "Payline", "Controls" };
            float x = 16;
            for (int i = 0; i < tabs.Length; i++)
            {
                int index = i;
                float w = 30 + tabs[i].Length * 9.5f;
                var tab = Ui.Rect("Tab" + i, header).Place(x, 12, w, 32);
                tab.gameObject.AddComponent<CanvasGroup>();
                var back = Ui.Image("Back", tab, ProcSprites.RoundedBox(8, Color.white, Color.clear, 0), Color.clear, true);
                back.rectTransform.Stretch();
                var btn = tab.gameObject.AddComponent<PressButton>();
                btn.Face = back.rectTransform;
                btn.PressDepth = 0;
                btn.OnClick = () => ShowStep(index);
                var label = Ui.Text("Label", tab, tabs[i], 15, Color.white);
                label.rectTransform.Stretch();
                _tabBacks.Add(back);
                _tabLabels.Add(label);
                x += w + 8;
            }
            var close = Ui.Rect("Close", header).Place(_panelWidth - 16 - 40, 8, 40, 40);
            close.gameObject.AddComponent<CanvasGroup>();
            var closeBack = Ui.Image("Back", close, ProcSprites.RoundedBox(8, Color.white, Color.clear, 0), new Color(1, 1, 1, 0), true);
            closeBack.rectTransform.Stretch();
            var closeBtn = close.gameObject.AddComponent<PressButton>();
            closeBtn.Face = closeBack.rectTransform;
            closeBtn.PressDepth = 0;
            closeBtn.OnClick = Close;
            close.gameObject.AddComponent<HoverTint>().Target = closeBack;
            Ui.Text("X", close, "×", 30, new Color(1, 1, 1, 0.8f)).rectTransform.Stretch();
            Divider(panel, -headerH);

            // Scrolling body
            var viewport = Ui.Rect("Viewport", panel).Stretch(0, headerH + 1, 0, footerH + 1);
            viewport.gameObject.AddComponent<RectMask2D>();
            Ui.Image("Hit", viewport, ProcSprites.White, Color.clear, true).rectTransform.Stretch();
            _content = Ui.Rect("Content", viewport);
            _content.anchorMin = new Vector2(0, 1); _content.anchorMax = new Vector2(1, 1); _content.pivot = new Vector2(0.5f, 1);
            _content.anchoredPosition = Vector2.zero; _content.sizeDelta = Vector2.zero;
            var vlg = _content.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(24, 24, 20, 24);
            vlg.spacing = 14;
            vlg.childControlWidth = true; vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
            _content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _scroll = viewport.gameObject.AddComponent<ScrollRect>();
            _scroll.viewport = viewport;
            _scroll.content = _content;
            _scroll.horizontal = false;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 30;

            // Footer: OK
            Divider(panel, -(panelHeight - footerH));
            var ok = BevelButtonFactory.Create("OK", panel, _panelWidth / 2 - 70, panelHeight - footerH + 10, 140, 42, 12,
                ProcSprites.GradientPanel(140, 42, 12, Ui.Hex(0xbef264), Ui.Hex(0x22c55e), Ui.Hex(0x15803d), Ui.Hex(0x052e16), 1), null,
                Ui.Hex(0x052e16), Ui.Hex(0x052e16), 4, 6, 10, 0.32f, 0.45f);
            Ui.Text("Label", ok.Content, "OK", 20, Color.white).rectTransform.Stretch();
            ok.Button.OnClick = Close;

            ShowStep(0);
        }

        private static void Divider(RectTransform panel, float y)
        {
            var d = Ui.Image("Divider", panel, ProcSprites.White, new Color(1, 1, 1, 0.1f));
            d.rectTransform.anchorMin = new Vector2(0, 1); d.rectTransform.anchorMax = new Vector2(1, 1);
            d.rectTransform.pivot = new Vector2(0.5f, 1);
            d.rectTransform.sizeDelta = new Vector2(-4, 1);
            d.rectTransform.anchoredPosition = new Vector2(0, y);
        }

        public void Close()
        {
            if (_onClose != null) _onClose();
            Destroy(gameObject);
        }

        public void ShowStep(int index)
        {
            for (int i = 0; i < _tabBacks.Count; i++)
            {
                bool active = i == index;
                _tabBacks[i].color = active ? Accent : Color.clear;
                _tabLabels[i].color = active ? Color.black : new Color(1, 1, 1, 0.7f);
            }
            for (int i = _content.childCount - 1; i >= 0; i--)
            {
                var child = _content.GetChild(i);
                child.SetParent(null, false); // out of the layout now; destroyed at end of frame
                Destroy(child.gameObject);
            }

            string[] titles = { "PAYTABLE", "THE PAYLINE", "HOW TO PLAY" };
            _title = Ui.Text("Title", _content, titles[index], 30, Gold);
            Ui.Layout(_title, -1, 44);

            if (index == 0) BuildPaytable();
            else if (index == 1) BuildPayline();
            else BuildControls();
            _scroll.verticalNormalizedPosition = 1;
        }

        private string Money(double v) { return "<b><color=" + MoneyTag + ">" + Ui.Money(v) + "</color></b>"; }

        private string Accented(string s) { return "<b><color=" + AccentTag + ">" + s + "</color></b>"; }

        private Text Paragraph(Transform parent, string rich, int size = 16)
        {
            var t = Ui.WrappingText("Text", parent, rich, size, new Color(1, 1, 1, 0.85f));
            return t;
        }

        private RectTransform Card(Transform parent, string name)
        {
            var card = Ui.Rect(name, parent);
            Ui.Image("Back", card, ProcSprites.RoundedBox(12, new Color(1, 1, 1, 0.06f), new Color(1, 1, 1, 0.1f), 1), Color.white).rectTransform.Stretch();
            return card;
        }

        private void BuildPaytable()
        {
            Paragraph(_content, "Every combination below pays when it lands on the payline. Amounts are shown for your current bet of " + Money(_bet) + ".");

            // A lone 10X / 3X pays its multiplier, so it's ranked (and shown) at its 10X value.
            Func<TierKey, double> rank = k => Payout(k) * (k == TierKey.anyWild ? 10 : 1);
            var rows = Rows.Where(r => Payout(r.Key) > 0).OrderByDescending(r => rank(r.Key)).ToList();

            var gridRt = Ui.Rect("Grid", _content);
            var grid = gridRt.gameObject.AddComponent<GridLayoutGroup>();
            int columns = _panelWidth >= 700 ? 2 : 1;
            float inner = _panelWidth - 48;
            grid.cellSize = new Vector2((inner - (columns - 1) * 12) / columns, 72);
            grid.spacing = new Vector2(12, 12);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = columns;

            foreach (var r in rows)
            {
                var card = Card(gridRt, r.Key.ToString());
                double mult = Payout(r.Key);
                float iconsW = columns == 2 ? 156 : 100;
                for (int i = 0; i < r.Icons.Length; i++)
                {
                    var icon = Ui.Image("Icon" + i, card, _symbols[r.Icons[i]], Color.white);
                    icon.preserveAspect = true;
                    icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = new Vector2(0, 0.5f);
                    icon.rectTransform.pivot = new Vector2(0, 0.5f);
                    icon.rectTransform.sizeDelta = new Vector2(50, 50);
                    icon.rectTransform.anchoredPosition = new Vector2(12 + i * Mathf.Min(50, (iconsW - 50) / 2f), 0);
                }
                var name = Ui.Text("Name", card, r.Name, 16, Gold, TextAnchor.LowerLeft);
                name.rectTransform.Stretch(12 + iconsW + 12, 10, 10, 36);
                string amount = r.Key == TierKey.anyWild
                    ? "<color=#ffffff99>10X: " + (mult * 10) + "x = </color>" + Money(mult * 10 * _bet) + "    <color=#ffffff99>3X: " + (mult * 3) + "x = </color>" + Money(mult * 3 * _bet)
                    : "<color=#ffffff99>" + mult + "x</color> <color=#ffffff66>=</color> " + Money(mult * _bet);
                var amountText = Ui.Text("Amount", card, amount, 15, Color.white, TextAnchor.UpperLeft, FontStyle.Normal);
                amountText.rectTransform.Stretch(12 + iconsW + 12, 38, 10, 6);
            }
        }

        private void BuildPayline()
        {
            var row = Ui.Rect("Row", _content);
            var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 24;
            hlg.childControlWidth = true; hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = false;
            hlg.childAlignment = TextAnchor.UpperLeft;

            // 3×3 reel window with the middle row lit, and the payline across it.
            const float cell = 84, gap = 8, pad = 12;
            float gridSize = pad * 2 + cell * 3 + gap * 2;
            var left = Ui.Rect("Diagram", row);
            Ui.Layout(left, gridSize, gridSize + 34, -1, -1, gridSize, gridSize + 34);
            var frame = Ui.Rect("Frame", left).Place(0, 0, gridSize, gridSize);
            Ui.Image("Back", frame, ProcSprites.RoundedBox(16, new Color(0, 0, 0, 0.4f), Ui.Hex(0xfcd34d, 0.5f), 2), Color.white).rectTransform.Stretch();
            Sym[] filler = { Sym.SINGLE_BAR, Sym.SEVEN, Sym.DOUBLE_BAR, Sym.CHERRY, Sym.SEVEN_BAR, Sym.TRIPLE_BAR };
            for (int k = 0; k < 9; k++)
            {
                bool onLine = k / 3 == 1;
                float cx = pad + (k % 3) * (cell + gap), cy = pad + (k / 3) * (cell + gap);
                var c = Ui.Image("Cell" + k, frame, ProcSprites.RoundedBox(12, Color.white, onLine ? Ui.Hex(0xfcd34d) : Color.clear, onLine ? 2 : 0),
                    onLine ? Ui.Hex(0xfbbf24, 0.25f) : new Color(1, 1, 1, 0.06f));
                c.rectTransform.Place(cx, cy, cell, cell);
                var s = Ui.Image("Symbol", c.transform, _symbols[onLine ? Sym.TEN_X : filler[k % 6]], new Color(1, 1, 1, onLine ? 1 : 0.35f));
                s.preserveAspect = true;
                s.rectTransform.Stretch(9, 9, 9, 9);
            }
            var line = Ui.Image("Payline", frame, ProcSprites.HorizontalGradient(Ui.Hex(0xfde68a), Ui.Hex(0xef4444), 2.5f, 64, 5), Color.white);
            line.rectTransform.Place(4, gridSize / 2 - 2.5f, gridSize - 8, 5);
            var caption = Ui.Text("Caption", left, "1 PAYLINE — MIDDLE ROW", 14, Gold);
            caption.rectTransform.Place(0, gridSize + 8, gridSize, 22);

            string oneCherry = Payout(TierKey.oneCherry).ToString();
            string oneCherryX3 = (Payout(TierKey.oneCherry) * 3).ToString();
            string list =
                "•  Mega 10X Pay is a 3-reel game with a " + Accented("single payline") + " across the middle row.\n\n" +
                "•  Most wins need " + Accented("3 symbols") + " on the payline: 3 of a kind, or one of the mixed Bar / Seven combinations.\n\n" +
                "•  " + Accented("Cherries") + " pay even without a full match: 1 or 2 Cherries anywhere on the payline still win.\n\n" +
                "•  " + Accented("10X Pay") + " and " + Accented("3X Pay") + " are " + Accented("wild") + ": on the payline they stand in for any symbol except Cherry to complete a win, and multiply it " +
                Accented("×10") + " or " + Accented("×3") + ". Two of them multiply together (×9, ×30 or ×100) — e.g. 1 Cherry + 3X Pay pays " + oneCherry + " × 3 = " + oneCherryX3 + "x your bet.\n\n" +
                "•  Line up 3 of the same for the top prizes: " + "<b><color=" + MoneyTag + ">" + Payout(TierKey.tenX) + "x</color></b> (10X Pay) or " +
                "<b><color=" + MoneyTag + ">" + Payout(TierKey.threeX) + "x</color></b> (3X Pay) your bet.\n\n" +
                "•  Win = combination multiplier × any wild multiplier × your bet. One win is paid per spin.";
            var text = Paragraph(row, list);
            float textWidth = Mathf.Max(200, _panelWidth - 48 - gridSize - 24);
            Ui.Layout(text, textWidth, -1, 1, -1, textWidth);
        }

        private void BuildControls()
        {
            string[,] rows =
            {
                { "Spin", "Spin the reels at the current bet." },
                { "Bet − / +", "Lower or raise your bet." },
                { "Auto", "Keeps spinning until you press it again or your balance runs out." },
                { "Menu", "Opens the menu: Home (back to the lobby), Sound settings, and Info (this screen)." },
            };
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                var card = Card(_content, "Control" + i);
                Ui.Layout(card, -1, 54);
                var key = Ui.Text("Key", card, rows[i, 0], 17, Gold, TextAnchor.MiddleLeft);
                key.rectTransform.Stretch(16, 0, 0, 0);
                var desc = Ui.Text("Desc", card, rows[i, 1], 16, new Color(1, 1, 1, 0.85f), TextAnchor.MiddleLeft, FontStyle.Normal);
                desc.horizontalOverflow = HorizontalWrapMode.Wrap;
                desc.rectTransform.Stretch(16 + 112 + 16, 0, 16, 0);
            }
        }

        private void Update()
        {
            if (EscapePressed()) Close();
        }

        public static bool EscapePressed()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Escape);
#else
            return false;
#endif
        }
    }
}
