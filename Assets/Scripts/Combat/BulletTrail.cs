using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace MyFPS.Combat
{
    /// <summary>
    /// Tracer streak for hitscan shots: a LineRenderer segment flies from start to end, then fades at the impact.
    /// Shared by the player's HitscanHandler and enemy shooters so every gun's shots look the same.
    /// The look (hot white core, colored soft glow, tapered tail, additive HDR so bloom catches it) is
    /// generated at runtime, so the template only needs a URP Particles/Unlit material.
    /// </summary>
    [System.Serializable]
    public class BulletTrail
    {
        // Template only — each shot gets its own copy so rapid fire doesn't fight over a single line.
        // Needs a URP Particles/Unlit material (e.g. BulletTrail); it's copied and set up as additive at runtime.
        [SerializeField] private LineRenderer _template;
        [SerializeField] private float _bulletSpeed = 200f; // Fast, but still readable
        [SerializeField] private float _trailLength = 5f; // How long the "streak" is — longer + faster reads as a real round
        [SerializeField] private float _trailWidth = 0.035f; // Includes the glow — the hot core is about a quarter of this
        [SerializeField] private Color _trailColor = new Color(1f, 0.75f, 0.4f); // Glow tint; the core is always white-hot
        [SerializeField] private float _trailFadeTime = 0.06f; // Fades out after reaching the end
        // HDR brightness multiplier. Only useful with Bloom (intensity > 0) on the camera's volume — without it,
        // anything above 1 just clips to flat white and the soft edges turn into hard blocks.
        [SerializeField] private float _glowIntensity = 1f;
        // Tail width relative to the head, so the streak tapers like a moving round
        [SerializeField, Range(0f, 1f)] private float _tailWidth = 0.1f;

        private const int TextureLength = 128; // Enough resolution along the streak for the rounded nose
        // Fraction of the streak used to round off the head
        private const float NoseLength = 0.08f;
        private const int TextureWidth = 32;

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
        private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");

        private readonly Stack<LineRenderer> _pool = new Stack<LineRenderer>();
        private bool _initialized;

        public BulletTrail() { }

        public BulletTrail(LineRenderer template, float bulletSpeed, float trailLength, float trailWidth,
            Color trailColor, float trailFadeTime)
        {
            _template = template;
            _bulletSpeed = bulletSpeed;
            _trailLength = trailLength;
            _trailWidth = trailWidth;
            _trailColor = trailColor;
            _trailFadeTime = trailFadeTime;
        }

        /// <summary>
        /// Hides the template so it never renders as a stray line, and gives it the tracer material and shape.
        /// Copies are instantiated from the template, so they inherit both.
        /// </summary>
        public void Init()
        {
            if (_template == null || _initialized) return;
            _initialized = true; // Initialize() can run again on re-equip; don't stack materials

            _template.enabled = false;
            _template.textureMode = LineTextureMode.Stretch; // U runs tail (0) → head (1)
            _template.alignment = LineAlignment.View;
            _template.numCapVertices = 0;
            _template.widthCurve = AnimationCurve.Linear(0f, _tailWidth, 1f, 1f);
            _template.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _template.receiveShadows = false;

            if (_template.sharedMaterial != null)
                _template.sharedMaterial = CreateMaterial(_template.sharedMaterial);
        }

        /// <summary>Plays one tracer from start to end. Coroutine runs on <paramref name="owner"/>.</summary>
        public void Show(MonoBehaviour owner, Vector3 start, Vector3 end)
        {
            if (_template == null) return;
            owner.StartCoroutine(ShowRoutine(start, end));
        }

        private Material CreateMaterial(Material source)
        {
            var material = new Material(source) { name = source.name + " (Tracer)" };

            // Additive: overlapping tracers and the glow add light instead of painting a solid strip
            material.SetFloat(SrcBlendId, (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetFloat(DstBlendId, (float)UnityEngine.Rendering.BlendMode.One);
            material.SetFloat(ZWriteId, 0f);

            material.SetTexture(BaseMapId, CreateTexture());
            // Scale RGB only: multiplying alpha too would make even the faint edges of the glow fully opaque
            material.SetColor(BaseColorId, new Color(_glowIntensity, _glowIntensity, _glowIntensity, 1f));
            return material;
        }

        /// <summary>
        /// Across the width: a narrow white-hot core inside a soft tinted glow, so the line reads as round instead
        /// of a flat ribbon. Along the length: fades in from the tail and swells into a bright head.
        /// </summary>
        private Texture2D CreateTexture()
        {
            var texture = new Texture2D(TextureLength, TextureWidth, TextureFormat.RGBA32, false)
            {
                name = "BulletTrail (Generated)",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            var pixels = new Color[TextureLength * TextureWidth];
            for (int y = 0; y < TextureWidth; y++)
            {
                // 0 at the center line, 1 at the edges
                float across = Mathf.Abs(y / (TextureWidth - 1f) * 2f - 1f);

                for (int x = 0; x < TextureLength; x++)
                {
                    float along = x / (TextureLength - 1f);

                    // Rounded nose: over the front of the streak the profile closes like an ellipse, so the head
                    // ends in a point instead of a flat edge perpendicular to the flight direction
                    float noseT = Mathf.Clamp01((along - (1f - NoseLength)) / NoseLength);
                    float nose = Mathf.Sqrt(1f - noseT * noseT);

                    // Core gets wider toward the head, giving the streak a "bullet" at its front
                    float coreRadius = Mathf.Lerp(0.12f, 0.25f, along * along) * nose;
                    float core = coreRadius > 0f ? 1f - Smoothstep(0f, coreRadius, across) : 0f;
                    float glowRadius = Mathf.Max(nose, 0.001f);
                    float glowAcross = across / glowRadius;
                    float glow = glowAcross < 1f ? Mathf.Exp(-glowAcross * glowAcross * 5f) * (1f - glowAcross) : 0f;

                    float lengthFade = Smoothstep(0f, 1f, along);

                    Color color = Color.Lerp(_trailColor, Color.white, core);
                    color.a = Mathf.Clamp01(Mathf.Max(core, glow * 0.5f)) * lengthFade;
                    pixels[y * TextureLength + x] = color;
                }
            }

            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>
        /// Shader-style smoothstep: 0 at edge0, 1 at edge1. Not Mathf.SmoothStep, which interpolates between
        /// its first two arguments instead — using it here made the whole texture nearly opaque (solid squares).
        /// </summary>
        private static float Smoothstep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private LineRenderer GetTrail()
        {
            LineRenderer trail = _pool.Count > 0
                ? _pool.Pop()
                : Object.Instantiate(_template, _template.transform.parent);
            trail.useWorldSpace = true;
            trail.positionCount = 2;
            return trail;
        }

        private IEnumerator ShowRoutine(Vector3 start, Vector3 end)
        {
            LineRenderer trail = GetTrail();
            trail.widthMultiplier = _trailWidth;
            SetTrailAlpha(trail, 1f);
            trail.SetPosition(0, start);
            trail.SetPosition(1, start);
            trail.enabled = true;

            float distance = Vector3.Distance(start, end);
            float traveled = 0f;

            // Head flies to the end point with a streak of _trailLength behind it
            while (traveled < distance)
            {
                traveled += _bulletSpeed * Time.deltaTime;

                float headT = distance > 0f ? Mathf.Min(1f, traveled / distance) : 1f;
                float tailT = distance > 0f ? Mathf.Max(0f, (traveled - _trailLength) / distance) : 1f;

                trail.SetPosition(0, Vector3.Lerp(start, end, tailT));
                trail.SetPosition(1, Vector3.Lerp(start, end, headT));

                yield return null;
            }

            // Then the last streak fades out at the impact
            trail.SetPosition(1, end);
            for (float t = 0f; t < _trailFadeTime; t += Time.deltaTime)
            {
                SetTrailAlpha(trail, 1f - t / _trailFadeTime);
                yield return null;
            }

            trail.enabled = false;
            _pool.Push(trail);
        }

        /// <summary>
        /// Color and the tail-to-head taper live in the texture, so vertex colors only carry the fade-out.
        /// </summary>
        private void SetTrailAlpha(LineRenderer trail, float alpha)
        {
            Color color = new Color(1f, 1f, 1f, alpha);
            trail.startColor = color;
            trail.endColor = color;
        }
    }
}
