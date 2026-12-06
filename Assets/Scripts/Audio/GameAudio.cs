using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace MyFPS.Audio
{
    /// <summary>The groups of Assets/Audio/Main.mixer an AudioSource can be routed to.</summary>
    public enum AudioChannel { Master, SFX, Weapons, Enemies, Player, Music, Ambience, UI }

    /// <summary>
    /// Project-wide audio settings, loaded from Resources/GameAudio.asset: the main mixer and the shared clips.
    /// Lets code that builds its AudioSources at runtime (or auto-installed components with no Inspector)
    /// reach the mixer groups:
    ///   GameAudio.Route(source, AudioChannel.Weapons);
    /// Mixer layout: Master → SFX (Weapons, Enemies, Player), Music, Ambience, UI.
    /// SFX sends into a Duck Volume on Music and Ambience, so both dip under loud sound effects.
    /// </summary>
    [CreateAssetMenu(fileName = "GameAudio", menuName = "MyFPS/Game Audio")]
    public class GameAudio : ScriptableObject
    {
        private const string ResourcePath = "GameAudio";

        [SerializeField] private AudioMixer _mixer;

        [Header("Ambience")]
        [Tooltip("Looping background played on the Ambience group in every arena (see ArenaAmbience).")]
        [SerializeField] private AudioClip _ambienceLoop;
        [SerializeField, Range(0f, 1f)] private float _ambienceVolume = 0.6f;

        public AudioMixer Mixer => _mixer;
        public AudioClip AmbienceLoop => _ambienceLoop;
        public float AmbienceVolume => _ambienceVolume;

        private static GameAudio _instance;
        private static bool _warned;
        private readonly Dictionary<AudioChannel, AudioMixerGroup> _groups = new();

        /// <summary>The settings asset, or null (with one warning) if Resources/GameAudio.asset is missing.</summary>
        public static GameAudio Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = Resources.Load<GameAudio>(ResourcePath);
                    if (_instance == null && !_warned)
                    {
                        _warned = true;
                        Debug.LogWarning($"[GameAudio] No Resources/{ResourcePath}.asset found: sounds play without the mixer.");
                    }
                }
                return _instance;
            }
        }

        /// <summary>The mixer group for a channel, or null if the asset or the group is missing.</summary>
        public static AudioMixerGroup Group(AudioChannel channel)
        {
            var settings = Instance;
            return settings != null ? settings.FindGroup(channel) : null;
        }

        /// <summary>
        /// Sends a source to a mixer group. A group already set on the source (in the Inspector) wins,
        /// so a source can still be routed by hand somewhere else.
        /// </summary>
        public static void Route(AudioSource source, AudioChannel channel)
        {
            if (source == null || source.outputAudioMixerGroup != null) return;
            source.outputAudioMixerGroup = Group(channel);
        }

        private AudioMixerGroup FindGroup(AudioChannel channel)
        {
            if (_mixer == null) return null;
            if (_groups.TryGetValue(channel, out var cached) && cached != null) return cached;

            // Exact path match: FindMatchingGroups also returns every group under the one asked for
            string path = PathOf(channel);
            foreach (var group in _mixer.FindMatchingGroups(path))
            {
                if (group.name != channel.ToString()) continue;
                _groups[channel] = group;
                return group;
            }

            Debug.LogWarning($"[GameAudio] Mixer '{_mixer.name}' has no group '{path}'.", this);
            return null;
        }

        private static string PathOf(AudioChannel channel) => channel switch
        {
            AudioChannel.Master => "Master",
            AudioChannel.SFX => "Master/SFX",
            AudioChannel.Weapons or AudioChannel.Enemies or AudioChannel.Player => $"Master/SFX/{channel}",
            _ => $"Master/{channel}",
        };
    }
}
