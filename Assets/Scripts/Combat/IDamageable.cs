using UnityEngine;

namespace MyFPS.Combat
{
    /// <summary>
    /// Implement on any GameObject that can receive damage.
    /// Both HitscanHandler and Projectile use this interface —
    /// weapons never reference concrete health classes directly.
    /// </summary>
    public interface IDamageable
    {
        /// <summary>
        /// Apply damage to this object.
        /// </summary>
        /// <param name="amount">Raw damage value before any resistances.</param>
        /// <param name="hitPoint">World-space point of impact — use for decals/particles.</param>
        /// <param name="hitNormal">Surface normal at impact — use for decal orientation.</param>
        void TakeDamage(float amount, Vector3 hitPoint, Vector3 hitNormal);
    }
}