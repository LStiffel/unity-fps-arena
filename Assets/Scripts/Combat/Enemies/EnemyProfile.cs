using UnityEngine;

namespace MyFPS.Combat
{
    /// <summary>
    /// Every gameplay number for one enemy type / difficulty tier. Harder fights and new enemy types are new
    /// profile assets, not code changes. Assigned on the Enemy component.
    /// </summary>
    [CreateAssetMenu(fileName = "EnemyProfile", menuName = "Combat/Enemy Profile")]
    public class EnemyProfile : ScriptableObject
    {
        [Header("Health")]
        [SerializeField] private float _maxHealth = 100f;

        [Header("Weapon")]
        [SerializeField] private float _fireRate = 2f; // shots per second
        [SerializeField] private float _damage = 10f;
        [SerializeField] private AnimationCurve _damageFalloff = AnimationCurve.Linear(0f, 1f, 100f, 0.3f);
        [SerializeField, Min(1)] private int _magazineSize = 12;
        // Multiplier on the reload animation speed: 2 = reloads in half the time.
        [SerializeField, Min(0.1f)] private float _reloadSpeed = 1f;

        [Header("Accuracy")]
        // Hit chance (0-1) by distance to the target, before modifiers.
        [SerializeField] private AnimationCurve _hitChanceByDistance = AnimationCurve.Linear(0f, 0.6f, 40f, 0.2f);
        // Seconds after spotting the target before reaching full accuracy — first shots are mostly warnings.
        // Restarts every time the enemy loses and regains sight of the target.
        [SerializeField] private float _aimSettleTime = 2f;
        [SerializeField, Range(0f, 1f)] private float _firstShotHitChanceMultiplier = 0.2f;
        // Hit chance multiplier when the target moves at _referenceSpeed or faster.
        [SerializeField, Range(0f, 1f)] private float _movingTargetHitChanceMultiplier = 0.5f;
        [SerializeField] private float _referenceSpeed = 8f; // m/s, roughly player sprint speed
        // Hit chance multiplier while the enemy itself is moving (backing off).
        [SerializeField, Range(0f, 1f)] private float _shootingWhileMovingHitChanceMultiplier = 0.6f;

        [Header("Movement")]
        [SerializeField] private float _runSpeed = 3.5f;
        // Keep close to the aimed walk clips' speed (1.4 m/s) so the feet don't slide.
        [SerializeField] private float _backOffSpeed = 1.4f;

        [Header("Engagement")]
        // Firing positions are picked in this distance ring around the target.
        [SerializeField] private Vector2 _preferredDistance = new Vector2(10f, 20f);
        // Closer than this, the enemy walks backward while still shooting.
        [SerializeField] private float _tooCloseDistance = 6f;
        // Closer than this, the target is too close to aim at: the enemy holds its last aim and keeps backing off.
        [SerializeField] private float _pointBlankDistance = 1.2f;
        // Further than this, the enemy stops shooting and moves closer.
        [SerializeField] private float _maxEngageDistance = 30f;
        // Seconds without line of sight before giving up the spot and repositioning.
        // Stops the enemy running off when the player briefly passes behind a pillar.
        [SerializeField] private float _lostSightDelay = 0.5f;
        // Minimum gap between firing positions of different enemies, so they don't bunch up.
        [SerializeField] private float _spacing = 3f;
        [SerializeField] private float _eyeHeight = 1.5f;

        public float MaxHealth => _maxHealth;

        public float FireRate => _fireRate;
        public float Damage => _damage;
        public AnimationCurve DamageFalloff => _damageFalloff;
        public int MagazineSize => _magazineSize;
        public float ReloadSpeed => _reloadSpeed;

        public AnimationCurve HitChanceByDistance => _hitChanceByDistance;
        public float AimSettleTime => _aimSettleTime;
        public float FirstShotHitChanceMultiplier => _firstShotHitChanceMultiplier;
        public float MovingTargetHitChanceMultiplier => _movingTargetHitChanceMultiplier;
        public float ReferenceSpeed => _referenceSpeed;
        public float ShootingWhileMovingHitChanceMultiplier => _shootingWhileMovingHitChanceMultiplier;

        public float RunSpeed => _runSpeed;
        public float BackOffSpeed => _backOffSpeed;

        public Vector2 PreferredDistance => _preferredDistance;
        public float TooCloseDistance => _tooCloseDistance;
        public float PointBlankDistance => _pointBlankDistance;
        public float MaxEngageDistance => _maxEngageDistance;
        public float LostSightDelay => _lostSightDelay;
        public float Spacing => _spacing;
        public float EyeHeight => _eyeHeight;

        private void OnValidate()
        {
            _preferredDistance.y = Mathf.Max(_preferredDistance.x, _preferredDistance.y);
            _tooCloseDistance = Mathf.Min(_tooCloseDistance, _preferredDistance.x);
            _pointBlankDistance = Mathf.Clamp(_pointBlankDistance, 0f, _tooCloseDistance);
            _maxEngageDistance = Mathf.Max(_maxEngageDistance, _preferredDistance.y);
        }
    }
}
