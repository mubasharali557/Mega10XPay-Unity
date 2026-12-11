using UnityEngine;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>Lightens an Image while the pointer is over it (menu items, tabs).</summary>
    public class HoverTint : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler
    {
        public Image Target;
        public float HoverAlpha = 0.1f;

        public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e) { SetAlpha(HoverAlpha); }

        public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) { SetAlpha(0); }

        private void OnDisable() { SetAlpha(0); }

        private void SetAlpha(float a)
        {
            if (Target == null) return;
            var c = Target.color;
            c.a = a;
            Target.color = c;
        }
    }
}
