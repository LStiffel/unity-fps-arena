using UnityEngine;
using MyFPS.Combat;

namespace MyFPS.Combat
{
    public class Hitbox : MonoBehaviour
    {
        private HealthComponent _enemyHealth;
        [SerializeField] private float _damageMultiplier = 1f;
        // Tick on the head hitbox so the player gets the headshot hitmarker
        [SerializeField] private bool _isHead;

        public bool IsHead => _isHead;

        void Awake()
        {
            _enemyHealth = GetComponentInParent<HealthComponent>();
        }

        public void TakeDamage(float damage, Vector3 hitPoint, Vector3 hitNormal)
        {
            _enemyHealth.TakeDamage(damage * _damageMultiplier, hitPoint, hitNormal);
        }

        /// <summary>Returns false if the damage was ignored (target already dead).</summary>
        public bool TryApplyDamage(float damage, Vector3 hitPoint, Vector3 hitNormal, out bool killed)
        {
            return _enemyHealth.TryApplyDamage(damage * _damageMultiplier, hitPoint, hitNormal, out killed);
        }
    }
}
