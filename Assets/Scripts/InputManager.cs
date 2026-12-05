using UnityEngine;
using UnityEngine.InputSystem;
using MyFPS.Weapons;
using MyFPS.Feel;

public class InputManager : MonoBehaviour
{
    private PlayerInput playerInput;
    public PlayerInput.OnFootActions onFoot;

    private PlayerMotor motor;
    private PlayerLook look;
    private WeaponController weapon;
    private RecoilSystem recoilSystem;
    private Animator animator;
    private static readonly int IsADSHash = Animator.StringToHash("IsADS");

    // Feel systems
    private FOVKick fovKick;

    void Awake()
    {
        Cursor.lockState = CursorLockMode.Locked;
        playerInput = new PlayerInput();
        onFoot = playerInput.OnFoot;

        motor = GetComponent<PlayerMotor>();
        look = GetComponent<PlayerLook>();
        weapon = GetComponentInChildren<WeaponController>();
        recoilSystem = GetComponentInChildren<RecoilSystem>();
        fovKick = GetComponent<FOVKick>();
        animator = GetComponentInChildren<Animator>();


        // --- Movement ---
        onFoot.Jump.performed += ctx => motor.Jump();
        onFoot.Crouch.performed += ctx => motor.Crouch();
        onFoot.Sprint.performed += ctx => motor.Sprint();

        // --- Weapon ---
        onFoot.Fire.performed += ctx => weapon?.OnFirePressed();
        onFoot.Reload.performed += ctx => weapon?.OnReloadPressed();
        weapon.OnReloadStart += () => ForceExitADS();
        weapon.OnReloadEnd += () => ReloadEnded();

        // ADS — forward to weapon + feel systems
        onFoot.Aim.performed += ctx => SetADS(true);
        onFoot.Aim.canceled += ctx => SetADS(false);
    }

    void Update()
    {
        // CharacterController has no interpolation, so it must move every rendered frame —
        // in FixedUpdate the camera/weapon (children of the player) would only move at 50Hz and judder.
        motor.ProcessMove(onFoot.Movement.ReadValue<Vector2>());

        if (onFoot.Fire.IsPressed())
            weapon?.OnFireHeld();
    }

    void LateUpdate()
    {
        look.ProcessLook(onFoot.Look.ReadValue<Vector2>());
    }

    private void SetADS(bool aiming)
    {
        bool canADS = weapon?.GetWeaponState() == WeaponController.WeaponState.Ready; // Only allow ADS if weapon is ready (not reloading, etc.)
        bool willADS = aiming && canADS;
        weapon?.SetADS(willADS);
        fovKick?.SetADS(willADS);
        recoilSystem?.SetADS(willADS);
        if (animator != null)
            animator.SetBool(IsADSHash, willADS);
    }

    private void ForceExitADS()
    {
        SetADS(false);
    }

    private void ReloadEnded()
    {
        //Set the ADS state based on current input after reload finishes, so we can immediately go back into ADS if reload ended while still holding aim button
        bool aiming = onFoot.Aim.IsPressed();
        SetADS(aiming);
    }

    /// <summary>Turns gameplay actions off/on without disabling the component (ClickToPlay pause).</summary>
    public void SetGameplayInputEnabled(bool on)
    {
        if (on) onFoot.Enable();
        else onFoot.Disable();
    }

    private void OnEnable() => onFoot.Enable();
    private void OnDisable() => onFoot.Disable();
}