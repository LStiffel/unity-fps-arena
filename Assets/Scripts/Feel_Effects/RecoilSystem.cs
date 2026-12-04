using UnityEngine;
using MyFPS.Weapons;

namespace MyFPS.Feel
{
    /// <summary>
    /// Procedural camera recoil using a spring/damper model.
    /// Attach to the same GameObject as PlayerLook.
    /// Assign the WeaponController in the Inspector (or finds it in children automatically).
    /// </summary>
    public class RecoilSystem : MonoBehaviour
    {

        //Rotations
        private Vector3 _currentRotation;
        private Vector3 _targetRotation;
        
        //Hipfire recoil
        private float _recoilX = 2f;
        private float _recoilY = 2f;
        private float _recoilZ = 0.35f;

        //ADS recoil
        private float _adsRecoilX = 1.5f;
        private float _adsRecoilY = 1f;
        private float _adsRecoilZ = 0.3f;

        private bool _isADS;

        //Settings
        private float _snappiness = 6f;   // how instantly recoil is applied
        private float _returnSpeed = 2f; // how fast it recovers

        void Update()
        {
            _targetRotation = Vector3.Lerp(_targetRotation, Vector3.zero, _returnSpeed * Time.deltaTime);
            _currentRotation = Vector3.Lerp(_currentRotation, _targetRotation, _snappiness * Time.deltaTime);
            transform.localRotation = Quaternion.Euler(_currentRotation);  
        }

        public void RecoilFire()
        {
            if(!_isADS)
                _targetRotation += new Vector3(-_recoilX, Random.Range(-_recoilY, _recoilY), Random.Range(-_recoilZ, _recoilZ));
            else
                 _targetRotation += new Vector3(-_adsRecoilX, Random.Range(-_adsRecoilY, _adsRecoilY), Random.Range(-_adsRecoilZ, _adsRecoilZ));
        }

        public void SetADS(bool aiming)
        {
            _isADS = aiming;
        }

        public void SetWeaponData(WeaponData data)
        {
            _recoilX = data.recoilX;
            _recoilY = data.recoilY;
            _recoilZ = data.recoilZ;
            _adsRecoilX = data.adsRecoilX;
            _adsRecoilY = data.adsRecoilY;
            _adsRecoilZ = data.adsRecoilZ;
            _snappiness = data.recoilSnappiness;
            _returnSpeed = data.recoilReturnSpeed;
        }

    }
}