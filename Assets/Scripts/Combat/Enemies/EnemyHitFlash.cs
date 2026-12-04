using UnityEngine;

namespace MyFPS.Combat
{
    /// <summary>
    /// Visual hit reaction: tints the enemy's renderers toward a flash colour for a moment
    /// and (optionally) fires an Animator trigger for a flinch animation.
    /// Put on the enemy root next to HealthComponent.
    /// </summary>
    [RequireComponent(typeof(HealthComponent))]
    public class EnemyHitFlash : MonoBehaviour
    {
        [Header("Flash")]
        [SerializeField] private Color _flashColor = new Color(1f, 0.25f, 0.25f);
        [SerializeField] private float _flashDuration = 0.1f;

        [Header("Flinch")]
        // Leave empty, or add a Trigger parameter with this name to the enemy's Animator
        [SerializeField] private string _hitTrigger = "Hit";

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private HealthComponent _health;
        private Animator _animator;
        private int _hitTriggerHash;
        private bool _hasHitTrigger;

        private Renderer[] _renderers;
        // Original colour per renderer per material slot, so the tint fades back to it
        private Color[][] _baseColors;
        private int[][] _colorIds;
        private MaterialPropertyBlock _block;

        private float _lastHealth = float.MaxValue;
        private float _flashTimer;

        private void Awake()
        {
            _health = GetComponent<HealthComponent>();
            _animator = GetComponentInChildren<Animator>();
            _block = new MaterialPropertyBlock();

            if (_animator != null && !string.IsNullOrEmpty(_hitTrigger))
            {
                _hitTriggerHash = Animator.StringToHash(_hitTrigger);
                foreach (var p in _animator.parameters)
                    if (p.nameHash == _hitTriggerHash && p.type == AnimatorControllerParameterType.Trigger)
                        _hasHitTrigger = true;
            }

            CacheRenderers();
            _health.OnHealthChanged += HandleHealthChanged;
        }

        private void OnDestroy()
        {
            _health.OnHealthChanged -= HandleHealthChanged;
        }

        private void CacheRenderers()
        {
            // Skip particle systems / trails — only tint the actual body meshes
            var all = GetComponentsInChildren<Renderer>();
            var list = new System.Collections.Generic.List<Renderer>();
            foreach (var r in all)
                if (r is MeshRenderer || r is SkinnedMeshRenderer) list.Add(r);
            _renderers = list.ToArray();

            _baseColors = new Color[_renderers.Length][];
            _colorIds = new int[_renderers.Length][];
            for (int i = 0; i < _renderers.Length; i++)
            {
                var mats = _renderers[i].sharedMaterials;
                _baseColors[i] = new Color[mats.Length];
                _colorIds[i] = new int[mats.Length];
                for (int m = 0; m < mats.Length; m++)
                {
                    var mat = mats[m];
                    int id = mat == null ? -1
                        : mat.HasColor(BaseColorId) ? BaseColorId
                        : mat.HasColor(ColorId) ? ColorId : -1;
                    _colorIds[i][m] = id;
                    _baseColors[i][m] = id != -1 ? mat.GetColor(id) : Color.white;
                }
            }
        }

        private void HandleHealthChanged(float current, float max)
        {
            bool tookDamage = current < _lastHealth;
            _lastHealth = current;
            if (!tookDamage) return; // heals also fire this event

            _flashTimer = _flashDuration;
            if (_hasHitTrigger) _animator.SetTrigger(_hitTriggerHash);
        }

        private void Update()
        {
            if (_flashTimer <= 0f) return;

            _flashTimer -= Time.deltaTime;
            if (_flashTimer <= 0f)
            {
                // Clearing the block restores the material and keeps SRP batching for this renderer
                for (int i = 0; i < _renderers.Length; i++)
                    for (int m = 0; m < _colorIds[i].Length; m++)
                        _renderers[i].SetPropertyBlock(null, m);
                return;
            }

            float t = _flashTimer / _flashDuration; // 1 → 0
            for (int i = 0; i < _renderers.Length; i++)
            {
                for (int m = 0; m < _colorIds[i].Length; m++)
                {
                    int id = _colorIds[i][m];
                    if (id == -1) continue;
                    _renderers[i].GetPropertyBlock(_block, m);
                    _block.SetColor(id, Color.Lerp(_baseColors[i][m], _flashColor, t));
                    _renderers[i].SetPropertyBlock(_block, m);
                }
            }
        }
    }
}
