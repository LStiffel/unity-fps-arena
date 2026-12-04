using UnityEngine;

namespace MyFPS.Weapons
{
    /// <summary>
    /// Spawns physical projectiles from the muzzle point.
    /// Sits on the same GameObject as WeaponController.
    /// TODO: Replace Instantiate with an object pool for performance.
    /// </summary>
    public class ProjectileHandler : MonoBehaviour
    {
        /// <summary>
        /// Spawns a projectile at muzzlePoint facing direction.
        /// Called by WeaponController — never call directly from input.
        /// </summary>
        public void Fire(Transform muzzlePoint, Vector3 direction, WeaponData data)
        {
            if (data.projectilePrefab == null)
            {
                Debug.LogWarning($"[ProjectileHandler] No projectile prefab assigned on {data.weaponName}");
                return;
            }

            GameObject go = Instantiate(data.projectilePrefab,
                muzzlePoint.position, Quaternion.LookRotation(direction));

            if (go.TryGetComponent(out Projectile projectile))
                projectile.Init(data);
            else
                Debug.LogWarning("[ProjectileHandler] Projectile prefab missing Projectile component.");
        }
    }
}