using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.VFX;
using MyFPS.Feel;
using MyFPS.Combat;
using MyFPS.Audio;

namespace MyFPS.Weapons
{
    /// <summary>
    /// Owns the weapon state machine, fire loop, ammo, and reload.
    /// Delegates actual shot execution to HitscanHandler or ProjectileHandler.
    /// Attach to the weapon GameObject (child of camera).
    /// </summary>
    public class WeaponController : MonoBehaviour
    {
        #region Inspector

        [Header("Config")]
        [SerializeField] private WeaponData _data;
        [SerializeField] private Transform _muzzlePoint;
        [SerializeField] private Transform _weaponRoot;        // local position lerped for ADS

        [Header("References")]
        [SerializeField] private Camera _camera;
        [SerializeField] private AudioSource _audioSource;

        #endregion

        #region State

        public enum WeaponState { Ready, BurstActive, Reloading, Chambering }
        private WeaponState _state = WeaponState.Ready;

        private int _currentAmmo;
        private bool _isADS;
        private float _nextFireTime;
        private Vector3 _weaponRootDefaultPos;
        private Quaternion _weaponRootDefaultRot;
        private float _adsProgress;
        private Coroutine _burstCoroutine;
        private bool _dryFired;   // empty click already played for this trigger pull

        private static readonly int FireHash = Animator.StringToHash("Fire");
        private static readonly int IsReloadingHash = Animator.StringToHash("IsReloading");

        // Cached so firing/reloading doesn't allocate new yield instructions (GC spikes)
        private WaitForSeconds _burstWait;
        private WaitForSeconds _chamberWait;
        private WaitForSeconds _reloadWait;

        #endregion

        #region Events  — wire these to UI, audio, feel systems

        public UnityAction<int, int> OnAmmoChanged;   // current, max
        public UnityAction OnFired;
        public UnityAction OnReloadStart;
        public UnityAction OnReloadEnd;
        public UnityAction OnEmptyClick;

        #endregion

        #region Handlers

        private HitscanHandler _hitscanHandler;
        private ProjectileHandler _projectileHandler;
        #endregion

        #region Feel Systems
        private RecoilSystem _recoilSystem;
        private WeaponSway _sway;

        private Animator _animator;

        private GameObject _muzzleFlashInstance;
        private VisualEffect _muzzleFlashVFX;
        private ParticleSystem _muzzleFlashFallback; // used instead of the VFX Graph where it can't run (WebGL)

        #endregion

        #region Unity Lifecycle

        private void Awake()
        {
            _hitscanHandler = GetComponent<HitscanHandler>();
            _projectileHandler = GetComponent<ProjectileHandler>();
            _recoilSystem = GetComponentInParent<RecoilSystem>();
            _sway = GetComponent<WeaponSway>();
            _animator = GetComponentInChildren<Animator>();
            GameAudio.Route(_audioSource, AudioChannel.Weapons);
            _muzzleFlashInstance = Instantiate(_data.muzzleFlashPrefab, _muzzlePoint.position, _muzzlePoint.rotation, _muzzlePoint);
            _muzzleFlashFallback = VfxFallback.Apply(_muzzleFlashInstance, VfxFallback.Style.MuzzleFlash);
            if (_muzzleFlashFallback == null)
            {
                _muzzleFlashVFX = _muzzleFlashInstance.GetComponentInChildren<VisualEffect>();
                _muzzleFlashVFX.Stop(); // ensure it's not playing on start
            }

            if (_weaponRoot != null)
            {
                _weaponRootDefaultPos = _weaponRoot.localPosition;
                _weaponRootDefaultRot = _weaponRoot.localRotation;
            }
        }

        private void Start()
        {
            _burstWait = new WaitForSeconds(_data.burstDelay);
            _chamberWait = new WaitForSeconds(_data.FireInterval);
            _reloadWait = new WaitForSeconds(_data.reloadTime);

            _currentAmmo = _data.magazineSize;
            OnAmmoChanged?.Invoke(_currentAmmo, _data.magazineSize);
            _recoilSystem.SetWeaponData(_data);
            if (_data.weaponType == WeaponType.Hitscan)
                _hitscanHandler.Initialize(_data);

            StartCoroutine(WarmUpRoutine());
        }

        /// <summary>
        /// Renders the muzzle flash and a bullet-hole decal once at startup so shader/pipeline
        /// compilation and VFX buffer allocation don't freeze the game on the first shot.
        /// </summary>
        private IEnumerator WarmUpRoutine()
        {
            if (_muzzleFlashVFX == null) // particle fallback: nothing to warm up, and shrinking wouldn't hide it
            {
                _hitscanHandler?.WarmUpDecal(_camera.transform);
                yield break;
            }

            // Shrink the flash so the warm-up frame is invisible
            Transform flash = _muzzleFlashInstance.transform;
            Vector3 flashScale = flash.localScale;
            flash.localScale = Vector3.one * 0.0001f;
            _muzzleFlashVFX.Play();

            _hitscanHandler?.WarmUpDecal(_camera.transform);

            // A couple of frames so the effects actually get drawn
            yield return null;
            yield return null;

            _muzzleFlashVFX.Stop();
            _muzzleFlashVFX.Reinit();
            flash.localScale = flashScale;
        }

        private void Update()
        {
            HandleADS();
        }

        #endregion

        #region Public API — called by InputManager

        /// <summary>Call every frame while fire button is held.</summary>
        public void OnFireHeld()
        {
            if (_data.fireMode == FireMode.FullAuto)
                TryFire();
        }

        /// <summary>Call on fire button press (down event).</summary>
        public void OnFirePressed()
        {
            _dryFired = false; // new trigger pull: allow one empty click

            switch (_data.fireMode)
            {
                case FireMode.SemiAuto:
                case FireMode.BoltAction:
                    TryFire();
                    break;
                case FireMode.Burst:
                    if (_state != WeaponState.Ready) break;
                    if (_currentAmmo <= 0)
                        DryFire();
                    else
                        _burstCoroutine = StartCoroutine(BurstRoutine());
                    break;
            }
        }

        /// <summary>Call on reload button press.</summary>
        public void OnReloadPressed()
        {
            if (_state == WeaponState.Reloading) return;
            if (_currentAmmo == _data.magazineSize) return;
            StartCoroutine(ReloadRoutine());
        }

        /// <summary>Toggle ADS — call on aim button press/release.</summary>
        public void SetADS(bool aiming)
        {
          _isADS = aiming;  
        }

        public WeaponState GetWeaponState(){ return(_state); }

        public int CurrentAmmo => _currentAmmo;
        public int MagazineSize => _data.magazineSize;

        #endregion

        #region Fire Logic

        private void TryFire()
        {
            if (_state != WeaponState.Ready) return;
            if (Time.time < _nextFireTime) return;

            if (_currentAmmo <= 0)
            {
                DryFire();
                return;
            }

            ExecuteShot();
        }

        /// <summary>One dry click per trigger pull: holding fire on an empty full-auto doesn't repeat it.</summary>
        private void DryFire()
        {
            if (_dryFired) return;
            _dryFired = true;
            PlaySound(_data.emptyClickSound, _data.emptyClickVolume);
            OnEmptyClick?.Invoke();
        }

        private void ExecuteShot()
        {
            _currentAmmo--;
            _nextFireTime = Time.time + _data.FireInterval;
            OnAmmoChanged?.Invoke(_currentAmmo, _data.magazineSize);
            OnFired?.Invoke();

            Vector3 direction = _camera.transform.forward;

            // Delegate to appropriate handler
            if (_data.weaponType == WeaponType.Hitscan)
                _hitscanHandler?.Fire(_camera.transform.position, direction, _data, _muzzlePoint.position);
            else
                _projectileHandler?.Fire(_muzzlePoint, direction, _data);
            
            // Recoil
            _recoilSystem.RecoilFire();

            // Animation
            if (_animator != null)
                _animator.SetTrigger(FireHash);

            // VFX + Audio
            SpawnMuzzleFlash();
            PlayRandomFireSound();

            // Bolt-action: lock until chambered
            if (_data.fireMode == FireMode.BoltAction)
                StartCoroutine(ChamberingRoutine());
        }

        #endregion

        #region Coroutines

        private IEnumerator BurstRoutine()
        {
            _state = WeaponState.BurstActive;
            int shotsLeft = _data.burstCount;

            while (shotsLeft > 0 && _currentAmmo > 0)
            {
                ExecuteShot();
                shotsLeft--;
                if (shotsLeft > 0)
                    yield return _burstWait;
            }

            // Wait out remaining fire interval before allowing next burst
            float remaining = _nextFireTime - Time.time;
            if (remaining > 0) yield return new WaitForSeconds(remaining);

            _state = WeaponState.Ready;
        }

        private IEnumerator ChamberingRoutine()
        {
            _state = WeaponState.Chambering;
            yield return _chamberWait;
            _state = WeaponState.Ready;
        }

        private IEnumerator ReloadRoutine()
        {
            _state = WeaponState.Reloading;
            OnReloadStart?.Invoke();
            PlaySound(_data.reloadSound, _data.reloadVolume);
            if (_animator != null)
                _animator.SetBool(IsReloadingHash, true);

            yield return _reloadWait;

            if (!_data.infiniteAmmo)
                _currentAmmo = _data.magazineSize;   // extend with reserve ammo pool here later
            else
                _currentAmmo = _data.magazineSize;

            OnAmmoChanged?.Invoke(_currentAmmo, _data.magazineSize);
            if (_animator != null)
                _animator.SetBool(IsReloadingHash, false);
            _state = WeaponState.Ready;
            OnReloadEnd?.Invoke();
        }

        #endregion

        #region ADS

        private void HandleADS()
        {
            if (_weaponRoot == null) return;
            // Progress 0 (hip) → 1 (ADS) over exactly adsTime seconds, independent of frame rate
            _adsProgress = Mathf.MoveTowards(_adsProgress, _isADS ? 1f : 0f,
                Time.deltaTime / Mathf.Max(_data.adsTime, 0.001f));
            float adsWeight = Mathf.SmoothStep(0f, 1f, _adsProgress);
            Vector3 pos = Vector3.Lerp(_weaponRootDefaultPos, _data.adsPosition, adsWeight);
            Quaternion rot = _weaponRootDefaultRot;

            // Sway/bob layered on top of the ADS pose — single writer for the weapon root transform
            if (_sway != null)
            {
                _sway.Tick(adsWeight);
                pos += _sway.PositionOffset;
                rot *= _sway.RotationOffset;
            }

            _weaponRoot.localPosition = pos;
            _weaponRoot.localRotation = rot;
        }

        #endregion

        #region Audio / VFX

        private void PlayRandomFireSound()
        {
            if (_data.fireSounds == null || _data.fireSounds.Length == 0) return;
            AudioClip clip = _data.fireSounds[Random.Range(0, _data.fireSounds.Length)];
            _audioSource.pitch = Random.Range(0.95f, 1.05f); // slight variation per shot
            _audioSource.PlayOneShot(clip, _data.fireVolume);
        }

        private void PlaySound(AudioClip clip, float volume)
        {
            if (clip == null) return;
            _audioSource.pitch = 1f;
            _audioSource.PlayOneShot(clip, volume);
        }

        private void SpawnMuzzleFlash()
        {
            if (_muzzleFlashFallback != null)
            {
                // Restart, so rapid fire re-flashes every shot
                _muzzleFlashFallback.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                _muzzleFlashFallback.Play(true);
            }
            else if (_muzzleFlashVFX != null)
            {
                _muzzleFlashVFX.Play();
            }
        }

        #endregion
    }
}