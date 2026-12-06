using UnityEngine;
using UnityEngine.SceneManagement;
using MyFPS.Combat;

namespace MyFPS.Audio
{
    /// <summary>
    /// Plays the ambience loop (desert wind) for as long as the arena is loaded, on the mixer's Ambience group,
    /// so it ducks under gunfire. Flat 2D sound: the wind is everywhere, not at a point.
    ///
    /// Added automatically to any scene that has enemies, like GameFlowManager. It lives in the scene, so a
    /// restart (scene reload) destroys it with the old scene and the new scene gets exactly one again.
    /// Put one in the scene yourself to pick another clip or volume; the automatic one is then skipped.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class ArenaAmbience : MonoBehaviour
    {
        [Tooltip("Left empty, the ambience loop of Resources/GameAudio is used.")]
        [SerializeField] private AudioClip _clip;
        [Tooltip("Negative: use the volume set in Resources/GameAudio.")]
        [SerializeField] private float _volume = -1f;
        [Tooltip("Fade in on start, so the loop doesn't cut in abruptly.")]
        [SerializeField, Min(0f)] private float _fadeInDuration = 2f;
        [Tooltip("Start the loop at a random point, so every restart doesn't sound the same.")]
        [SerializeField] private bool _randomStart = true;

        private AudioSource _source;
        private float _targetVolume;
        private float _fade;

        #region Auto-install

        // Same hook as GameFlowManager: run directly for the first scene, then on every Single load (restart)
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TryCreate();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) TryCreate();
        }

        private static void TryCreate()
        {
            if (FindAnyObjectByType<ArenaAmbience>() != null) return;
            if (FindAnyObjectByType<Enemy>() == null) return;

            var settings = GameAudio.Instance;
            if (settings == null || settings.AmbienceLoop == null) return;
            new GameObject("Ambience (auto)").AddComponent<ArenaAmbience>();
        }

        #endregion

        private void Awake()
        {
            var settings = GameAudio.Instance;
            if (_clip == null && settings != null) _clip = settings.AmbienceLoop;
            _targetVolume = _volume >= 0f ? _volume : settings != null ? settings.AmbienceVolume : 0.6f;

            _source = GetComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = true;
            _source.spatialBlend = 0f;
            _source.priority = 32; // never stolen by a burst of SFX voices
            GameAudio.Route(_source, AudioChannel.Ambience);
        }

        private void Start()
        {
            if (_clip == null)
            {
                Debug.LogWarning("[ArenaAmbience] No ambience clip set.", this);
                enabled = false;
                return;
            }

            _source.clip = _clip;
            _source.volume = _fadeInDuration > 0f ? 0f : _targetVolume;
            _source.Play();
            if (_randomStart) _source.time = Random.Range(0f, _clip.length);
        }

        private void Update()
        {
            if (_fade >= 1f) return;
            // Scaled time: the fade waits while the "Click to play" screen pauses the game
            _fade = _fadeInDuration > 0f ? Mathf.Min(1f, _fade + Time.deltaTime / _fadeInDuration) : 1f;
            _source.volume = _targetVolume * _fade * _fade;
        }
    }
}
