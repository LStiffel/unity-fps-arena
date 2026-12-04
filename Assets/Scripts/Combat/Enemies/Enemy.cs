using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using MyFPS.Game;

namespace MyFPS.Combat
{
    /// <summary>
    /// Enemy root. Owns the state machine and all component references.
    ///
    ///   Idle ──(round starts)──► Reposition ⇄ Combat ──(magazine empty)──► Reload ──► Combat / Reposition
    ///
    /// Turns hostile when RoundManager starts a round (or immediately with Start Hostile, for testing).
    /// With Wait For Trigger it ignores the round and waits for TriggerHostile() (EnemyTriggerZone) or for a hit.
    /// All gameplay numbers come from the EnemyProfile asset.
    /// </summary>
    [RequireComponent(typeof(HealthComponent))]
    [RequireComponent(typeof(NavMeshAgent))]
    public class Enemy : MonoBehaviour
    {
        private const float LocomotionDampTime = 0.1f;

        [Header("References")]
        [SerializeField] private EnemyProfile _profile;
        [SerializeField] private EnemySpineAim _spineAim;

        [Header("Behaviour")]
        // For testing without a RoundManager: skips Idle and goes hostile on spawn.
        [SerializeField] private bool _startHostile;
        // Ignores RoundManager: stays idle until TriggerHostile() is called (EnemyTriggerZone) or it gets hit.
        [SerializeField] private bool _waitForTrigger;

        [Header("Debug")]
        [SerializeField] private bool _logDamage;
        [SerializeField] private bool _logStates;

        private static readonly List<Enemy> s_active = new List<Enemy>();

        /// <summary>Every living enemy, used to keep firing positions spread out.</summary>
        public static IReadOnlyList<Enemy> Active => s_active;

        /// <summary>Raised when an enemy dies, after it has left Active (so Active.Count is the number still alive).</summary>
        public static event Action<Enemy> Died;

        // Static state survives Play mode when domain reload is disabled, so clear it on every start
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_active.Clear();
            Died = null;
        }

        private HealthComponent _health;
        private NavMeshAgent _agent;
        private Animator _animator;
        private EnemyContext _context;
        private bool _hasReloadSpeedParam;

        private EnemyStateMachine _stateMachine;

        // States — instantiated once, reused on re-entry
        private EnemyIdleState _idleState;
        private EnemyCombatState _combatState;
        private EnemyRepositionState _repositionState;
        private EnemyReloadState _reloadState;

        /// <summary>Where this enemy is or is heading. Other enemies pick firing spots away from it.</summary>
        public Vector3 ClaimedPosition => _context?.ClaimedPosition ?? transform.position;

        public bool IsHostile => _stateMachine.CurrentState != null && _stateMachine.CurrentState != _idleState;

        private void Awake()
        {
            _health = GetComponent<HealthComponent>();
            _agent = GetComponent<NavMeshAgent>();
            _animator = GetComponentInChildren<Animator>();

            _health.OnDeath += HandleDeath;
            _health.OnHealthChanged += HandleHealthChanged;

            if (_profile == null)
            {
                Debug.LogError($"{name}: no EnemyProfile assigned — using default values.", this);
                _profile = ScriptableObject.CreateInstance<EnemyProfile>();
            }

            // Fallback for prefab instances that lost the reference
            if (_spineAim == null)
                _spineAim = GetComponentInChildren<EnemySpineAim>();

            // A target assigned on the spine aim (e.g. a dummy for testing) overrides the player,
            // so aiming and shooting always use the same target
            Transform target;
            if (_spineAim.Target != null)
                target = _spineAim.Target;
            else
                _spineAim.Target = target = GameObject.FindWithTag("Player")?.transform;

            _health.SetMaxHealth(_profile.MaxHealth);

            EnemyRifleShooter shooter = GetComponent<EnemyRifleShooter>();
            shooter.ApplyProfile(_profile);
            shooter.SetTarget(target);

            // The rifle points where the bullets go: at the target's body center, not its feet
            _spineAim.AimPointProvider = shooter.GetAimPoint;
            _spineAim.PointBlankDistance = _profile.PointBlankDistance;

            foreach (AnimatorControllerParameter parameter in _animator.parameters)
                if (parameter.nameHash == EnemyAnimParams.ReloadSpeed) _hasReloadSpeedParam = true;

            _context = new EnemyContext(this, _animator, _agent, target, _spineAim, shooter, _profile);

            _idleState = new EnemyIdleState(_context);
            _combatState = new EnemyCombatState(_context);
            _repositionState = new EnemyRepositionState(_context);
            _reloadState = new EnemyReloadState(_context);

            _stateMachine = new EnemyStateMachine();
            _stateMachine.ChangeState(_idleState);
        }

        private void OnEnable()
        {
            s_active.Add(this);
            if (!_waitForTrigger) RoundManager.RoundStarted += TriggerHostile;
        }

        private void Start()
        {
            // Spawned mid-round (later waves) or testing without a round: go straight in
            if (_startHostile || (!_waitForTrigger && RoundManager.RoundInProgress))
                TriggerHostile();
        }

        private void OnDisable()
        {
            s_active.Remove(this);
            RoundManager.RoundStarted -= TriggerHostile;
        }

        private void Update()
        {
            if (_context.Target == null) return;

            _stateMachine.Tick(Time.deltaTime);
            UpdateAnimator(Time.deltaTime);
        }

        private void OnDestroy()
        {
            _health.OnDeath -= HandleDeath;
            _health.OnHealthChanged -= HandleHealthChanged;
        }

        /// <summary>Feeds the locomotion blend tree with the agent's velocity in local space.</summary>
        private void UpdateAnimator(float deltaTime)
        {
            Vector3 localVelocity = transform.InverseTransformDirection(_agent.velocity);
            _animator.SetFloat(EnemyAnimParams.MoveX, localVelocity.x, LocomotionDampTime, deltaTime);
            _animator.SetFloat(EnemyAnimParams.MoveZ, localVelocity.z, LocomotionDampTime, deltaTime);

            if (_hasReloadSpeedParam)
                _animator.SetFloat(EnemyAnimParams.ReloadSpeed, _profile.ReloadSpeed);
        }

        /// <summary>
        /// Makes the enemy hostile. Called by RoundManager at round start; can also be called from
        /// anywhere else (trigger volume, scripted event...). Does nothing if already hostile.
        /// </summary>
        public void TriggerHostile()
        {
            if (!IsHostile) EnterReposition();
        }

        public void TriggerIdle() => ChangeState(_idleState);

        // Transitions, called by the states
        internal void EnterCombat() => ChangeState(_combatState);
        internal void EnterReposition() => ChangeState(_repositionState);
        internal void EnterReload() => ChangeState(_reloadState);

        private void ChangeState(IEnemyState state)
        {
            if (_logStates && state != _stateMachine.CurrentState)
                Debug.Log($"{name}: {_stateMachine.CurrentState?.GetType().Name ?? "none"} -> {state?.GetType().Name ?? "none"}");

            _stateMachine.ChangeState(state);
        }

        private void HandleHealthChanged(float current, float max)
        {
            // An idle enemy that gets shot fights back instead of waiting for its trigger
            if (current > 0f && current < max) TriggerHostile();

            if (_logDamage)
                Debug.Log($"{name} HP: {current}/{max}");
        }

        private void HandleDeath(Vector3 hitPoint, Vector3 hitNormal)
        {
            ChangeState(null); // clear state on death
            s_active.Remove(this);
            Died?.Invoke(this);
            Destroy(gameObject);
        }
    }
}
