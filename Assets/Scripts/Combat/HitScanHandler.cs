using System.Collections;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.Rendering.Universal;
using MyFPS.Combat;

namespace MyFPS.Weapons
{
    /// <summary>
    /// Executes hitscan raycasts, applies damage via IDamageable,
    /// and spawns hit VFX (decals, particles).
    /// Sits on the same GameObject as WeaponController.
    /// Call Initialize() when the weapon is equipped.
    /// </summary>
    public class HitscanHandler : MonoBehaviour
    {
        [SerializeField] private int defaultPoolSize = 10;
        [SerializeField] private int maxPoolSize = 30;

        [Header("Trail")]
        // Same tracer as enemy shots — assign a LineRenderer template using the BulletTrail material
        [SerializeField] private BulletTrail _trail = new BulletTrail();

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private bool _warnedMissingColor;

        private ObjectPool<GameObject> decalPool;
        private ObjectPool<GameObject> particlePool;

        // Cached so each shot doesn't allocate new yield instructions (GC spikes)
        private static readonly WaitForSeconds DecalLifetime = new WaitForSeconds(10f);
        private static readonly WaitForSeconds ParticleLifetime = new WaitForSeconds(2f);
        private static readonly WaitForSeconds WarmUpDelay = new WaitForSeconds(0.1f);

        /// <summary>
        /// Call this from WeaponController when the weapon is equipped.
        /// Creates and warms up the object pools.
        /// </summary>
        public void Initialize(WeaponData data)
        {
            _trail.Init();

            if (data.bulletHolePrefab != null)
            {
                decalPool = new ObjectPool<GameObject>(
                    createFunc:      () => CreateDecal(data),
                    actionOnGet:     obj => obj.SetActive(true),
                    actionOnRelease: obj =>
                    {
                        obj.SetActive(false);
                        obj.transform.SetParent(null);
                    },
                    actionOnDestroy: obj => Destroy(obj),
                    collectionCheck: false,
                    defaultCapacity: defaultPoolSize,
                    maxSize:         maxPoolSize
                );
            }

            if (data.hitParticlePrefab != null)
            {
                particlePool = new ObjectPool<GameObject>(
                    createFunc:      () => Instantiate(data.hitParticlePrefab),
                    actionOnGet:     obj => obj.SetActive(true),
                    actionOnRelease: obj => obj.SetActive(false),
                    actionOnDestroy: obj => Destroy(obj),
                    collectionCheck: false,
                    defaultCapacity: defaultPoolSize,
                    maxSize:         maxPoolSize
                );
            }

            WarmUp();
        }

        /// <summary>
        /// Instantiates a pooled decal and tints it once. DecalProjector isn't a Renderer and
        /// doesn't support MaterialPropertyBlocks, so each pooled decal gets its own material copy.
        /// </summary>
        private GameObject CreateDecal(WeaponData data)
        {
            GameObject decal = Instantiate(data.bulletHolePrefab);

            // WebGL: swap the impact VFX Graph for particles that play when the pool enables the decal.
            // Start inactive so a freshly created decal plays too on its first Get.
            if (VfxFallback.Apply(decal, VfxFallback.Style.ImpactSparks) != null)
                decal.SetActive(false);

            if (decal.TryGetComponent(out DecalProjector projector) && projector.material != null)
            {
                if (projector.material.HasColor(BaseColorId))
                {
                    projector.material = new Material(projector.material);
                    projector.material.SetColor(BaseColorId, data.bulletHoleColor);
                }
                else if (!_warnedMissingColor)
                {
                    _warnedMissingColor = true;
                    Debug.LogWarning($"[HitscanHandler] Decal shader '{projector.material.shader.name}' has no _BaseColor property — bulletHoleColor ignored.");
                }
            }

            return decal;
        }

        private void WarmUp()
        {
            if (decalPool != null)
            {
                var decals = new GameObject[defaultPoolSize];
                for (int i = 0; i < defaultPoolSize; i++) decals[i] = decalPool.Get();
                for (int i = 0; i < defaultPoolSize; i++) decalPool.Release(decals[i]);
            }

            if (particlePool != null)
            {
                var particles = new GameObject[defaultPoolSize];
                for (int i = 0; i < defaultPoolSize; i++) particles[i] = particlePool.Get();
                for (int i = 0; i < defaultPoolSize; i++) particlePool.Release(particles[i]);
            }
        }
        /// <summary>
        /// Shows one pooled decal in empty space in front of the camera for a few frames, so its
        /// shader gets compiled during load instead of on the first hit. Nothing is visible
        /// unless a surface happens to be inside the decal's tiny projection box.
        /// </summary>
        public void WarmUpDecal(Transform cam)
        {
            if (decalPool == null) return;

            GameObject decal = decalPool.Get();
            decal.transform.SetPositionAndRotation(
                cam.position + cam.forward * 0.5f, cam.rotation);
            StartCoroutine(ReleaseAfterDelay(decal, decalPool, WarmUpDelay));
        }

        /// <summary>
        /// Fire a hitscan ray from origin in direction, using settings from data.
        /// The tracer is drawn from trailStart (the muzzle) to wherever the ray ends up.
        /// Called by WeaponController — never call directly from input.
        /// </summary>
        public void Fire(Vector3 origin, Vector3 direction, WeaponData data, Vector3 trailStart)
        {
            if (!Physics.Raycast(origin, direction, out RaycastHit hit,
                data.range, data.hitLayers, QueryTriggerInteraction.Ignore))
            {
                _trail.Show(this, trailStart, origin + direction * data.range);
                return;
            }

            _trail.Show(this, trailStart, hit.point);
            ApplyDamage(hit, data);
            SpawnHitEffects(hit, data);
        }

        private void ApplyDamage(RaycastHit hit, WeaponData data)
        {
            float dmg = data.damage;

            // Check for hitbox first (enemy limbs) — headshots etc. come from the Hitbox's own multiplier
            if (hit.collider.TryGetComponent(out Hitbox hitbox))
            {
                if (hitbox.TryApplyDamage(dmg, hit.point, hit.normal, out bool killed))
                    HitFeedback.Raise(killed ? HitType.Kill : hitbox.IsHead ? HitType.Head : HitType.Body, hit.point);
                return;
            }

            if (hit.collider.TryGetComponent(out HealthComponent health))
            {
                if (health.TryApplyDamage(dmg, hit.point, hit.normal, out bool killed))
                    HitFeedback.Raise(killed ? HitType.Kill : HitType.Body, hit.point);
                return;
            }

            if (hit.collider.TryGetComponent(out IDamageable damageable))
                damageable.TakeDamage(dmg, hit.point, hit.normal);
        }

        private void SpawnHitEffects(RaycastHit hit, WeaponData data)
        {
            // Bullet hole decal — use URP Decal Projector prefab
            if (data.bulletHolePrefab != null)
            {
                Vector3 decalPos = hit.point + hit.normal * 0.001f;
                Quaternion decalRot = Quaternion.LookRotation(-hit.normal);

                GameObject decal = decalPool.Get();
                decal.transform.SetPositionAndRotation(decalPos, decalRot);
                decal.transform.SetParent(hit.collider.transform);

                StartCoroutine(ReleaseAfterDelay(decal, decalPool, DecalLifetime));
            }

            // Hit particle VFX
            if (data.hitParticlePrefab != null)
            {
                GameObject particle = particlePool.Get();
                particle.transform.SetPositionAndRotation(
                    hit.point, Quaternion.LookRotation(hit.normal));

                StartCoroutine(ReleaseAfterDelay(particle, particlePool, ParticleLifetime));
            }
        }

        private IEnumerator ReleaseAfterDelay(
            GameObject obj, ObjectPool<GameObject> pool, WaitForSeconds delay)
        {
            yield return delay;

            if (obj != null)
                pool.Release(obj);
        }
    }
}