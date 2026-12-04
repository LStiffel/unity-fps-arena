using UnityEngine;
using UnityEngine.VFX;

namespace MyFPS.Combat
{
    /// <summary>
    /// VFX Graph needs compute shaders, which WebGL 2 doesn't have: there every VisualEffect silently draws nothing.
    /// When compute shaders are missing, <see cref="Apply"/> turns each VisualEffect under a prefab off and builds a
    /// small Shuriken particle system in its place, so the same prefabs work on every platform.
    /// On platforms with compute shaders nothing changes and the VFX Graphs are used as authored.
    /// </summary>
    public static class VfxFallback
    {
        public enum Style { MuzzleFlash, ImpactSparks }

        /// <summary>EditorPrefs key set by Tools > Web Build > Simulate Web Build, to try the web path in Play mode.</summary>
        public const string SimulateWebKey = "MyFPS.SimulateWebBuild";

        // Additive URP particle material in Assets/Resources, so the shader is always included in the build.
        private const string MaterialResource = "VfxFallbackAdditive";
        private static Material _material;

        public static bool Active
        {
            get
            {
#if UNITY_EDITOR
                if (UnityEditor.EditorPrefs.GetBool(SimulateWebKey, false)) return true;
#endif
                return !SystemInfo.supportsComputeShaders;
            }
        }

        /// <summary>
        /// Replaces every VisualEffect under <paramref name="root"/> by a particle fallback, if needed. Impact fallbacks
        /// play when their object is enabled, like VFX Graph's OnPlay initial event, so pooled objects replay on reuse.
        /// Returns the fallback of the first VisualEffect, or null when there is none or none is needed.
        /// </summary>
        public static ParticleSystem Apply(GameObject root, Style style)
        {
            if (!Active || root == null) return null;

            ParticleSystem first = null;
            foreach (VisualEffect vfx in root.GetComponentsInChildren<VisualEffect>(true))
            {
                vfx.enabled = false;
                if (vfx.TryGetComponent(out VFXRenderer vfxRenderer)) vfxRenderer.enabled = false;

                ParticleSystem ps = style == Style.MuzzleFlash
                    ? BuildMuzzleFlash(vfx.transform)
                    : BuildImpactSparks(vfx.transform);
                if (first == null) first = ps;
            }
            return first;
        }

        #region Builders

        // The flash prefabs fire along the VisualEffect's local +Z (see EnemyRifleShooter's rotation offset).
        private static ParticleSystem BuildMuzzleFlash(Transform parent)
        {
            // Core: two quick overlapping glows at the muzzle
            ParticleSystem core = NewSystem("MuzzleFlashFallback", parent, Quaternion.identity, playOnAwake: false);
            var main = core.main;
            main.duration = 0.1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.035f, 0.055f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.2f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.85f, 0.5f), new Color(1f, 0.55f, 0.15f));
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 8;
            SetBurst(core, 2);
            FadeOut(core, grow: 1.4f);

            // Tongue: short stretched flames out of the barrel
            ParticleSystem tongue = NewSystem("Tongue", core.transform, Quaternion.identity, playOnAwake: false);
            main = tongue.main;
            main.duration = 0.1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.03f, 0.05f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.08f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.8f, 0.4f), new Color(1f, 0.5f, 0.1f));
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 8;
            SetBurst(tongue, 3);
            SetCone(tongue, angle: 8f);
            FadeOut(tongue, grow: 1f);
            Stretch(tongue, lengthScale: 2.5f, velocityScale: 0.03f);

            // Sparks
            ParticleSystem sparks = NewSystem("Sparks", core.transform, Quaternion.identity, playOnAwake: false);
            main = sparks.main;
            main.duration = 0.1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.015f);
            main.startColor = new Color(1f, 0.75f, 0.35f);
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 16;
            SetBurst(sparks, 4, 7);
            SetCone(sparks, angle: 25f);
            FadeOut(sparks, grow: 1f);
            Stretch(sparks, lengthScale: 1f, velocityScale: 0.02f);

            return core;
        }

        // The impact VisualEffect sits on the decal, whose +Z points into the surface: sparks fly back out along -Z.
        private static ParticleSystem BuildImpactSparks(Transform parent)
        {
            Quaternion outOfSurface = Quaternion.Euler(0f, 180f, 0f);

            ParticleSystem sparks = NewSystem("ImpactFallback", parent, outOfSurface, playOnAwake: true);
            var main = sparks.main;
            main.duration = 0.2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.3f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.01f, 0.02f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.85f, 0.5f), new Color(1f, 0.55f, 0.2f));
            main.gravityModifier = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 16;
            SetBurst(sparks, 6, 10);
            SetCone(sparks, angle: 40f);
            FadeOut(sparks, grow: 1f);
            Stretch(sparks, lengthScale: 1f, velocityScale: 0.03f);

            // Small flash at the hit point
            ParticleSystem flash = NewSystem("Flash", sparks.transform, Quaternion.identity, playOnAwake: true);
            main = flash.main;
            main.duration = 0.1f;
            main.startLifetime = 0.05f;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.16f);
            main.startColor = new Color(1f, 0.75f, 0.4f, 0.8f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 2;
            SetBurst(flash, 1);
            FadeOut(flash, grow: 1.3f);

            return sparks;
        }

        #endregion

        #region Helpers

        private static ParticleSystem NewSystem(string name, Transform parent, Quaternion localRotation, bool playOnAwake)
        {
            var go = new GameObject(name);
            go.layer = parent.gameObject.layer; // the player's flash lives on the viewmodel layer
            go.transform.SetParent(parent, false);
            go.transform.localRotation = localRotation;

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); // most settings can only change while stopped

            var main = ps.main;
            main.loop = false;
            main.playOnAwake = playOnAwake;
            // Sizes are in world units whatever the (often odd) scale of the weapon hierarchy
            main.scalingMode = ParticleSystemScalingMode.Local;

            var emission = ps.emission;
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.enabled = false;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = GetMaterial();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        private static void SetBurst(ParticleSystem ps, int min, int max = -1)
        {
            if (max < min) max = min;
            ps.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)min, (short)max) });
        }

        private static void SetCone(ParticleSystem ps, float angle)
        {
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = angle;
            shape.radius = 0.005f;
        }

        private static void FadeOut(ParticleSystem ps, float grow)
        {
            var color = ps.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0f, 1f) });
            color.color = gradient;

            if (!Mathf.Approximately(grow, 1f))
            {
                var size = ps.sizeOverLifetime;
                size.enabled = true;
                size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, grow));
            }
        }

        private static void Stretch(ParticleSystem ps, float lengthScale, float velocityScale)
        {
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = lengthScale;
            renderer.velocityScale = velocityScale;
        }

        private static Material GetMaterial()
        {
            if (_material == null)
            {
                _material = Resources.Load<Material>(MaterialResource);
                if (_material == null)
                    Debug.LogError($"[VfxFallback] Missing Resources/{MaterialResource}.mat — fallback particles will render pink.");
            }
            return _material;
        }

        #endregion
    }
}
