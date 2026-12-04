using UnityEngine;
using MyFPS.Weapons;

namespace MyFPS.Feel
{
    /// <summary>
    /// Kicks the camera FOV up briefly on each shot and springs it back.
    /// Attach to the same GameObject as PlayerLook.
    /// </summary>
    public class FOVKick : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private WeaponController _weapon;
        [SerializeField] private Camera _camera;

        [Header("FOV Settings")]
        [SerializeField] private float _baseFOV = 60f;
        [SerializeField] private float _kickAmount = 4f;       // degrees added on fire
        [SerializeField] private float _kickSnapiness = 10f;   // how instantly it kicks
        [SerializeField] private float _returnSpeed = 6f;      // how fast it recovers

        [Header("ADS FOV")]
        [SerializeField] private float _adsFOV = 45f;         // FOV when aiming

        private float _targetFOV;
        private float _currentFOV;
        private bool _isADS;

        private void Awake()
        {
            if (_weapon == null)
                _weapon = GetComponentInChildren<WeaponController>();

            if (_camera == null)
                _camera = Camera.main;

            _currentFOV = _baseFOV;
            _targetFOV = _baseFOV;
        }

        private void OnEnable()
        {
            if (_weapon != null)
                _weapon.OnFired += HandleFired;
        }

        private void OnDisable()
        {
            if (_weapon != null)
                _weapon.OnFired -= HandleFired;
        }

        private void Update()
        {
            // Spring toward target, return target toward base
            _currentFOV = Mathf.Lerp(_currentFOV, _targetFOV,
                Time.deltaTime * _kickSnapiness);
            _targetFOV = Mathf.Lerp(_targetFOV, _isADS ? _adsFOV : _baseFOV,
                Time.deltaTime * _returnSpeed);

            _camera.fieldOfView = _currentFOV;
        }

        private void HandleFired()
        {
            // Kick away from current base (ADS-aware)
            float base_ = _isADS ? _adsFOV : _baseFOV;
            _targetFOV = base_ + _kickAmount;
        }

        /// <summary>Call this when ADS state changes (from InputManager or WeaponController).</summary>
        public void SetADS(bool aiming)
        {
            _isADS = aiming;
            // Snap target to ADS FOV immediately, kick will layer on top
            _targetFOV = aiming ? _adsFOV : _baseFOV;
        }
    }
}