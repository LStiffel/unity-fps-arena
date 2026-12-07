using UnityEngine;

namespace MyFPS.Weapons
{
    public enum FireMode { SemiAuto, FullAuto, Burst, BoltAction }
    public enum WeaponType { Hitscan, Projectile }

    /// <summary>
    /// All static configuration for a weapon. Create one asset per weapon via
    /// Create → MyFPS → Weapon Data.
    /// </summary>
    [CreateAssetMenu(menuName = "MyFPS/Weapon Data", fileName = "NewWeaponData")]
    public class WeaponData : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] public string weaponName = "Rifle";
        [SerializeField] public WeaponType weaponType = WeaponType.Hitscan;
        [SerializeField] public FireMode fireMode = FireMode.FullAuto;

        [Header("Firing")]
        [SerializeField] public float fireRate = 600f;         // rounds per minute
        [SerializeField] public int burstCount = 3;            // only used in Burst mode
        [SerializeField] public float burstDelay = 0.08f;      // seconds between burst shots

        [Header("Ammo")]
        [SerializeField] public int magazineSize = 30;
        [SerializeField] public float reloadTime = 2.0f;
        [SerializeField] public bool infiniteAmmo = false;

        [Header("Damage (Hitscan)")]
        [SerializeField] public float damage = 25f;
        [SerializeField] public float range = 100f;
        [SerializeField] public float headshotMultiplier = 2f;
        [SerializeField] public LayerMask hitLayers;

        [Header("Projectile (if WeaponType = Projectile)")]
        [SerializeField] public GameObject projectilePrefab;
        [SerializeField] public float muzzleVelocity = 50f;    // m/s
        [SerializeField] public Transform muzzlePoint;         // set on weapon prefab instead

        [Header("Recoil")]
        [SerializeField] public float recoilX = 2f;            // vertical kick degrees
        [SerializeField] public float recoilY = 2f;          // horizontal kick degrees
        [SerializeField] public float recoilZ = 0.35f;          // roll kick degrees
        [SerializeField] public float adsRecoilX = 1.5f;         // reduced recoil when aiming
        [SerializeField] public float adsRecoilY = 1f;
        [SerializeField] public float adsRecoilZ = 0.3f;
        [SerializeField] public float recoilSnappiness = 6f;   // how instantly recoil is applied
        [SerializeField] public float recoilReturnSpeed = 2f; // how fast it recovers
        [Header("ADS")]
        [SerializeField] public float adsTime = 0.15f;         // seconds to reach ADS
        [SerializeField] public Vector3 adsPosition = new Vector3(0f, -0.05f, 0.1f);

        [Header("Audio")]
        [SerializeField] public AudioClip[] fireSounds;        // randomly picked per shot
        [SerializeField, Range(0f, 1f)] public float fireVolume = 1f;
        [SerializeField] public AudioClip reloadSound;
        [SerializeField, Range(0f, 1f)] public float reloadVolume = 0.5f;
        [SerializeField] public AudioClip emptyClickSound;
        [SerializeField, Range(0f, 1f)] public float emptyClickVolume = 0.5f;

        [Header("VFX")]
        [SerializeField] public GameObject muzzleFlashPrefab;
        [SerializeField] public GameObject bulletHolePrefab;   // URP Decal Projector prefab
        [SerializeField] public Color bulletHoleColor = Color.white;
        [SerializeField] public GameObject hitParticlePrefab;
        

        /// <summary>Fire interval in seconds derived from rounds-per-minute.</summary>
        public float FireInterval => 60f / fireRate;

#if UNITY_EDITOR
        // The reload sound is one clip timed to the whole reload: warn when the two drift apart
        private void OnValidate()
        {
            if (reloadSound != null && Mathf.Abs(reloadSound.length - reloadTime) > 0.1f)
                Debug.LogWarning($"{name}: reload sound '{reloadSound.name}' lasts {reloadSound.length:0.00} s " +
                                 $"but reloadTime is {reloadTime:0.00} s", this);
        }
#endif
    }
}