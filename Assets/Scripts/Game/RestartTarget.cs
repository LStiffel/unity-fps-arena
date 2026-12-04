using System.Collections;
using UnityEngine;
using MyFPS.Combat;

namespace MyFPS.Game
{
    /// <summary>
    /// Shoot it to restart the level. GameFlowManager adds it to the RestartCube and activates the cube
    /// once every enemy is dead. Pops in when it appears, spins slowly, glows gold, and punches when hit.
    /// Needs a collider on the same GameObject (hitscan looks for IDamageable on the collider it hits).
    /// </summary>
    public class RestartTarget : MonoBehaviour, IDamageable
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Header("Look")]
        [Tooltip("Replace the renderer's material with a generated gold one. Untick to keep your own material.")]
        [SerializeField] private bool _applyGoldLook = true;
        [SerializeField] private Color _gold = new Color(1f, 0.76f, 0.22f);
        [SerializeField] private float _emissionMin = 0.25f;
        [SerializeField] private float _emissionMax = 0.8f;
        [SerializeField] private float _pulseSpeed = 2.5f;

        [Header("Motion")]
        [SerializeField] private float _spinSpeed = 25f;        // degrees per second around Y
        [SerializeField] private float _appearDuration = 0.6f;

        [Header("Restart")]
        [SerializeField] private float _hitPunchScale = 1.15f;
        [SerializeField] private float _restartDelay = 0.35f;   // lets the hit feedback play before the reload

        private Vector3 _baseScale;
        private Material _material;
        private float _appearTimer;
        private float _hitTimer = -1f;
        private bool _restarting;

        private void Awake()
        {
            _baseScale = transform.localScale;
            if (_applyGoldLook) ApplyGoldLook();
        }

        private void OnEnable()
        {
            _appearTimer = 0f;
            transform.localScale = Vector3.zero;
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            transform.Rotate(0f, _spinSpeed * dt, 0f, Space.World);

            // Pop in with a little overshoot
            _appearTimer += dt;
            float appear = _appearDuration > 0f ? Mathf.Clamp01(_appearTimer / _appearDuration) : 1f;
            float scale = EaseOutBack(appear);

            // Punch when shot
            if (_hitTimer >= 0f)
            {
                _hitTimer += dt;
                float t = Mathf.Clamp01(_hitTimer / _restartDelay);
                scale *= Mathf.Lerp(_hitPunchScale, 1f, t * t);
            }

            transform.localScale = _baseScale * scale;

            if (_material != null)
            {
                float pulse = Mathf.Lerp(_emissionMin, _emissionMax, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * _pulseSpeed));
                if (_hitTimer >= 0f) pulse = 3f; // flash bright on the killing shot
                _material.SetColor(EmissionColorId, _gold * pulse);
            }
        }

        public void TakeDamage(float amount, Vector3 hitPoint, Vector3 hitNormal)
        {
            if (_restarting) return;
            _restarting = true;
            _hitTimer = 0f;
            HitFeedback.Raise(HitType.Kill, hitPoint); // kill marker + kill sound
            StartCoroutine(RestartAfterDelay());
        }

        private IEnumerator RestartAfterDelay()
        {
            yield return new WaitForSecondsRealtime(_restartDelay);
            GameFlowManager.RestartScene();
        }

        private void ApplyGoldLook()
        {
            if (!TryGetComponent(out Renderer rend)) return;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) return;

            _material = new Material(shader) { name = "RestartGold (runtime)" };
            _material.SetColor(BaseColorId, _gold);
            _material.SetColor(ColorId, _gold);
            _material.SetFloat(MetallicId, 1f);
            _material.SetFloat(SmoothnessId, 0.75f);
            _material.SetFloat(GlossinessId, 0.75f);
            _material.EnableKeyword("_EMISSION");
            _material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            _material.SetColor(EmissionColorId, _gold * _emissionMin);
            rend.sharedMaterial = _material;
        }

        private void OnDestroy()
        {
            if (_material != null) Destroy(_material);
        }

        private static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }
    }
}
