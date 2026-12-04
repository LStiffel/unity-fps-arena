using System.Collections;
using UnityEngine;
using MyFPS.Combat;

namespace MyFPS.Feel
{
    /// <summary>
    /// Camera side of taking damage. Added automatically by PlayerHealth.
    ///   - hit: trauma-based shake plus a short kick that tilts the view away from where the shot came from
    ///   - death: slow motion, the view drops to the floor and rolls onto its side
    /// Runs after InputManager's LateUpdate (where PlayerLook sets the camera rotation) and layers on top of it.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class PlayerDamageEffects : MonoBehaviour
    {
        [Header("Hit Shake")]
        [Tooltip("Trauma added per point of damage. Shake strength is trauma squared, so small hits stay subtle.")]
        [SerializeField] private float _traumaPerDamage = 0.025f;
        [SerializeField] private float _minTrauma = 0.3f;
        [SerializeField] private float _traumaDecay = 1.8f;      // per second
        [SerializeField] private float _maxShakeAngle = 4f;      // degrees
        [SerializeField] private float _shakeFrequency = 22f;

        [Header("Hit Kick")]
        [SerializeField] private float _kickAngle = 5f;          // degrees, away from the shooter
        [SerializeField] private float _kickReturnSpeed = 9f;

        [Header("Death Cam")]
        [SerializeField] private float _deathSlowMo = 0.3f;
        [SerializeField] private float _deathFallDuration = 0.9f; // real seconds
        [SerializeField] private float _deathEyeHeight = 0.25f;   // above the feet once fallen
        [SerializeField] private float _deathRoll = 75f;
        [SerializeField] private float _deathPitch = -20f;        // looks slightly up while lying down

        /// <summary>Project physics step, captured before any slow motion touches it.</summary>
        public static float DefaultFixedDeltaTime { get; private set; } = 0.02f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void CaptureFixedDeltaTime() => DefaultFixedDeltaTime = Time.fixedDeltaTime;

        private PlayerHealth _player;
        private Transform _cam;
        private float _trauma;
        private Vector3 _kick;   // euler offset, springs back to zero
        private float _seed;

        private bool _dead;
        private float _deathT;
        private Vector3 _deathStartPos;
        private Vector3 _deathEndPos;
        private Quaternion _deathStartRot;
        private float _deathRollSign;

        private void Awake()
        {
            _player = GetComponent<PlayerHealth>();
            var look = GetComponent<PlayerLook>();
            Camera cam = look != null ? look.GetCamera() : GetComponentInChildren<Camera>();
            if (cam != null) _cam = cam.transform;
            _seed = Random.value * 100f;
        }

        private void OnEnable()
        {
            if (_player == null) return;
            _player.Damaged += HandleDamaged;
            _player.Died += HandleDied;
        }

        private void OnDisable()
        {
            if (_player == null) return;
            _player.Damaged -= HandleDamaged;
            _player.Died -= HandleDied;
        }

        private void HandleDamaged(float amount, Vector3 hitPoint)
        {
            _trauma = Mathf.Clamp01(_trauma + Mathf.Max(_minTrauma, amount * _traumaPerDamage));

            // Kick the view away from the shot: hit from the right → roll and yaw left, from the front → pitch up
            Vector3 dir = hitPoint - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return;
            Vector3 local = transform.InverseTransformDirection(dir.normalized);
            _kick += new Vector3(-local.z * _kickAngle, -local.x * _kickAngle * 0.5f, local.x * _kickAngle);
        }

        private void HandleDied()
        {
            if (_cam == null || _dead) return;
            _dead = true;
            _deathT = 0f;
            _deathStartPos = _cam.position;
            _deathStartRot = _cam.localRotation;
            _deathRollSign = Random.value < 0.5f ? -1f : 1f;

            float feet = TryGetComponent(out CharacterController cc) ? cc.bounds.min.y : transform.position.y;
            _deathEndPos = new Vector3(_deathStartPos.x, Mathf.Min(_deathStartPos.y, feet + _deathEyeHeight), _deathStartPos.z);

            _trauma = 1f;
            StartCoroutine(SlowMo());
        }

        private IEnumerator SlowMo()
        {
            Time.timeScale = _deathSlowMo;
            Time.fixedDeltaTime = DefaultFixedDeltaTime * _deathSlowMo;
            yield return new WaitForSecondsRealtime(_deathFallDuration + 0.6f);
            Time.fixedDeltaTime = DefaultFixedDeltaTime; // DamageOverlay freezes time once the death screen is up
        }

        private void LateUpdate()
        {
            if (_cam == null) return;
            float dt = Time.unscaledDeltaTime;

            _trauma = Mathf.Max(0f, _trauma - _traumaDecay * dt);
            _kick = Vector3.Lerp(_kick, Vector3.zero, 1f - Mathf.Exp(-_kickReturnSpeed * dt));

            float shake = _trauma * _trauma * _maxShakeAngle;
            float time = Time.unscaledTime * _shakeFrequency;
            Vector3 noise = new Vector3(
                (Mathf.PerlinNoise(_seed, time) - 0.5f) * 2f,
                (Mathf.PerlinNoise(_seed + 10f, time) - 0.5f) * 2f,
                (Mathf.PerlinNoise(_seed + 20f, time) - 0.5f) * 2f) * shake;

            if (_dead)
            {
                // Nothing overwrites the camera any more (PlayerLook is off), so drive it from its death pose
                _deathT += dt;
                float t = Mathf.Clamp01(_deathT / _deathFallDuration);
                float fall = t * t;                          // accelerates like a body dropping
                float roll = EaseOutBounce(t);               // hits the floor and settles
                _cam.position = Vector3.Lerp(_deathStartPos, _deathEndPos, fall);
                _cam.localRotation = _deathStartRot *
                                     Quaternion.Euler(_deathPitch * roll, 0f, _deathRoll * _deathRollSign * roll) *
                                     Quaternion.Euler(noise * 0.5f);
                return;
            }

            // PlayerLook already set this frame's rotation: layer shake and kick on top
            _cam.localRotation *= Quaternion.Euler(_kick + noise);
        }

        private static float EaseOutBounce(float t)
        {
            const float n1 = 7.5625f, d1 = 2.75f;
            if (t < 1f / d1) return n1 * t * t;
            if (t < 2f / d1) { t -= 1.5f / d1; return n1 * t * t + 0.75f; }
            if (t < 2.5f / d1) { t -= 2.25f / d1; return n1 * t * t + 0.9375f; }
            t -= 2.625f / d1;
            return n1 * t * t + 0.984375f;
        }
    }
}
