using System.Globalization;
using UnityEngine;

namespace MyFPS.Game
{
    /// <summary>
    /// Best clear time per level, kept between sessions in PlayerPrefs (key "BestTime_" + scene name).
    /// </summary>
    public static class BestTimes
    {
        private const string KeyPrefix = "BestTime_";

        /// <summary>Best time in seconds for this level, or null if it has never been cleared.</summary>
        public static float? Get(string level)
        {
            string key = KeyPrefix + level;
            return PlayerPrefs.HasKey(key) ? PlayerPrefs.GetFloat(key) : (float?)null;
        }

        /// <summary>Saves the time if it beats the record. Returns true for a new record.</summary>
        public static bool Submit(string level, float seconds)
        {
            float? best = Get(level);
            if (best.HasValue && seconds >= best.Value) return false;
            PlayerPrefs.SetFloat(KeyPrefix + level, seconds);
            PlayerPrefs.Save();
            return true;
        }

        public static void Clear(string level) => PlayerPrefs.DeleteKey(KeyPrefix + level);

        /// <summary>"0:42.37" style.</summary>
        public static string Format(float seconds)
        {
            // Work in whole hundredths, truncated, so 59.999 shows 0:59.99 and never 0:60.00
            int hundredths = Mathf.Max(0, (int)(seconds * 100f));
            int minutes = hundredths / 6000;
            float rest = (hundredths % 6000) / 100f;
            return minutes + ":" + rest.ToString("00.00", CultureInfo.InvariantCulture);
        }
    }
}
