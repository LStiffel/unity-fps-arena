using UnityEngine;

namespace MyFPS.Feel
{
    /// <summary>
    /// Procedural weapon sway (look + strafe lag) and bobbing (walk/sprint cycle + idle breathing).
    /// Computes local offsets only — WeaponController composes them on top of the ADS pose,
    /// so nothing else fights over the weapon root transform.
    /// Attach to the weapon root (same GameObject as WeaponController).
    /// </summary>
    public class WeaponSway : MonoBehaviour
    {
        #region Inspector

        [Header("Look Sway")]
        [SerializeField] private float _lookRotationAmount = 0.0025f;  // degrees per (pixel/sec) of mouse movement
        [SerializeField] private float _lookPositionAmount = 0.00002f; // metres per (pixel/sec)
        [SerializeField] private float _maxLookRotation = 6f;          // degrees
        [SerializeField] private float _maxLookPosition = 0.04f;       // metres
        [SerializeField] private float _lookRollFactor = 0.5f;         // extra roll on horizontal turns

        [Header("Move Sway")]
        [SerializeField] private float _strafeTilt = 3f;               // roll degrees at full strafe
        [SerializeField] private float _strafeOffset = 0.015f;         // metres the gun lags opposite to movement

        [Header("Bob")]
        [SerializeField] private float _bobReferenceSpeed = 5f;        // speed (m/s) at which bob reaches base amplitude
        [SerializeField] private float _bobFrequency = 1.25f;          // radians of cycle per metre travelled
        [SerializeField] private Vector2 _bobAmplitude = new Vector2(0.015f, 0.01f); // x = side, y = vertical (metres)
        [SerializeField] private Vector2 _bobRotation = new Vector2(0.6f, 1.2f);     // x = pitch, y = roll (degrees)
        [SerializeField] private float _maxBobWeight = 1.8f;           // caps amplitude growth while sprinting
        [SerializeField] private float _crouchBobMultiplier = 0.5f;

        [Header("Idle Breathing")]
        [SerializeField] private float _idleFrequency = 1.2f;          // radians per second
        [SerializeField] private Vector2 _idleAmplitude = new Vector2(0.0015f, 0.003f);

        [Header("Jump / Land")]
        [SerializeField] private float _jumpKickPosition = 0.25f;      // m/s impulse — gun lags down as you take off
        [SerializeField] private float _jumpKickPitch = 15f;           // deg/s impulse — nose tips up
        [SerializeField] private float _landDipPosition = 0.45f;       // m/s impulse at reference fall speed
        [SerializeField] private float _landDipPitch = 40f;            // deg/s impulse — nose dips down
        [SerializeField] private float _landReferenceFallSpeed = 6f;   // fall speed (m/s) that gives the base dip (~a normal jump)
        [SerializeField] private float _maxLandScale = 2f;             // caps the dip after long falls
        [SerializeField] private float _minLandFallSpeed = 1.5f;       // ignore small step-downs
        [SerializeField] private float _minAirTime = 0.1f;             // ignore ground-check flicker on stairs/slopes
        [SerializeField] private float _impactStiffness = 120f;        // spring stiffness — higher = faster settle
        [Range(0f, 1f)] [SerializeField] private float _impactDamping = 0.55f; // < 1 gives a slight bounce

        [Header("Smoothing")]
        [SerializeField] private float _swaySmoothing = 10f;           // higher = snappier return
        [SerializeField] private float _bobWeightSmoothing = 8f;       // how fast bob fades in/out on start/stop

        [Header("ADS")]
        [Range(0f, 1f)] [SerializeField] private float _adsSwayMultiplier = 0.2f;
        [Range(0f, 1f)] [SerializeField] private float _adsBobMultiplier = 0.15f;
        [Range(0f, 1f)] [SerializeField] private float _adsImpactMultiplier = 0.4f;

        #endregion

        #region State

        /// <summary>Local position offset to add on top of the weapon's base pose.</summary>
        public Vector3 PositionOffset { get; private set; }

        /// <summary>Local rotation offset to apply after the weapon's base rotation.</summary>
        public Quaternion RotationOffset { get; private set; } = Quaternion.identity;

        private InputManager _input;
        private PlayerMotor _motor;

        private Vector3 _swayPos;
        private Vector3 _swayRot;
        private float _bobPhase;
        private float _bobWeight;
        private float _idlePhase;

        // Damped springs for jump/land impacts (vertical offset in metres, pitch in degrees)
        private float _impactPos, _impactPosVel;
        private float _impactPitch, _impactPitchVel;
        private bool _wasGrounded = true;
        private float _airTime;
        private float _peakFallSpeed;

        #endregion

        private void Awake()
        {
            _input = GetComponentInParent<InputManager>();
            _motor = GetComponentInParent<PlayerMotor>();
        }

        private void OnEnable()
        {
            if (_motor != null)
                _motor.Jumped += HandleJumped;
        }

        private void OnDisable()
        {
            if (_motor != null)
                _motor.Jumped -= HandleJumped;
        }

        /// <summary>
        /// Advances sway/bob and updates the offsets. Called by WeaponController each frame.
        /// </summary>
        /// <param name="adsWeight">0 = hip, 1 = fully aimed.</param>
        public void Tick(float adsWeight)
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || _input == null) return;

            float swayScale = Mathf.Lerp(1f, _adsSwayMultiplier, adsWeight);
            float bobScale = Mathf.Lerp(1f, _adsBobMultiplier, adsWeight);

            UpdateSway(dt, swayScale);
            Vector3 bobPos = UpdateBob(dt, bobScale, out Vector3 bobRot);
            UpdateImpact(dt);

            float impactScale = Mathf.Lerp(1f, _adsImpactMultiplier, adsWeight);
            Vector3 impactPos = new Vector3(0f, _impactPos * impactScale, 0f);
            Vector3 impactRot = new Vector3(_impactPitch * impactScale, 0f, 0f);

            PositionOffset = _swayPos + bobPos + impactPos;
            RotationOffset = Quaternion.Euler(_swayRot + bobRot + impactRot);
        }

        #region Sway

        private void UpdateSway(float dt, float scale)
        {
            // Mouse delta is per-frame pixels, so convert to a rate to stay frame-rate independent
            Vector2 lookRate = _input.onFoot.Look.ReadValue<Vector2>() / dt;
            Vector2 move = _input.onFoot.Movement.ReadValue<Vector2>();

            // Gun lags behind the view: turning right drags it left, looking up drags it down
            float yaw = Mathf.Clamp(-lookRate.x * _lookRotationAmount, -_maxLookRotation, _maxLookRotation);
            float pitch = Mathf.Clamp(lookRate.y * _lookRotationAmount, -_maxLookRotation, _maxLookRotation);
            float roll = yaw * _lookRollFactor - move.x * _strafeTilt;

            Vector3 targetRot = new Vector3(pitch, yaw, roll) * scale;

            Vector3 targetPos = new Vector3(
                Mathf.Clamp(-lookRate.x * _lookPositionAmount, -_maxLookPosition, _maxLookPosition) - move.x * _strafeOffset,
                Mathf.Clamp(-lookRate.y * _lookPositionAmount, -_maxLookPosition, _maxLookPosition),
                -move.y * _strafeOffset * 0.5f) * scale;

            float t = 1f - Mathf.Exp(-_swaySmoothing * dt);
            _swayRot = Vector3.Lerp(_swayRot, targetRot, t);
            _swayPos = Vector3.Lerp(_swayPos, targetPos, t);
        }

        #endregion

        #region Bob

        private Vector3 UpdateBob(float dt, float scale, out Vector3 rotation)
        {
            float speed = _motor != null ? _motor.PlanarSpeed : 0f;
            bool grounded = _motor == null || _motor.Grounded;

            // Weight scales with speed so sprinting naturally bobs harder; fades out in the air
            float targetWeight = grounded ? Mathf.Clamp(speed / _bobReferenceSpeed, 0f, _maxBobWeight) : 0f;
            if (_motor != null && _motor.IsCrouching) targetWeight *= _crouchBobMultiplier;
            _bobWeight = Mathf.Lerp(_bobWeight, targetWeight, 1f - Mathf.Exp(-_bobWeightSmoothing * dt));

            // Phase advances by distance travelled, so step rhythm matches movement speed
            if (grounded)
                _bobPhase = (_bobPhase + speed * _bobFrequency * dt) % (Mathf.PI * 2f);
            _idlePhase = (_idlePhase + _idleFrequency * dt) % (Mathf.PI * 2f);

            // Figure-8: one side-to-side swing per two steps, one vertical dip per step
            float sx = Mathf.Sin(_bobPhase);
            float sy = Mathf.Sin(_bobPhase * 2f);
            Vector3 bob = new Vector3(sx * _bobAmplitude.x, sy * _bobAmplitude.y, 0f) * _bobWeight;
            rotation = new Vector3(sy * _bobRotation.x, 0f, sx * _bobRotation.y) * (_bobWeight * scale);

            // Breathing fades out as movement bob takes over
            float idleWeight = 1f - Mathf.Clamp01(_bobWeight);
            Vector3 idle = new Vector3(
                Mathf.Sin(_idlePhase) * _idleAmplitude.x,
                Mathf.Sin(_idlePhase * 2f) * _idleAmplitude.y,
                0f) * idleWeight;

            return (bob + idle) * scale;
        }

        #endregion

        #region Jump / Land

        private void HandleJumped()
        {
            // Gun lags behind the upward launch: drops slightly, nose tips up
            _impactPosVel -= _jumpKickPosition;
            _impactPitchVel -= _jumpKickPitch;
        }

        private void UpdateImpact(float dt)
        {
            if (_motor != null)
            {
                bool grounded = _motor.Grounded;
                if (!grounded)
                {
                    _airTime += dt;
                    _peakFallSpeed = Mathf.Max(_peakFallSpeed, -_motor.VerticalVelocity);
                }
                else if (!_wasGrounded)
                {
                    // Just landed — dip scales with how fast we were falling
                    if (_airTime >= _minAirTime && _peakFallSpeed >= _minLandFallSpeed)
                    {
                        float scale = Mathf.Min(_peakFallSpeed / _landReferenceFallSpeed, _maxLandScale);
                        _impactPosVel -= _landDipPosition * scale;
                        _impactPitchVel += _landDipPitch * scale;
                    }
                    _airTime = 0f;
                    _peakFallSpeed = 0f;
                }
                _wasGrounded = grounded;
            }

            // Clamp dt so the explicit spring stays stable during hitches
            float step = Mathf.Min(dt, 0.05f);
            StepSpring(ref _impactPos, ref _impactPosVel, step);
            StepSpring(ref _impactPitch, ref _impactPitchVel, step);
        }

        private void StepSpring(ref float x, ref float v, float dt)
        {
            float damping = 2f * _impactDamping * Mathf.Sqrt(_impactStiffness);
            v += (-_impactStiffness * x - damping * v) * dt;
            x += v * dt;
        }

        #endregion
    }
}
