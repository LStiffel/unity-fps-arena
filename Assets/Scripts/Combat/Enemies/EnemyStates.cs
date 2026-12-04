using UnityEngine;
using UnityEngine.AI;

namespace MyFPS.Combat
{
    internal static class EnemyAnimParams
    {
        public static readonly int IsHostile = Animator.StringToHash("IsHostile");
        public static readonly int Reload = Animator.StringToHash("Reload");
        public static readonly int ReloadSpeed = Animator.StringToHash("ReloadSpeed");
        public static readonly int MoveX = Animator.StringToHash("MoveX");
        public static readonly int MoveZ = Animator.StringToHash("MoveZ");

        public const string UpperBodyLayer = "UpperBody";
        public static readonly int RaiseState = Animator.StringToHash("Raise");
        public static readonly int AimState = Animator.StringToHash("Aim");
        public static readonly int FireState = Animator.StringToHash("Fire");
        public static readonly int ReloadState = Animator.StringToHash("Reload");
    }

    internal static class NavMeshAgentExtensions
    {
        /// <summary>isStopped throws if the agent isn't on a NavMesh (no bake, or spawned off it).</summary>
        public static void SetStopped(this NavMeshAgent agent, bool stopped)
        {
            if (agent.isActiveAndEnabled && agent.isOnNavMesh)
                agent.isStopped = stopped;
        }
    }

    /// <summary>
    /// Before the round starts: stands still and does nothing.
    /// </summary>
    public class EnemyIdleState : IEnemyState
    {
        private readonly EnemyContext _ctx;

        public EnemyIdleState(EnemyContext context)
        {
            _ctx = context;
        }

        public void Enter()
        {
            _ctx.StopMoving();
            _ctx.Agent.updateRotation = false;
            _ctx.Animator.SetBool(EnemyAnimParams.IsHostile, false);
            _ctx.SpineAim.SetAiming(false);
            _ctx.ClaimedPosition = null;
        }

        public void Tick(float deltaTime) { }

        public void Exit() { }
    }

    /// <summary>
    /// Has line of sight: stands, raises the rifle and shoots. If the player gets too close, walks backward
    /// while still shooting (less accurately), so rushing an enemy doesn't make it a free kill.
    /// At point blank the spine aim holds its last good pitch (see EnemySpineAim) while the enemy backs off.
    /// Leaves for Reposition when sight is lost or the player is out of range, and for Reload when empty.
    /// </summary>
    public class EnemyCombatState : IEnemyState
    {
        // Extra distance past "too close" before backing off stops, so it doesn't stutter at the boundary.
        private const float BackOffMargin = 2f;
        private const float BackOffStep = 3f;
        private const float BackOffRepathInterval = 0.25f;

        private readonly EnemyContext _ctx;

        private bool _isAiming;
        private bool _backingOff;
        private float _timeWithoutSight;
        private float _nextBackOffRepath;

        public EnemyCombatState(EnemyContext context)
        {
            _ctx = context;
        }

        public void Enter()
        {
            _ctx.StopMoving();
            _ctx.ClaimedPosition = null;
            _ctx.Agent.updateRotation = false; // EnemySpineAim turns the body toward the target
            _ctx.Animator.SetBool(EnemyAnimParams.IsHostile, true);
            _ctx.SpineAim.SetAiming(true);

            _isAiming = false;
            _backingOff = false;
            _timeWithoutSight = 0f;
        }

        public void Tick(float deltaTime)
        {
            if (_ctx.Shooter.IsMagazineEmpty)
            {
                _ctx.Owner.EnterReload();
                return;
            }

            bool canSee = _ctx.CanSeeTarget();
            _timeWithoutSight = canSee ? 0f : _timeWithoutSight + deltaTime;
            if (!canSee) _ctx.NeedsAimReset = true;

            float distance = _ctx.DistanceToTarget;
            if (_timeWithoutSight > _ctx.Profile.LostSightDelay || distance > _ctx.Profile.MaxEngageDistance)
            {
                _ctx.Owner.EnterReposition();
                return;
            }

            UpdateBackOff(distance);

            if (!_isAiming)
            {
                if (!_ctx.IsRifleUp()) return;

                _isAiming = true;
                _ctx.SpineAim.SetPitchAiming(true);
            }

            // Restarted only once the rifle is up and the target is in view, so neither the raise nor a
            // moment behind cover uses up the warm-up
            if (canSee && _ctx.NeedsAimReset)
            {
                _ctx.Shooter.BeginEngagement();
                _ctx.NeedsAimReset = false;
            }

            if (canSee && _ctx.SpineAim.IsFullyAimed && _ctx.IsInFiringStance())
                _ctx.Shooter.TryFire();
        }

        private void UpdateBackOff(float distance)
        {
            float tooClose = _ctx.Profile.TooCloseDistance;

            if (!_backingOff && distance < tooClose)
            {
                _backingOff = true;
                _nextBackOffRepath = 0f;
            }
            else if (_backingOff && distance > tooClose + BackOffMargin)
            {
                _backingOff = false;
                _ctx.StopMoving();
            }

            if (!_backingOff) return;

            // Point blank: EnemySpineAim holds the aim. Never pause between back-off steps, so the enemy
            // keeps making room instead of standing still with the player in its face
            bool pointBlank = distance < _ctx.Profile.PointBlankDistance;
            if (Time.time < _nextBackOffRepath && !(pointBlank && _ctx.HasArrived)) return;
            _nextBackOffRepath = Time.time + BackOffRepathInterval;

            // Cornered: nowhere to go, so stand and fight
            if (EnemyFiringPositionFinder.TryFindBackOff(_ctx, BackOffStep, out Vector3 point))
                _ctx.MoveTo(point, _ctx.Profile.BackOffSpeed);
            else
                _ctx.StopMoving();
        }

        public void Exit()
        {
            _ctx.StopMoving();
            _ctx.SpineAim.SetPitchAiming(false);
        }
    }

    /// <summary>
    /// No usable line of sight (or too far): runs to a spot it can shoot from, rifle lowered, without firing.
    /// Switches to Combat as soon as it can see the target within range — even before reaching the spot.
    /// The enemy always knows where the player is: it's an arena, not a stealth game.
    /// </summary>
    public class EnemyRepositionState : IEnemyState
    {
        private const float RepathInterval = 0.5f;
        // How far the target can move before the chosen spot is re-evaluated.
        private const float TargetMovedThreshold = 4f;

        private readonly EnemyContext _ctx;

        private bool _hasSpot;
        private Vector3 _spot;
        private Vector3 _targetPositionAtPick;
        private float _nextRepath;

        public EnemyRepositionState(EnemyContext context)
        {
            _ctx = context;
        }

        public void Enter()
        {
            _ctx.Animator.SetBool(EnemyAnimParams.IsHostile, true);
            _ctx.SpineAim.SetAiming(false);
            _ctx.Agent.updateRotation = true; // face where it runs
            _ctx.NeedsAimReset = true;

            _hasSpot = false;
            _nextRepath = 0f;
        }

        public void Tick(float deltaTime)
        {
            if (_ctx.DistanceToTarget <= _ctx.Profile.PreferredDistance.y && _ctx.CanSeeTarget())
            {
                _ctx.Owner.EnterCombat();
                return;
            }

            if (Time.time < _nextRepath) return;
            _nextRepath = Time.time + RepathInterval;

            if (NeedsNewSpot())
                PickSpot();
        }

        private bool NeedsNewSpot()
        {
            if (!_hasSpot || _ctx.HasArrived) return true;
            if (Vector3.Distance(_ctx.Target.position, _targetPositionAtPick) > TargetMovedThreshold) return true;
            return !_ctx.Shooter.HasLineOfSight(_ctx.EyePositionAt(_spot));
        }

        private void PickSpot()
        {
            _targetPositionAtPick = _ctx.Target.position;

            // Nothing found (player boxed in somewhere): head straight for them, Combat takes over on sight
            _hasSpot = EnemyFiringPositionFinder.TryFind(_ctx, out _spot);
            Vector3 destination = _hasSpot ? _spot : _ctx.Target.position;

            _ctx.ClaimedPosition = destination;
            _ctx.MoveTo(destination, _ctx.Profile.RunSpeed);
        }

        public void Exit()
        {
            _ctx.StopMoving();
            _ctx.ClaimedPosition = null;
        }
    }

    /// <summary>
    /// Magazine empty: stops and plays the reload animation, refilling when it ends. This is the player's
    /// window to push. Then back to Combat if the target is visible, otherwise Reposition.
    /// </summary>
    public class EnemyReloadState : IEnemyState
    {
        // If the animator never enters the Reload state (missing clip/transition), refill after this anyway.
        private const float StartTimeout = 0.5f;
        private const float MaxDuration = 10f;

        private readonly EnemyContext _ctx;

        private bool _started;
        private float _elapsed;

        public EnemyReloadState(EnemyContext context)
        {
            _ctx = context;
        }

        public void Enter()
        {
            _ctx.StopMoving();
            _ctx.Agent.updateRotation = false;
            _ctx.Animator.SetBool(EnemyAnimParams.IsHostile, true);
            _ctx.SpineAim.SetAiming(true); // keep facing the player
            _ctx.SpineAim.SetPitchAiming(false); // but let the reload clip move the rifle freely
            _ctx.Animator.SetTrigger(EnemyAnimParams.Reload);

            _started = false;
            _elapsed = 0f;
        }

        public void Tick(float deltaTime)
        {
            _elapsed += deltaTime;

            bool inReload = IsReloadPlaying();
            if (!_started)
            {
                _started = inReload;
                if (!_started && _elapsed > StartTimeout) Finish();
                return;
            }

            if (!inReload || _elapsed > MaxDuration)
                Finish();
        }

        private bool IsReloadPlaying()
        {
            Animator animator = _ctx.Animator;
            int layer = _ctx.UpperBodyLayer;
            return animator.GetCurrentAnimatorStateInfo(layer).shortNameHash == EnemyAnimParams.ReloadState
                || (animator.IsInTransition(layer)
                    && animator.GetNextAnimatorStateInfo(layer).shortNameHash == EnemyAnimParams.ReloadState);
        }

        private void Finish()
        {
            _ctx.Shooter.Refill();

            if (_ctx.CanSeeTarget())
                _ctx.Owner.EnterCombat();
            else
                _ctx.Owner.EnterReposition();
        }

        public void Exit()
        {
            _ctx.Animator.ResetTrigger(EnemyAnimParams.Reload);
        }
    }
}
