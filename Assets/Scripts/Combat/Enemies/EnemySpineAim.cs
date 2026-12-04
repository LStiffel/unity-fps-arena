using System;
using UnityEngine;

namespace MyFPS.Combat
{
    /// <summary>
    /// Manually rotates a spine bone to aim at a target.
    /// Runs after Animation Rigging (Script Execution Order: +1000)
    /// so it never gets stomped by the constraint solver.
    ///
    /// The aim is measured from the pivot (the point on the rifle's axis closest to the spine bone), not from the
    /// muzzle: the muzzle sits well in front of the spine, so measuring from it overshoots and flips up close.
    /// </summary>
    public class EnemySpineAim : MonoBehaviour
    {
        // Below this flat distance (m) the direction to the target is too unstable to use.
        private const float MinFlatDistance = 0.05f;

        [Header("Bones")]
        [SerializeField] private Transform _aimTransform;  // muzzle or gun tip
        [SerializeField] private Transform _spineBone;     // bone to rotate

        [Header("Target")]
        [SerializeField] private Transform _targetTransform;

        [Header("Config")]
        [SerializeField] private float _blendSpeed = 5f;
        // Most the spine twists left/right before the rifle is up. The body turn covers anything beyond this.
        [SerializeField] private float _maxYawCorrection = 60f;
        // Most the rifle tilts up or down from level (degrees), so the torso doesn't fold over a target right below.
        // Keep it well above the angles of normal shots (a target 1 m lower at 2 m is about 27°).
        [SerializeField] private float _verticalLimit = 45f;
        // Largest correction one solve step can apply (degrees). Stops the spine flipping when the target ends up
        // beside or behind the rifle: the body turn catches up instead.
        [SerializeField] private float _maxAimCorrection = 75f;
        [SerializeField, Min(1)] private int _iterations = 3;

        [Header("Body Turn")]
        // The body turns once the target is more than this many degrees off. The spine twist covers the rest.
        [SerializeField] private float _horizontalLimit = 20f;
        [SerializeField] private float _bodyTurnSpeed = 360f; // degrees per second
        // Up close the same sidestep is a much bigger angle, so the body turns earlier and faster.
        [SerializeField] private float _closeHorizontalLimit = 5f;
        [SerializeField] private float _closeBodyTurnSpeed = 900f;
        // Flat distance (m): at or under x the close values apply, at or over y the normal ones.
        [SerializeField] private Vector2 _closeTurnRange = new Vector2(1f, 4f);

        [Header("Point Blank")]
        // Past PointBlankDistance, the held pitch fades back to the live pitch over this distance (m).
        [SerializeField] private float _pointBlankBlend = 0.5f;

        [Header("Debug")]
        // Red: where the rifle points. Green: pivot to aim point. Yellow: point blank, holding the aim.
        [SerializeField] private bool _drawDebug;

        private Transform _body;
        private float _currentWeight;
        private float _targetWeight;
        private float _currentPitchWeight;
        private float _targetPitchWeight;
        // Last pitch (degrees, + = up) used outside point blank, held while the target is too close to aim at.
        private float _heldPitch;
        private float _lastLivePitch;

        public Transform Target
        {
            get => _targetTransform;
            set => _targetTransform = value;
        }

        /// <summary>
        /// Where to aim, in world space. Enemy points this at the shooter's aim point so the rifle points where
        /// the bullets go. Null: aims at the target's position.
        /// </summary>
        public Func<Vector3> AimPointProvider { get; set; }

        /// <summary>Closer than this (flat, m), the up/down aim is held instead of following the target.</summary>
        public float PointBlankDistance { get; set; } = 1.2f;

        /// <summary>True once the aim has fully blended in.</summary>
        public bool IsFullyAimed => _currentWeight >= 1f && _currentPitchWeight >= 1f;

        /// <summary>Starts or stops tracking the target: turns the body and twists the spine left/right.</summary>
        public void SetAiming(bool aiming)
        {
            _targetWeight = aiming ? 1f : 0f;
            if (!aiming) _targetPitchWeight = 0f;
        }

        /// <summary>
        /// Adds the full aim correction, including up/down. Enable it once the rifle is up: pitching a
        /// lowered rifle onto the target bends the torso backward.
        /// </summary>
        public void SetPitchAiming(bool aiming)
        {
            // Nothing valid to hold yet: if the target is already at point blank, keep the rifle level
            if (aiming && _targetPitchWeight <= 0f) _heldPitch = 0f;
            _targetPitchWeight = aiming ? 1f : 0f;
        }

        private void Awake()
        {
            // The Enemy root, not transform.root: enemies parented under a container must not turn the container
            Enemy enemy = GetComponentInParent<Enemy>();
            _body = enemy != null ? enemy.transform : transform.root;
        }

        private void Update()
        {
            _currentWeight = Mathf.MoveTowards(_currentWeight, _targetWeight, Time.deltaTime * _blendSpeed);
            _currentPitchWeight = Mathf.MoveTowards(_currentPitchWeight, _targetPitchWeight, Time.deltaTime * _blendSpeed);

            // Only turn the body while aiming, so idle enemies don't track the player
            if (_targetWeight <= 0f || _targetTransform == null) return;

            Vector3 aimPoint = GetAimPoint();
            float far = Mathf.InverseLerp(_closeTurnRange.x, _closeTurnRange.y, FlatDistance(_body.position, aimPoint));
            float limit = Mathf.Lerp(_closeHorizontalLimit, _horizontalLimit, far);
            float speed = Mathf.Lerp(_closeBodyTurnSpeed, _bodyTurnSpeed, far);

            if (GetHorizontalAngle(aimPoint) > limit)
                RotateBodyTowardTarget(aimPoint, speed * Time.deltaTime);
        }

        private void LateUpdate()
        {
            if (_currentWeight <= 0f || _targetTransform == null) return;

            Vector3 aimPoint = GetAimPoint();
            ApplyYawCorrection(aimPoint);

            if (_currentPitchWeight > 0f)
                ApplyPitchAim(aimPoint);

            if (_drawDebug) DrawDebug(aimPoint);
        }

        /// <summary>Twists the spine so the rifle points at the target horizontally, whatever its height.</summary>
        private void ApplyYawCorrection(Vector3 aimPoint)
        {
            Vector3 forward = _aimTransform.forward;
            Vector3 muzzleFlat = Vector3.ProjectOnPlane(forward, Vector3.up);
            Vector3 targetFlat = Vector3.ProjectOnPlane(aimPoint - GetPivot(forward), Vector3.up);
            if (muzzleFlat.sqrMagnitude < 0.01f || targetFlat.sqrMagnitude < MinFlatDistance * MinFlatDistance) return; // No usable heading

            float yaw = Vector3.SignedAngle(muzzleFlat, targetFlat, Vector3.up);
            yaw = Mathf.Clamp(yaw, -_maxYawCorrection, _maxYawCorrection);

            Quaternion aimed = Quaternion.AngleAxis(yaw, Vector3.up) * _spineBone.rotation;
            _spineBone.rotation = Quaternion.Slerp(_spineBone.rotation, aimed, _currentWeight);
        }

        /// <summary>
        /// Full aim (left/right and up/down, pitch clamped). Solved at full strength over a few iterations, since
        /// the rifle isn't on the spine's axis, then blended in once with the pitch weight.
        /// </summary>
        private void ApplyPitchAim(Vector3 aimPoint)
        {
            // 0 = hold the last good pitch (point blank), 1 = follow the target
            float flatDistance = FlatDistance(_body.position, aimPoint);
            float follow = _pointBlankBlend > 0f
                ? Mathf.Clamp01((flatDistance - PointBlankDistance) / _pointBlankBlend)
                : (flatDistance > PointBlankDistance ? 1f : 0f);

            Quaternion animated = _spineBone.rotation;
            for (int i = 0; i < _iterations; i++)
                AimStep(aimPoint, follow);

            _spineBone.rotation = Quaternion.Slerp(animated, _spineBone.rotation, _currentPitchWeight);

            if (follow >= 1f) _heldPitch = _lastLivePitch;
        }

        private void AimStep(Vector3 aimPoint, float follow)
        {
            Vector3 forward = _aimTransform.forward;
            Vector3 toTarget = aimPoint - GetPivot(forward);
            Vector3 flat = Vector3.ProjectOnPlane(toTarget, Vector3.up);
            float flatLength = flat.magnitude;

            // Target (almost) straight above/below the pivot: keep the current heading
            if (flatLength < MinFlatDistance)
            {
                flat = Vector3.ProjectOnPlane(forward, Vector3.up);
                flatLength = flat.magnitude;
                if (flatLength < 0.01f) return;
            }
            flat /= flatLength;

            _lastLivePitch = Mathf.Clamp(Mathf.Atan2(toTarget.y, flatLength) * Mathf.Rad2Deg, -_verticalLimit, _verticalLimit);
            float pitch = Mathf.Lerp(_heldPitch, _lastLivePitch, follow) * Mathf.Deg2Rad;
            Vector3 desired = flat * Mathf.Cos(pitch) + Vector3.up * Mathf.Sin(pitch);

            Quaternion delta = Quaternion.FromToRotation(forward, desired);
            delta = Quaternion.RotateTowards(Quaternion.identity, delta, _maxAimCorrection);
            _spineBone.rotation = delta * _spineBone.rotation;
        }

        /// <summary>
        /// The point on the rifle's axis closest to the spine bone. Rotating the spine barely moves it, unlike the
        /// muzzle, so the direction measured from it stays stable even with the target right in front of the muzzle.
        /// </summary>
        private Vector3 GetPivot(Vector3 forward)
        {
            Vector3 muzzle = _aimTransform.position;
            return muzzle + forward * Vector3.Dot(_spineBone.position - muzzle, forward);
        }

        private Vector3 GetAimPoint()
        {
            return AimPointProvider != null ? AimPointProvider() : _targetTransform.position;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            Vector3 delta = b - a;
            delta.y = 0f;
            return delta.magnitude;
        }

        public float GetHorizontalAngle() => GetHorizontalAngle(GetAimPoint());

        private float GetHorizontalAngle(Vector3 aimPoint)
        {
            Vector3 toTarget = aimPoint - _body.position;
            toTarget.y = 0f; // flatten to horizontal plane
            if (toTarget.sqrMagnitude < MinFlatDistance * MinFlatDistance) return 0f; // on top of us: no heading

            Vector3 enemyForward = _body.forward; // body forward, unaffected by rifle rotation
            enemyForward.y = 0f;
            return Vector3.Angle(enemyForward.normalized, toTarget.normalized);
        }

        private void RotateBodyTowardTarget(Vector3 aimPoint, float maxDegrees)
        {
            Vector3 toTarget = aimPoint - _body.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude < MinFlatDistance * MinFlatDistance) return;

            Quaternion targetRotation = Quaternion.LookRotation(toTarget.normalized);
            _body.rotation = Quaternion.RotateTowards(_body.rotation, targetRotation, maxDegrees);
        }

        private void DrawDebug(Vector3 aimPoint)
        {
            Vector3 forward = _aimTransform.forward;
            Vector3 muzzle = _aimTransform.position;
            Vector3 pivot = GetPivot(forward);
            bool pointBlank = FlatDistance(_body.position, aimPoint) <= PointBlankDistance;

            Debug.DrawLine(muzzle, muzzle + forward * Vector3.Distance(muzzle, aimPoint), pointBlank ? Color.yellow : Color.red);
            Debug.DrawLine(pivot, aimPoint, Color.green);
        }

        public float GetVerticalLimit() { return _verticalLimit; }
        public float GetHorizontalLimit() { return _horizontalLimit; }
    }
}
