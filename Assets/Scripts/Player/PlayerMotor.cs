using UnityEngine;
using MyFPS.Combat;

public class PlayerMotor : MonoBehaviour
{
    private CharacterController controller;
    private Vector3 playerVelocity; 
    [SerializeField]
    private bool isGrounded;
    private bool crouching;
    private bool sprinting;
    private bool lerpCrouch;
    private float crouchTimer;
    [SerializeField]
    private float playerSpeed = 5.0f;
    [SerializeField]
    private float _baseSpeed = 5.0f;
    [SerializeField]
    private float _sprintMultiplier = 1.6f;
    [SerializeField]
    private float gravity = -9.8f;
    [SerializeField]
    private float jumpHeight = 1.0f;
    [SerializeField] private LayerMask _groundMask;
    // Speed (m/s) at which the player slides off an enemy's head. Enemies aren't ground: no standing or jumping on them.
    [SerializeField] private float _slideOffEnemySpeed = 4f;
    private bool onEnemy;
    private bool enemyContact; // set by OnControllerColliderHit during this frame's Move() calls
    private Vector3 slideOffDirection;
    private bool restingOnSomething; // last vertical Move() was blocked from below
    private float planarSpeed;

    // Read-only state for feel systems (weapon bob, etc.)
    public bool Grounded => isGrounded;
    public bool IsCrouching => crouching;
    public bool IsSprinting => sprinting;
    /// <summary>Actual horizontal speed achieved last frame (m/s), accounting for collisions.</summary>
    public float PlanarSpeed => planarSpeed;
    public float VerticalVelocity => playerVelocity.y;
    /// <summary>Raised when a jump actually happens (not on every jump press).</summary>
    public event System.Action Jumped;

    private bool IsGrounded()
    {
        Vector3 spherePos = transform.position + Vector3.down * (controller.height / 2f - controller.radius);
        return Physics.CheckSphere(spherePos, controller.radius + 0.1f, _groundMask);
    }

    /// <summary>
    /// Called by the CharacterController for every collider it touches during Move(). Enemies aren't on the Ground
    /// layer, so the ground check never sees them: their heads are detected here instead.
    /// </summary>
    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (hit.normal.y < 0.3f) return; // only things we're resting on, not walls or ceilings

        Enemy enemy = hit.collider.GetComponentInParent<Enemy>();
        if (enemy == null) return;

        enemyContact = true;
        Vector3 away = transform.position - enemy.transform.position;
        away.y = 0f;
        slideOffDirection = away.sqrMagnitude > 0.0001f ? away.normalized : transform.forward;
    }

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        controller = GetComponent<CharacterController>();
    }

    // Update is called once per frame
    void Update()
    {
        isGrounded = IsGrounded();
        if (lerpCrouch)
        {
            crouchTimer += Time.deltaTime;
            float p = crouchTimer / 1;
            p *= p;
            if (crouching)
            {
                controller.height = Mathf.Lerp(controller.height, 1, p);
            }
            else
            {
                controller.height = Mathf.Lerp(controller.height, 2, p);
            }
            if (p >= 1)
            {
                lerpCrouch = false;
                crouchTimer = 0f;
            }
        }
    }

    // Recieve the input from InputManager.cs and apply them to our character controller
    public void ProcessMove(Vector2 input)
    {
        // Contacts come from last frame's Move() calls
        onEnemy = enemyContact && !isGrounded;
        enemyContact = false;

        Vector3 moveDirection = Vector3.zero;
        moveDirection.x = input.x;
        moveDirection.z = input.y;
        // Measure real displacement (not input) so walking into a wall doesn't bob the weapon
        Vector3 before = transform.position;
        controller.Move(transform.TransformDirection(moveDirection) * playerSpeed * Time.deltaTime);
        Vector3 delta = transform.position - before;
        delta.y = 0f;
        planarSpeed = Time.deltaTime > 0f ? delta.magnitude / Time.deltaTime : 0f;
        playerVelocity.y += gravity * Time.deltaTime;
        // Also resting on something that isn't Ground (an enemy, a prop): don't keep building fall speed while
        // standing still on it, or stepping off becomes a slam
        bool supported = isGrounded || onEnemy || restingOnSomething;
        if (supported && playerVelocity.y < 0)
        {
            playerVelocity.y = -2f;
        }
        Vector3 slideOff = onEnemy ? slideOffDirection * _slideOffEnemySpeed : Vector3.zero;
        CollisionFlags flags = controller.Move((playerVelocity + slideOff) * Time.deltaTime);
        restingOnSomething = (flags & CollisionFlags.Below) != 0;
    }

    public void Jump()
    {
        if (isGrounded)
        {
            playerVelocity.y = Mathf.Sqrt(jumpHeight * -3f * gravity);
            Jumped?.Invoke();
        }
    }

    public void Crouch()
    {
        crouching = !crouching;
        crouchTimer = 0f;
        lerpCrouch = true;
        // No running while crouched: crouching cancels an active sprint
        if (crouching) SetSprinting(false);
    }

    public void Sprint()
    {
        // Sprint is ignored while crouched
        if (crouching) return;
        SetSprinting(!sprinting);
    }

    private void SetSprinting(bool value)
    {
        sprinting = value;
        playerSpeed = sprinting ? _baseSpeed * _sprintMultiplier : _baseSpeed;
    }

    private void OnDrawGizmos()
    {
        if (controller == null)
            controller = GetComponent<CharacterController>();

        // Set the color of our debug sphere
        Gizmos.color = isGrounded ? Color.green : Color.red;

        // Calculate the same position used in your IsGrounded function
        Vector3 spherePos = transform.position + Vector3.down * (controller.height / 2f - controller.radius);

        // Draw the sphere in the Scene View
        Gizmos.DrawWireSphere(spherePos, controller.radius + 0.1f);
    }
}
