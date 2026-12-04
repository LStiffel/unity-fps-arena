using UnityEngine;
using System;

namespace MyFPS.Combat
{
    /// <summary>
    /// Drop-on-any-GameObject health implementation.
    /// Fires OnDeath once when HP hits zero — then locks to prevent double-kills.
    /// </summary>
    public class HealthComponent : MonoBehaviour, IDamageable
    {
        [Header("Config")]
        [SerializeField] private float _maxHealth = 100f;

        // Subscribe to these from your enemy/barrel/etc.
        public event Action<float, float> OnHealthChanged; // (current, max)
        public event Action<Vector3, Vector3> OnDeath;     // (hitPoint, hitNormal)
        /// <summary>Every hit taken while alive, also the ones Invulnerable blocks: (amount, hitPoint, hitNormal).</summary>
        public event Action<float, Vector3, Vector3> OnDamaged;

        /// <summary>Hits still raise OnDamaged (so feedback plays) but take no health.</summary>
        public bool Invulnerable { get; set; }

        public float CurrentHealth => _currentHealth;
        public float MaxHealth => _maxHealth;
        public bool IsDead => _isDead;

        private float _currentHealth;
        private bool _isDead;

        private void Awake()
        {
            _currentHealth = _maxHealth;
        }

        public void TakeDamage(float amount, Vector3 hitPoint, Vector3 hitNormal)
        {
            TryApplyDamage(amount, hitPoint, hitNormal, out _);
        }

        /// <summary>
        /// Same as TakeDamage, but reports the outcome so the shooter can give hit feedback.
        /// Returns false if the damage was ignored (already dead).
        /// </summary>
        public bool TryApplyDamage(float amount, Vector3 hitPoint, Vector3 hitNormal, out bool killed)
        {
            killed = false;
            if (_isDead) return false; // guard against overkill calls

            OnDamaged?.Invoke(amount, hitPoint, hitNormal);
            if (Invulnerable) return true;

            _currentHealth = Mathf.Max(0f, _currentHealth - amount);
            OnHealthChanged?.Invoke(_currentHealth, _maxHealth);

            if (_currentHealth <= 0f)
            {
                _isDead = true;
                killed = true;
                OnDeath?.Invoke(hitPoint, hitNormal);
            }
            return true;
        }

        /// <summary>Overrides the inspector value (e.g. from an enemy profile) and refills to full.</summary>
        public void SetMaxHealth(float maxHealth)
        {
            _maxHealth = maxHealth;
            _currentHealth = maxHealth;
            _isDead = false;
        }

        public void Heal(float amount)
        {
            if (_isDead) return;
            _currentHealth = Mathf.Min(_maxHealth, _currentHealth + amount);
            OnHealthChanged?.Invoke(_currentHealth, _maxHealth);
        }
    }
}