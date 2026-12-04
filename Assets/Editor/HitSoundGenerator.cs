using System.IO;
using UnityEditor;
using UnityEngine;

namespace MyFPS.Combat.Editor
{
    /// <summary>
    /// Synthesizes placeholder hitmarker sounds and writes them as real .wav assets, so they can be
    /// previewed in the Inspector and swapped for proper SFX later by dragging in another clip.
    ///   Hit      — short high tick (sine pair + noise click)
    ///   Headshot — brighter, slightly longer "ting"
    ///   Kill     — low pitch-dropping thump + bell ring
    /// </summary>
    public static class HitSoundGenerator
    {
        public const string Folder = "Assets/Audio/HitFeedback";
        public const string HitPath = Folder + "/Hit.wav";
        public const string HeadPath = Folder + "/Headshot.wav";
        public const string KillPath = Folder + "/Kill.wav";

        private const int SampleRate = 44100;
        private const float TwoPi = Mathf.PI * 2f;

        public struct Clips
        {
            public AudioClip Hit, Head, Kill;
            public bool Complete => Hit != null && Head != null && Kill != null;
        }

        /// <summary>Clips previously generated, if they're still in the project (any can be null).</summary>
        public static Clips LoadExisting() => new Clips
        {
            Hit = AssetDatabase.LoadAssetAtPath<AudioClip>(HitPath),
            Head = AssetDatabase.LoadAssetAtPath<AudioClip>(HeadPath),
            Kill = AssetDatabase.LoadAssetAtPath<AudioClip>(KillPath),
        };

        public static bool IsGenerated(AudioClip clip)
        {
            if (clip == null) return false;
            string path = AssetDatabase.GetAssetPath(clip);
            return path == HitPath || path == HeadPath || path == KillPath;
        }

        /// <summary>(Re)writes all three .wav files and returns the imported clips.</summary>
        public static Clips GenerateAll()
        {
            Directory.CreateDirectory(Folder);

            // Fixed seed so regenerating gives the exact same sounds
            var rng = new System.Random(1234);
            WriteWav(HitPath, Normalize(SynthHit(rng)));
            WriteWav(HeadPath, Normalize(SynthHeadshot(rng)));
            WriteWav(KillPath, Normalize(SynthKill(rng)));

            // Refresh picks up the new folder and files (or their new contents when regenerating)
            AssetDatabase.Refresh();
            foreach (string path in new[] { HitPath, HeadPath, KillPath })
                ConfigureImporter(path);

            return LoadExisting();
        }

        #region Synthesis

        private static float[] SynthHit(System.Random rng)
        {
            float[] s = Buffer(0.06f);
            for (int i = 0; i < s.Length; i++)
            {
                float t = i / (float)SampleRate;
                float env = Attack(t) * Mathf.Exp(-t / 0.012f);
                s[i] = env * (Mathf.Sin(TwoPi * 2800f * t) + 0.35f * Mathf.Sin(TwoPi * 4200f * t));
            }
            AddClick(s, rng, 0.6f);
            return s;
        }

        private static float[] SynthHeadshot(System.Random rng)
        {
            float[] s = Buffer(0.12f);
            for (int i = 0; i < s.Length; i++)
            {
                float t = i / (float)SampleRate;
                float env = Attack(t) * Mathf.Exp(-t / 0.03f);
                // Slightly detuned partials so it shimmers instead of sounding like a pure beep
                s[i] = env * (Mathf.Sin(TwoPi * 3800f * t)
                            + 0.6f * Mathf.Sin(TwoPi * 5720f * t)
                            + 0.25f * Mathf.Sin(TwoPi * 7650f * t));
            }
            AddClick(s, rng, 0.7f);
            return s;
        }

        private static float[] SynthKill(System.Random rng)
        {
            float[] s = Buffer(0.4f);
            float thumpPhase = 0f;
            for (int i = 0; i < s.Length; i++)
            {
                float t = i / (float)SampleRate;

                // Thump: sine sweeping 160 → 45 Hz, phase integrated so the sweep stays smooth
                float freq = 45f + 115f * Mathf.Exp(-t / 0.03f);
                thumpPhase += TwoPi * freq / SampleRate;
                float thump = Mathf.Sin(thumpPhase) * Attack(t) * Mathf.Exp(-t / 0.07f);

                // Bell: inharmonic partials (classic bell ratios), higher ones die faster
                float bell = Attack(t) * (
                      Mathf.Sin(TwoPi * 1100f * t) * Mathf.Exp(-t / 0.12f)
                    + 0.5f * Mathf.Sin(TwoPi * 1100f * 2.76f * t) * Mathf.Exp(-t / 0.06f)
                    + 0.25f * Mathf.Sin(TwoPi * 1100f * 5.40f * t) * Mathf.Exp(-t / 0.03f));

                s[i] = 1.1f * thump + 0.45f * bell;
            }
            AddClick(s, rng, 0.5f);
            return s;
        }

        private static float[] Buffer(float seconds) => new float[Mathf.CeilToInt(seconds * SampleRate)];

        /// <summary>0.5 ms fade-in — avoids an unwanted pop from starting a sine at full amplitude.</summary>
        private static float Attack(float t) => Mathf.Clamp01(t / 0.0005f);

        /// <summary>Few-ms burst of high-passed noise on top: gives the transient "click".</summary>
        private static void AddClick(float[] s, System.Random rng, float amount)
        {
            int length = Mathf.Min(s.Length, (int)(0.004f * SampleRate));
            float previous = 0f;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)SampleRate;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                float highPassed = noise - previous; // first difference = crude high-pass
                previous = noise;
                s[i] += amount * 0.5f * highPassed * Mathf.Exp(-t / 0.0012f);
            }
        }

        /// <summary>Scales to a 0.9 peak and fades out the last 5 ms so the tail never clicks.</summary>
        private static float[] Normalize(float[] s)
        {
            float peak = 0f;
            foreach (float v in s) peak = Mathf.Max(peak, Mathf.Abs(v));
            float gain = peak > 0f ? 0.9f / peak : 1f;

            int fade = Mathf.Min(s.Length, (int)(0.005f * SampleRate));
            for (int i = 0; i < s.Length; i++)
            {
                float tail = Mathf.Clamp01((s.Length - 1 - i) / (float)fade);
                s[i] *= gain * tail;
            }
            return s;
        }

        #endregion

        #region File IO

        /// <summary>16-bit PCM mono WAV.</summary>
        private static void WriteWav(string path, float[] samples)
        {
            using (var w = new BinaryWriter(File.Create(path)))
            {
                int dataSize = samples.Length * 2;
                w.Write(new[] { 'R', 'I', 'F', 'F' });
                w.Write(36 + dataSize);
                w.Write(new[] { 'W', 'A', 'V', 'E' });

                w.Write(new[] { 'f', 'm', 't', ' ' });
                w.Write(16);              // fmt chunk size
                w.Write((short)1);        // PCM
                w.Write((short)1);        // mono
                w.Write(SampleRate);
                w.Write(SampleRate * 2);  // byte rate
                w.Write((short)2);        // block align
                w.Write((short)16);       // bits per sample

                w.Write(new[] { 'd', 'a', 't', 'a' });
                w.Write(dataSize);
                foreach (float v in samples)
                    w.Write((short)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * short.MaxValue));
            }
        }

        /// <summary>Tiny UI one-shots: keep them uncompressed in memory so playback is instant and crisp.</summary>
        private static void ConfigureImporter(string path)
        {
            if (!(AssetImporter.GetAtPath(path) is AudioImporter importer)) return;

            importer.forceToMono = true;
            importer.loadInBackground = false;
            var settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.DecompressOnLoad;
            settings.compressionFormat = AudioCompressionFormat.PCM;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
        }

        #endregion
    }
}
