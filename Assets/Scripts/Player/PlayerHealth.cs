using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using MyFPS.Feel;
using MyFPS.UI;

namespace MyFPS.Combat
{
    /// <summary>
    /// Player health: turns HealthComponent hits into player feedback and handles death.
    ///   - on every hit: camera shake (PlayerDamageEffects) + red vignette, direction marker, health bar (DamageOverlay)
    ///   - on death: controls cut, death cam, then the death screen with "restart" and "restart invincible"
    ///
    /// Added automatically to the player (the object with InputManager) in every scene, together with a
    /// HealthComponent, so nothing has to be placed by hand. Put them on the player yourself to tweak values.
    /// </summary>
    [RequireComponent(typeof(HealthComponent))]
    public class PlayerHealth : MonoBehaviour
    {
        [Header("Debug")]
        [SerializeField] private bool _logDamage;

        /// <summary>
        /// When true the player takes hits (and their feedback) but loses no health.
        /// Static so it survives the scene reload done by "restart invincible".
        /// </summary>
        public static bool InvincibleMode { get; private set; }

        /// <summary>(amount, world hit point) for every hit, also the ones invincibility blocks.</summary>
        public event Action<float, Vector3> Damaged;
        public event Action<float, float> HealthChanged; // (current, max)
        public event Action Died;

        public HealthComponent Health => _health;
        public bool IsDead => _health.IsDead;

        private HealthComponent _health;

        #region Auto-install

        // Static state survives Play mode when domain reload is disabled, so clear it on every start
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => InvincibleMode = false;

        // Same pattern as GameFlowManager: the first scene directly, every later load through sceneLoaded.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TryInstall();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) TryInstall();
        }

        private static void TryInstall()
        {
            var player = FindAnyObjectByType<InputManager>();
            if (player == null || player.TryGetComponent(out PlayerHealth _)) return;
            player.gameObject.AddComponent<PlayerHealth>(); // RequireComponent adds the HealthComponent if missing
        }

        #endregion

        private void Awake()
        {
            _health = GetComponent<HealthComponent>();
            _health.Invulnerable = InvincibleMode;
            _health.OnDamaged += HandleDamaged;
            _health.OnHealthChanged += HandleHealthChanged;
            _health.OnDeath += HandleDeath;

            if (!TryGetComponent(out PlayerDamageEffects _)) gameObject.AddComponent<PlayerDamageEffects>();
            if (FindAnyObjectByType<DamageOverlay>() == null) new GameObject("DamageOverlay").AddComponent<DamageOverlay>();
        }

        private void OnDestroy()
        {
            if (_health == null) return;
            _health.OnDamaged -= HandleDamaged;
            _health.OnHealthChanged -= HandleHealthChanged;
            _health.OnDeath -= HandleDeath;
        }

        private void HandleDamaged(float amount, Vector3 hitPoint, Vector3 hitNormal)
        {
            Damaged?.Invoke(amount, hitPoint);
        }

        private void HandleHealthChanged(float current, float max)
        {
            if (_logDamage)
                Debug.Log($"Player health: {current}/{max}");
            HealthChanged?.Invoke(current, max);
        }

        private void HandleDeath(Vector3 hitPoint, Vector3 hitNormal)
        {
            // Cut every control: disabling InputManager disables the OnFoot actions (move, look, fire, aim...)
            if (TryGetComponent(out InputManager input)) input.enabled = false;
            Died?.Invoke();
        }

        /// <summary>Reloads the level, with or without invincibility for the next life.</summary>
        public static void Restart(bool invincible)
        {
            InvincibleMode = invincible;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            Time.fixedDeltaTime = PlayerDamageEffects.DefaultFixedDeltaTime; // in case the death slow-mo is still running
            Game.GameFlowManager.RestartScene();
        }
    }
}
