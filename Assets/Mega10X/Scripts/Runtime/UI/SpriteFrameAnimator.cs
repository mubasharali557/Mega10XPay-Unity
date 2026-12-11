using UnityEngine;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>
    /// Plays a sprite sequence on a UI Image — used by the LobbyCard prefab for the 16-frame
    /// "mainCardSprite" animation (the game's lobby thumbnail; the in-game screen doesn't use it).
    /// </summary>
    [RequireComponent(typeof(Image))]
    public class SpriteFrameAnimator : MonoBehaviour
    {
        public Sprite[] Frames;
        [Tooltip("Seconds for one full loop (the source SVG animation loops every 1.85s).")]
        public float LoopSeconds = 1.85f;

        private Image _image;
        private int _shown = -1;

        private void Awake() { _image = GetComponent<Image>(); }

        private void Update()
        {
            if (Frames == null || Frames.Length == 0 || LoopSeconds <= 0) return;
            int frame = (int)((Time.unscaledTime % LoopSeconds) / LoopSeconds * Frames.Length) % Frames.Length;
            if (frame == _shown) return;
            _shown = frame;
            _image.sprite = Frames[frame];
        }
    }
}
