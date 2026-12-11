using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>
    /// A physical-feeling button: while held, its face sinks into the ledge beneath it (the CSS
    /// "active:translate-y-[3px]" of the original). Disabled = faded and unclickable.
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    public class PressButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler, IPointerClickHandler
    {
        public Action OnClick;
        public RectTransform Face;
        public float PressDepth = 3f;
        public float DisabledAlpha = 0.4f;

        private CanvasGroup _group;
        private bool _interactable = true;
        private bool _pressed;
        private Vector2 _faceRest;
        private bool _restKnown;

        public bool Interactable
        {
            get { return _interactable; }
            set
            {
                if (_interactable == value && _group != null) return;
                _interactable = value;
                EnsureGroup();
                _group.alpha = value ? 1f : DisabledAlpha;
                _group.blocksRaycasts = value;
                if (!value) Release();
            }
        }

        private void Awake() { EnsureGroup(); }

        private void EnsureGroup()
        {
            if (_group == null) _group = GetComponent<CanvasGroup>();
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (!_interactable || e.button != PointerEventData.InputButton.Left || Face == null) return;
            if (!_restKnown) { _faceRest = Face.anchoredPosition; _restKnown = true; }
            _pressed = true;
            Face.anchoredPosition = _faceRest + new Vector2(0, -PressDepth);
        }

        public void OnPointerUp(PointerEventData e) { Release(); }

        public void OnPointerExit(PointerEventData e) { Release(); }

        public void OnPointerClick(PointerEventData e)
        {
            if (!_interactable || e.button != PointerEventData.InputButton.Left) return;
            if (OnClick != null) OnClick();
        }

        private void Release()
        {
            if (!_pressed || Face == null) return;
            _pressed = false;
            Face.anchoredPosition = _faceRest;
        }
    }

    /// <summary>
    /// Builds the game's glossy 3D buttons: soft drop shadow, a darker ledge under the face, a
    /// gradient face with a border, and a blurred white highlight across its top.
    /// </summary>
    public static class BevelButtonFactory
    {
        public class Bevel
        {
            public PressButton Button;
            public RectTransform Root, Content;
            public Image Face, Ledge;
            public Sprite FaceNormal, FaceActive;
            public Color LedgeNormal, LedgeActive;

            public void SetActive(bool active)
            {
                Face.sprite = active && FaceActive != null ? FaceActive : FaceNormal;
                Ledge.color = active ? LedgeActive : LedgeNormal;
            }
        }

        public static Bevel Create(string name, Transform parent, float x, float y, float w, float h, float radius,
            Sprite face, Sprite faceActive, Color ledge, Color ledgeActive, float ledgeDepth, float shadowDrop, float shadowBlur,
            float highlightHeightFrac, float highlightAlpha)
        {
            var b = new Bevel { FaceNormal = face, FaceActive = faceActive, LedgeNormal = ledge, LedgeActive = ledgeActive };
            b.Root = Ui.Rect(name, parent).Place(x, y, w, h);
            b.Root.gameObject.AddComponent<CanvasGroup>();
            b.Button = b.Root.gameObject.AddComponent<PressButton>();

            float pad = ProcSprites.SoftPad(shadowBlur / 2);
            Ui.Image("Shadow", b.Root, ProcSprites.SoftRect(radius, shadowBlur / 2), new Color(0, 0, 0, 0.5f))
              .rectTransform.Place(-pad, shadowDrop - pad, w + pad * 2, h + pad * 2);

            b.Ledge = Ui.Image("Ledge", b.Root, ProcSprites.RoundedBox(radius, Color.white, Color.clear, 0), ledge);
            b.Ledge.rectTransform.Place(0, ledgeDepth, w, h);

            b.Face = Ui.Image("Face", b.Root, face, Color.white, true);
            b.Face.rectTransform.Place(0, 0, w, h);
            b.Button.Face = b.Face.rectTransform;

            float hp = ProcSprites.SoftPad(1);
            Ui.Image("Highlight", b.Face.transform, ProcSprites.SoftRect(radius * 0.6f, 1f), new Color(1, 1, 1, highlightAlpha))
              .rectTransform.Place(w * 0.14f - hp, h * 0.08f - hp, w * 0.72f + hp * 2, h * highlightHeightFrac + hp * 2);

            b.Content = Ui.Rect("Content", b.Face.transform).Stretch();
            return b;
        }
    }
}
