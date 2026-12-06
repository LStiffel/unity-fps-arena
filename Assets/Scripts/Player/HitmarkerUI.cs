using UnityEngine;
using UnityEngine.UI;
using MyFPS.Combat;
using MyFPS.Audio;

namespace MyFPS.UI
{
    /// <summary>
    /// Crosshair hitmarker + hit sounds. Put this on an empty RectTransform centred on the Canvas.
    /// Builds two markers at runtime out of plain UI Images, so no sprites are needed:
    ///   - hit marker: small X (white on body, yellow on headshot)
    ///   - kill marker: bigger, thicker red X that pops in and stays longer
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class HitmarkerUI : MonoBehaviour
    {
        [Header("Hit Marker")]
        [SerializeField] private Color _bodyColor = Color.white;
        [SerializeField] private Color _headColor = new Color(1f, 0.85f, 0.2f);
        [SerializeField] private float _hitGap = 6f;       // distance from centre to the start of each line
        [SerializeField] private float _hitLength = 8f;
        [SerializeField] private float _hitThickness = 2f;
        [SerializeField] private float _hitHold = 0.08f;   // fully visible time before fading
        [SerializeField] private float _hitFade = 0.12f;

        [Header("Kill Marker")]
        [SerializeField] private Color _killColor = new Color(1f, 0.15f, 0.15f);
        [SerializeField] private float _killGap = 8f;
        [SerializeField] private float _killLength = 14f;
        [SerializeField] private float _killThickness = 3.5f;
        [SerializeField] private float _killHold = 0.25f;
        [SerializeField] private float _killFade = 0.25f;

        [Header("Pop")]
        // Marker spawns scaled up and snaps down to 1 — sells the impact
        [SerializeField] private float _popScale = 1.5f;
        [SerializeField] private float _popDuration = 0.06f;

        [Header("Audio")]
        // 2D sounds: same volume whatever the distance to the target
        [SerializeField] private AudioClip _hitClip;
        [SerializeField] private AudioClip _headClip; // falls back to _hitClip if empty
        [SerializeField] private AudioClip _killClip;
        [SerializeField, Range(0f, 1f)] private float _volume = 0.7f;
        [SerializeField] private float _pitchJitter = 0.05f;

        private Marker _hitMarker;
        private Marker _killMarker;
        private AudioSource _audio;

        private void Awake()
        {
            _hitMarker = new Marker(transform, "HitMarker", _hitGap, _hitLength, _hitThickness);
            _killMarker = new Marker(transform, "KillMarker", _killGap, _killLength, _killThickness);

            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0f;
            GameAudio.Route(_audio, AudioChannel.UI);
        }

        private void OnEnable()  => HitFeedback.OnPlayerHit += HandleHit;
        private void OnDisable() => HitFeedback.OnPlayerHit -= HandleHit;

        private void HandleHit(HitType type, Vector3 hitPoint)
        {
            if (type == HitType.Kill)
            {
                _hitMarker.Hide();
                _killMarker.Show(_killColor, _killHold, _killFade);
                PlayClip(_killClip);
                return;
            }

            bool head = type == HitType.Head;
            PlayClip(head && _headClip != null ? _headClip : _hitClip);

            // Don't let a follow-up hit overwrite a kill marker still on screen
            if (!_killMarker.IsVisible)
                _hitMarker.Show(head ? _headColor : _bodyColor, _hitHold, _hitFade);
        }

        private void PlayClip(AudioClip clip)
        {
            if (clip == null) return;
            _audio.pitch = 1f + Random.Range(-_pitchJitter, _pitchJitter);
            _audio.PlayOneShot(clip, _volume);
        }

        private void Update()
        {
            // Unscaled so markers still animate during hit-stop / slow-mo
            float dt = Time.unscaledDeltaTime;
            _hitMarker.Tick(dt, _popScale, _popDuration);
            _killMarker.Tick(dt, _popScale, _popDuration);
        }

        /// <summary>Four diagonal bars forming an X with a gap in the middle.</summary>
        private class Marker
        {
            private readonly RectTransform _root;
            private readonly CanvasGroup _group;
            private readonly Image[] _lines = new Image[4];

            private float _timer;
            private float _hold;
            private float _fade;

            public bool IsVisible => _group.alpha > 0f;

            public Marker(Transform parent, string name, float gap, float length, float thickness)
            {
                var go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
                _root = (RectTransform)go.transform;
                _root.SetParent(parent, false);
                _root.sizeDelta = Vector2.zero;
                _group = go.GetComponent<CanvasGroup>();
                _group.alpha = 0f;
                _group.blocksRaycasts = false;
                _group.interactable = false;

                float centre = gap + length * 0.5f;
                for (int i = 0; i < 4; i++)
                {
                    float angle = 45f + 90f * i;
                    Vector2 dir = Quaternion.Euler(0f, 0f, angle) * Vector2.right;

                    var line = new GameObject("Line", typeof(RectTransform), typeof(Image));
                    var rt = (RectTransform)line.transform;
                    rt.SetParent(_root, false);
                    rt.sizeDelta = new Vector2(length, thickness);
                    rt.anchoredPosition = dir * centre;
                    rt.localRotation = Quaternion.Euler(0f, 0f, angle);

                    _lines[i] = line.GetComponent<Image>();
                    _lines[i].raycastTarget = false;
                }
            }

            public void Show(Color color, float hold, float fade)
            {
                foreach (var line in _lines) line.color = color;
                _hold = hold;
                _fade = fade;
                _timer = 0f;
                _group.alpha = 1f;
            }

            public void Hide()
            {
                _group.alpha = 0f;
            }

            public void Tick(float dt, float popScale, float popDuration)
            {
                if (!IsVisible) return;
                _timer += dt;

                float pop = popDuration > 0f ? Mathf.Clamp01(_timer / popDuration) : 1f;
                _root.localScale = Vector3.one * Mathf.Lerp(popScale, 1f, pop);

                float fadeT = _fade > 0f ? (_timer - _hold) / _fade : 1f;
                _group.alpha = _timer < _hold ? 1f : Mathf.Clamp01(1f - fadeT);
            }
        }
    }
}
