using UnityEngine;

namespace MyFPS.Combat
{
    /// <summary>
    /// Player health management. Subscribes to HealthComponent events to trigger death and update UI.
    /// </summary>
    [RequireComponent(typeof(HealthComponent))]
    public class PlayerHealth : MonoBehaviour
    {
        [Header("Debug")]
        [SerializeField] private bool _logDamage;

        private HealthComponent _health;

        private void Awake()
        {
            _health = GetComponent<HealthComponent>();
            _health.OnDeath += HandleDeath;
            _health.OnHealthChanged += HandleHealthChanged;
        }

        private void HandleHealthChanged(float current, float max)
        {
            // Update UI with new health values
            if (_logDamage)
                Debug.Log($"Player health: {current}/{max}");
        }

        private void HandleDeath(Vector3 hitPoint, Vector3 hitNormal)
        {
            // Handle player death (e.g., game over screen, respawn)
            Debug.Log("Player has died!");
        }
    }
}