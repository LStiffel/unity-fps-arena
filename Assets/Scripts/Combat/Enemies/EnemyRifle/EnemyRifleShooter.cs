using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;
using UnityEngine.VFX;

namespace MyFPS.Combat
{
    /// <summary>
    /// Handles enemy rifle firing — raycast hitscan from muzzle with a LineRenderer bullet trail.
    /// Accuracy works like most shooter AIs: each shot first rolls hit/miss, then aims either at the
    /// target's body or at a point just outside it, so misses are visible near-misses instead of random noise.
    /// Gameplay numbers (fire rate, damage, magazine, accuracy) come from the EnemyProfile via ApplyProfile().
    /// </summary>
    public class EnemyRifleShooter : MonoBehaviour
    {
        [Header("Firing")]
        [SerializeField] private Transform _muzzleTransform;
        // Optional VFX Graph prefab, spawned once under the muzzle and replayed on every shot.
        [SerializeField] private GameObject _muzzleFlashPrefab;
        // The player flash prefab is authored for the viewmodel's muzzle axes; this re-aligns it with _muzzleTransform.forward.
        [SerializeField] private Vector3 _muzzleFlashRotationOffset = new Vector3(0f, 90f, 0f);

        [Header("Aim")]
        // Extra distance (m) beyond the target's collider that a missed shot passes by.
        [SerializeField] private Vector2 _missMargin = new Vector2(0.2f, 1f);
        // Don't fire while the muzzle is further than this from the target (still turning to aim).
        [SerializeField] private float _maxAimAngle = 20f;

        [Header("Raycast")]
        [SerializeField] private float _maxRange = 100f;
        // Must include the environment (walls, cover) as well as the player, otherwise shots pass through walls.
        // Exclude the enemy's own layer so it doesn't hit itself.
        [FormerlySerializedAs("_playerLayer")]
        [SerializeField] private LayerMask _hitLayers;
        // Off: bullets are still stopped by other enemies, but don't hurt them.
        [SerializeField] private bool _friendlyFire;

        [Header("Impact")]
        // Spawned where a shot hits the environment (not on characters). Both optional.
        [SerializeField] private GameObject _impactDecalPrefab;
        [SerializeField] private GameObject _impactParticlePrefab;
        [SerializeField] private float _impactDecalLifetime = 10f;
        [SerializeField] private float _impactParticleLifetime = 2f;

        [Header("Trail")]
        // Template only — each shot gets its own copy so rapid fire doesn't fight over a single line.
        [SerializeField] private LineRenderer _bulletTrail;
        [SerializeField] private float _bulletSpeed = 200f; // Fast, but still readable
        [SerializeField] private float _trailLength = 5f; // How long the "streak" is — longer + faster reads as a real round
        [SerializeField] private float _trailWidth = 0.035f; // Includes the glow — the hot core is about a quarter of this
        [SerializeField] private Color _trailColor = new Color(1f, 0.75f, 0.4f); // Glow tint; the core is always white-hot
        [SerializeField] private float _trailFadeTime = 0.06f; // Fades out after reaching the end

        [Header("Debug")]
        [SerializeField] private bool _logShots;

        // Own speed above this counts as shooting on the move.
        private const float MovingSpeedThreshold = 0.3f;

        private static readonly int FireHash = Animator.StringToHash("Fire");
        private Animator _animator;
        private NavMeshAgent _agent;
        private EnemyProfile _profile;
        private float _nextFireTime;
        private int _ammo;

        private Transform _target;
        private Transform _targetRoot;
        private Collider _targetCollider;
        private float _engageStartTime;
        private Vector3 _lastTargetPosition;
        private float _targetSpeed;

        private BulletTrail _trail;
        private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];
        private VisualEffect _muzzleFlashVFX;
        private ParticleSystem _muzzleFlashFallback; // used instead of the VFX Graph where it can't run (WebGL)
        private Transform _muzzleFlashTransform;

        void Awake()
        {
            _animator = GetComponentInChildren<Animator>();
            _agent = GetComponent<NavMeshAgent>();
            _trail = new BulletTrail(_bulletTrail, _bulletSpeed, _trailLength, _trailWidth, _trailColor, _trailFadeTime);
            _trail.Init();

            if (_muzzleFlashPrefab != null && _muzzleTransform != null)
            {
                GameObject flash = Instantiate(_muzzleFlashPrefab, _muzzleTransform);
                _muzzleFlashTransform = flash.transform;
                _muzzleFlashFallback = VfxFallback.Apply(flash, VfxFallback.Style.MuzzleFlash);
                if (_muzzleFlashFallback == null)
                {
                    _muzzleFlashVFX = flash.GetComponentInChildren<VisualEffect>();
                    if (_muzzleFlashVFX != null) _muzzleFlashVFX.Stop(); // don't play on spawn
                }
            }
        }

        public int Ammo => _ammo;
        public bool IsMagazineEmpty => _ammo <= 0;

        /// <summary>Sets the gameplay stats and fills the magazine.</summary>
        public void ApplyProfile(EnemyProfile profile)
        {
            _profile = profile;
            Refill();
        }

        public void SetTarget(Transform target)
        {
            _target = target;
            _targetRoot = target != null ? target.root : null;
            _targetCollider = target != null ? target.GetComponentInChildren<Collider>() : null;
            _lastTargetPosition = target != null ? target.position : Vector3.zero;
            _targetSpeed = 0f;
        }

        /// <summary>Restarts the aim warm-up. Call when the target is (re)spotted.</summary>
        public void BeginEngagement()
        {
            _engageStartTime = Time.time;
        }

        public void Refill()
        {
            _ammo = _profile != null ? _profile.MagazineSize : 0;
        }

        /// <summary>
        /// True if nothing blocks a shot from <paramref name="origin"/> to the target's body. Other enemies block
        /// too, since friendly shots are stopped by them. Also used to rate candidate firing positions.
        /// </summary>
        public bool HasLineOfSight(Vector3 origin)
        {
            if (_target == null) return false;

            Vector3 toTarget = GetTargetCenter() - origin;
            float distance = toTarget.magnitude;
            if (distance > _maxRange) return false;
            if (distance < 0.01f) return true;

            if (!TryRaycast(origin, toTarget / distance, distance, out RaycastHit hit)) return true;
            return hit.collider.transform.IsChildOf(_targetRoot);
        }

        void Update()
        {
            if (_target == null || Time.deltaTime <= 0f) return;

            // Tracked here rather than read from CharacterController.velocity, which only reflects the last Move() call
            Vector3 position = _target.position;
            Vector3 delta = position - _lastTargetPosition;
            delta.y = 0f; // jumping/falling shouldn't count as dodging
            _targetSpeed = Mathf.Lerp(_targetSpeed, delta.magnitude / Time.deltaTime, 10f * Time.deltaTime);
            _lastTargetPosition = position;
        }

        public void TryFire()
        {
            if (_target == null || _profile == null || _ammo <= 0 || Time.time < _nextFireTime) return;

            Vector3 toTarget = GetTargetCenter() - _muzzleTransform.position;
            if (Vector3.Angle(_muzzleTransform.forward, toTarget) > _maxAimAngle) return;

            _nextFireTime = Time.time + 1f / _profile.FireRate;
            _ammo--;

            _animator.SetTrigger(FireHash);
            Fire();
        }

        private void Fire()
        {
            Vector3 origin = _muzzleTransform.position;

            float hitChance = GetHitChance(Vector3.Distance(origin, GetTargetCenter()));
            bool shouldHit = Random.value < hitChance;
            Vector3 aimPoint = shouldHit ? GetHitPoint() : GetMissPoint(origin);

            if (_logShots)
                Debug.Log($"{name} shot: {(shouldHit ? "HIT" : "miss")} (chance {hitChance:P0}, target speed {_targetSpeed:F1} m/s)");

            Vector3 direction = (aimPoint - origin).normalized;
            Vector3 endPoint = origin + direction * _maxRange;

            // A planned hit can still be blocked by cover, and a miss continues on to hit whatever is behind the target
            if (TryRaycast(origin, direction, _maxRange, out RaycastHit hit))
            {
                endPoint = hit.point;

                float distanceFactor = _profile.DamageFalloff.Evaluate(hit.distance);
                float finalDamage = _profile.Damage * distanceFactor;
                bool isEnemy = hit.collider.GetComponentInParent<Enemy>() != null;

                if (hit.collider.TryGetComponent(out Hitbox hitbox))
                {
                    if (_friendlyFire || !isEnemy)
                        hitbox.TakeDamage(finalDamage, hit.point, hit.normal);
                }
                else if (hit.collider.TryGetComponent(out IDamageable damageable))
                {
                    if (_friendlyFire || !isEnemy)
                        damageable.TakeDamage(finalDamage, hit.point, hit.normal);
                }
                else if (!isEnemy)
                {
                    SpawnImpact(hit);
                }
            }

            _trail.Show(this, origin, endPoint);
            if (_muzzleFlashTransform != null)
            {
                // Set every shot so the offset can be tuned live in Play mode
                _muzzleFlashTransform.localRotation = Quaternion.Euler(_muzzleFlashRotationOffset);
                if (_muzzleFlashFallback != null)
                {
                    _muzzleFlashFallback.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    _muzzleFlashFallback.Play(true);
                }
                else if (_muzzleFlashVFX != null)
                {
                    _muzzleFlashVFX.Play();
                }
            }
        }

        /// <summary>
        /// Nearest hit along the ray, skipping this enemy's own colliders — enemies share the Default layer
        /// with walls, so the layer mask alone can't keep the shot from hitting the shooter's own body.
        /// </summary>
        private bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit nearest)
        {
            int count = Physics.RaycastNonAlloc(origin, direction, _hitBuffer, maxDistance, _hitLayers, QueryTriggerInteraction.Ignore);

            nearest = default;
            float nearestDistance = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (hit.distance < nearestDistance && !hit.collider.transform.IsChildOf(transform))
                {
                    nearest = hit;
                    nearestDistance = hit.distance;
                }
            }
            return nearestDistance < float.MaxValue;
        }

        private void SpawnImpact(RaycastHit hit)
        {
            if (_impactDecalPrefab != null)
            {
                GameObject decal = Instantiate(_impactDecalPrefab,
                    hit.point + hit.normal * 0.001f, Quaternion.LookRotation(-hit.normal), hit.collider.transform);
                Destroy(decal, _impactDecalLifetime);
            }

            if (_impactParticlePrefab != null)
            {
                GameObject particle = Instantiate(_impactParticlePrefab, hit.point, Quaternion.LookRotation(hit.normal));
                Destroy(particle, _impactParticleLifetime);
            }
        }

        private float GetHitChance(float distance)
        {
            float chance = _profile.HitChanceByDistance.Evaluate(distance);

            float settleTime = _profile.AimSettleTime;
            float settle = settleTime > 0f ? Mathf.Clamp01((Time.time - _engageStartTime) / settleTime) : 1f;
            chance *= Mathf.Lerp(_profile.FirstShotHitChanceMultiplier, 1f, settle);

            float referenceSpeed = _profile.ReferenceSpeed;
            float speedFactor = referenceSpeed > 0f ? Mathf.Clamp01(_targetSpeed / referenceSpeed) : 0f;
            chance *= Mathf.Lerp(1f, _profile.MovingTargetHitChanceMultiplier, speedFactor);

            if (_agent != null && _agent.velocity.sqrMagnitude > MovingSpeedThreshold * MovingSpeedThreshold)
                chance *= _profile.ShootingWhileMovingHitChanceMultiplier;

            return Mathf.Clamp01(chance);
        }

        /// <summary>
        /// The point shots are aimed around (the target's body center). EnemySpineAim aims the rifle at it too,
        /// so what the player sees matches where the bullets go.
        /// </summary>
        public Vector3 GetAimPoint() => _target != null ? GetTargetCenter() : _muzzleTransform.position + _muzzleTransform.forward;

        private Vector3 GetTargetCenter()
        {
            return _targetCollider != null ? _targetCollider.bounds.center : _target.position;
        }

        private Vector3 GetTargetExtents()
        {
            // Fallback roughly matches a standing CharacterController (radius 0.5, height 2)
            return _targetCollider != null ? _targetCollider.bounds.extents : new Vector3(0.5f, 1f, 0.5f);
        }

        /// <summary>
        /// A random point on the inner part of the target's body, so hits don't all land dead center.
        /// </summary>
        private Vector3 GetHitPoint()
        {
            Vector3 extents = GetTargetExtents() * 0.5f;
            Vector3 offset = new Vector3(
                Random.Range(-extents.x, extents.x),
                Random.Range(-extents.y, extents.y),
                Random.Range(-extents.z, extents.z));
            return GetTargetCenter() + offset;
        }

        /// <summary>
        /// A point just outside the target's silhouette, as seen from the muzzle: beside or above it, never below,
        /// so the trail visibly whizzes past the player instead of disappearing into the floor at their feet.
        /// </summary>
        private Vector3 GetMissPoint(Vector3 origin)
        {
            Vector3 center = GetTargetCenter();
            Vector3 extents = GetTargetExtents();

            Vector3 forward = (center - origin).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            if (right.sqrMagnitude < 0.001f) right = Vector3.right; // shooting straight up/down
            Vector3 up = Vector3.Cross(forward, right);

            // Angle on the silhouette ellipse: 0 = right, 90 = above, 180 = left
            float angle = Random.Range(-20f, 200f) * Mathf.Deg2Rad;
            float margin = Random.Range(_missMargin.x, _missMargin.y);
            float horizontalRadius = Mathf.Max(extents.x, extents.z) + margin;
            float verticalRadius = extents.y + margin;

            return center + right * (Mathf.Cos(angle) * horizontalRadius) + up * (Mathf.Sin(angle) * verticalRadius);
        }
    }
}
