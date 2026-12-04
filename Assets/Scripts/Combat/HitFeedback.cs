using System;
using UnityEngine;

namespace MyFPS.Combat
{
    public enum HitType { Body, Head, Kill }

    /// <summary>
    /// Raised by the player's weapons when a shot damages something.
    /// UI and audio listen to this — weapons never reference them directly.
    /// Enemy weapons must NOT raise it, or enemy shots would pop the player's hitmarker.
    /// </summary>
    public static class HitFeedback
    {
        public static event Action<HitType, Vector3> OnPlayerHit; // (type, world hit point)

        public static void Raise(HitType type, Vector3 hitPoint) => OnPlayerHit?.Invoke(type, hitPoint);
    }
}
