using System;
using UnityEngine;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>
    /// The bottom bar's Menu pop-up: Home, Sound on/off, Info. Sits just above the Menu key.
    /// </summary>
    public class GameMenu : MonoBehaviour
    {
        private const float Width = 210f, ItemHeight = 46f, Pad = 6f;

        private Text _soundLabel;
        private SoundEngine _sound;

        public static GameMenu Create(RectTransform card, float left, float bottomFromCardBottom, SoundEngine sound, Action onHome, Action onInfo, Action onClose)
        {
            float height = Pad * 2 + ItemHeight * 3;
            var root = Ui.Rect("GameMenu", card).Place(left, SlotScene.CanvasHeight - bottomFromCardBottom - height, Width, height);
            var menu = root.gameObject.AddComponent<GameMenu>();
            menu._sound = sound;

            Ui.Image("Shadow", root, ProcSprites.SoftRect(12, 8), new Color(0, 0, 0, 0.6f)).rectTransform.Stretch(-24, -20, -24, -28);
            Ui.Image("Panel", root, ProcSprites.GradientPanel(Width, height, 12, Ui.Hex(0x3b0a2e), Ui.Hex(0x2a0821), Ui.Hex(0x1a0514), Ui.Hex(0xfbbf24), 2), Color.white, true)
              .rectTransform.Stretch();

            menu.Item(root, 0, "Home", () => { if (onClose != null) onClose(); if (onHome != null) onHome(); });
            menu._soundLabel = menu.Item(root, 1, "", () =>
            {
                sound.SetMuted(!sound.Muted);
                menu.RefreshSound();
            });
            menu.Item(root, 2, "Info", () => { if (onInfo != null) onInfo(); if (onClose != null) onClose(); });
            menu.RefreshSound();
            return menu;
        }

        private Text Item(RectTransform root, int index, string label, Action onClick)
        {
            float w = Width - Pad * 2;
            var item = Ui.Rect("Item" + index, root).Place(Pad, Pad + index * ItemHeight, w, ItemHeight);
            item.gameObject.AddComponent<CanvasGroup>();
            var hover = Ui.Image("Hover", item, ProcSprites.RoundedBox(8, Color.white, Color.clear, 0), new Color(1, 1, 1, 0), true);
            hover.rectTransform.Stretch();
            var btn = item.gameObject.AddComponent<PressButton>();
            btn.Face = hover.rectTransform;
            btn.PressDepth = 0;
            btn.OnClick = onClick;
            var hoverFx = item.gameObject.AddComponent<HoverTint>();
            hoverFx.Target = hover;
            var text = Ui.Text("Label", item, label, 20, Ui.Hex(0xfde68a), TextAnchor.MiddleLeft, FontStyle.Bold);
            text.rectTransform.Stretch(14, 0, 8, 0);
            return text;
        }

        private void RefreshSound()
        {
            _soundLabel.text = _sound.Muted ? "Sound: Off" : "Sound: On";
        }
    }
}
