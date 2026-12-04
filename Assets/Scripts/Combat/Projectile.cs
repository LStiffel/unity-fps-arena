using UnityEngine;
using MyFPS.Combat;

namespace MyFPS.Weapons
{
    /// <summary>
    /// Physical projectile. Uses Rigidbody for flight.
    /// Note: Rigidbody is appropriate here (on the bullet), NOT on the player.
    /// Attach to projectile prefab alongside a Rigidbody and a Collider (IsTrigger = true).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class Projectile : MonoBehaviour
    {
        [Header("Config")]
        [SerializeField] private float _lifetime = 5f;
        [SerializeField] private bool _useGravity = true;

        private WeaponData _data;
        private Rigidbody _rb;
        private bool _hasHit;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
        }

        /// <summary>Called by ProjectileHandler immediately after spawn.</summary>
        public void Init(WeaponData data)
        {
            _data = data;
            _rb.useGravity = _useGravity;
            _rb.linearVelocity = transform.forward * data.muzzleVelocity;
            Destroy(gameObject, _lifetime);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (_hasHit) return; // prevent multi-hit on compound colliders
            _hasHit = true;

            // Damage
            if (other.TryGetComponent(out IDamageable damageable))
            {
                float dmg = _data != null ? _data.damage : 10f;
                if (other.CompareTag("Head") && _data != null)
                    dmg *= _data.headshotMultiplier;
                damageable.TakeDamage(dmg, transform.position, -transform.forward);
            }

            // Hit VFX
            if (_data?.hitParticlePrefab != null)
            {
                GameObject particle = Instantiate(_data.hitParticlePrefab,
                    transform.position, Quaternion.LookRotation(-transform.forward));
                Destroy(particle, 2f);
            }

            Destroy(gameObject);
        }
    }
}