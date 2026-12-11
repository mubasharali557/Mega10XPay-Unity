using UnityEngine;

namespace Mega10X
{
    /// <summary>
    /// Sound effects and music. The reel/stop/win effects are synthesized once at startup into
    /// AudioClips (same tones as the web build's Web Audio engine); background music is loaded
    /// from Resources/Mega10X/Audio/BackgroundMusic if that file is present.
    /// </summary>
    public class SoundEngine : MonoBehaviour
    {
        private const int Rate = 44100;
        private const float Master = 0.5f;
        private const string MutedPref = "mega10x-muted";
        public const string MusicResource = "Mega10X/Audio/BackgroundMusic";

        private AudioSource _sfx, _loop, _music;
        private AudioClip _reelLoop, _reelStop, _winChime;

        public bool Muted { get; private set; }

        private void Awake()
        {
            _sfx = gameObject.AddComponent<AudioSource>();
            _loop = gameObject.AddComponent<AudioSource>();
            _music = gameObject.AddComponent<AudioSource>();
            foreach (var s in new[] { _sfx, _loop, _music })
            {
                s.playOnAwake = false;
                s.spatialBlend = 0;
            }
            _loop.loop = true;
            _music.loop = true;
            _music.volume = 0.35f;

            _reelLoop = BuildReelLoop();
            _reelStop = Tone("ReelStop", 110, 0.12f, Wave.Triangle, 0.35f);
            _winChime = BuildWinChime();
            _loop.clip = _reelLoop;

            SetMuted(PlayerPrefs.GetInt(MutedPref, 0) == 1);
        }

        public void SetMuted(bool muted)
        {
            Muted = muted;
            AudioListener.volume = muted ? 0f : 1f;
            PlayerPrefs.SetInt(MutedPref, muted ? 1 : 0);
        }

        public void StartReelSpinLoop() { if (!_loop.isPlaying) _loop.Play(); }

        public void StopReelSpinLoop() { _loop.Stop(); }

        public void PlayReelStop() { _sfx.PlayOneShot(_reelStop); }

        public void PlayWinChime() { _sfx.PlayOneShot(_winChime); }

        /// <summary>Loops the background music, if the clip exists. Missing music is not an error.</summary>
        public void StartBackgroundMusic()
        {
            var clip = Resources.Load<AudioClip>(MusicResource);
            if (clip == null) return;
            _music.clip = clip;
            _music.Play();
        }

        public void StopBackgroundMusic() { _music.Stop(); }

        // --- Synthesis -----------------------------------------------------------------------------

        private enum Wave { Sine, Square, Triangle }

        private static float Sample(Wave wave, float phase)
        {
            switch (wave)
            {
                case Wave.Square: return Mathf.Sin(phase * 2 * Mathf.PI) >= 0 ? 1 : -1;
                case Wave.Triangle:
                    float f = phase - Mathf.Floor(phase);
                    return 2 * Mathf.Abs(2 * f - 1) - 1;
                default: return Mathf.Sin(phase * 2 * Mathf.PI);
            }
        }

        /// <summary>One tone mixed into buffer: 10ms attack, then an exponential fall to silence.</summary>
        private static void Mix(float[] buffer, float startSec, float freq, float duration, Wave wave, float volume)
        {
            int start = Mathf.RoundToInt(startSec * Rate);
            int count = Mathf.RoundToInt((duration + 0.02f) * Rate);
            for (int i = 0; i < count && start + i < buffer.Length; i++)
            {
                float t = i / (float)Rate;
                float gain = t < 0.01f
                    ? volume * t / 0.01f
                    : volume * Mathf.Pow(0.0001f / volume, Mathf.Clamp01((t - 0.01f) / (duration - 0.01f)));
                if (t > duration) gain = 0;
                buffer[start + i] += Sample(wave, t * freq) * gain * Master;
            }
        }

        private static AudioClip Clip(string name, float[] data)
        {
            var clip = AudioClip.Create(name, data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip Tone(string name, float freq, float duration, Wave wave, float volume)
        {
            var data = new float[Mathf.CeilToInt((duration + 0.03f) * Rate)];
            Mix(data, 0, freq, duration, wave, volume);
            return Clip(name, data);
        }

        /// <summary>The spinning-reels rattle: a quiet square blip every 70ms, 180-220 Hz.</summary>
        private static AudioClip BuildReelLoop()
        {
            const int blips = 8;
            var data = new float[Mathf.RoundToInt(blips * 0.07f * Rate)];
            var rng = new System.Random(7);
            for (int i = 0; i < blips; i++)
                Mix(data, i * 0.07f, 180 + (float)rng.NextDouble() * 40, 0.05f, Wave.Square, 0.05f);
            return Clip("ReelLoop", data);
        }

        /// <summary>C-E-G-C arpeggio.</summary>
        private static AudioClip BuildWinChime()
        {
            float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
            var data = new float[Mathf.CeilToInt((0.09f * 3 + 0.4f) * Rate)];
            for (int i = 0; i < notes.Length; i++) Mix(data, i * 0.09f, notes[i], 0.35f, Wave.Sine, 0.25f);
            return Clip("WinChime", data);
        }
    }
}
