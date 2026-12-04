using UnityEngine;
using UnityEngine.AI;

namespace MyFPS.Combat
{
    /// <summary>
    /// Everything the enemy states share: component references, the profile, and the few queries several states
    /// need (distance, line of sight, rifle stance). Built once by Enemy.
    /// </summary>
    public class EnemyContext
    {
        // How far through the raise clip the up/down aim starts. Pitching the muzzle onto the target while
        // the rifle is still low makes the enemy arch backward.
        private const float AimStartRaiseProgress = 0.8f;

        public readonly Enemy Owner;
        public readonly Transform Self;
        public readonly Animator Animator;
        public readonly NavMeshAgent Agent;
        public readonly Transform Target;
        public readonly EnemySpineAim SpineAim;
        public readonly EnemyRifleShooter Shooter;
        public readonly EnemyProfile Profile;
        public readonly int UpperBodyLayer;

        /// <summary>
        /// Set while the enemy can't see the target. The next time Combat gets the rifle up it restarts the aim
        /// warm-up, so the first shots after a peek are mostly warnings — the player gets a fair chance to react.
        /// </summary>
        public bool NeedsAimReset = true;

        /// <summary>Where this enemy is heading, if anywhere. Other enemies keep their distance from it.</summary>
        public Vector3? ClaimedPosition;

        public EnemyContext(Enemy owner, Animator animator, NavMeshAgent agent, Transform target,
            EnemySpineAim spineAim, EnemyRifleShooter shooter, EnemyProfile profile)
        {
            Owner = owner;
            Self = owner.transform;
            Animator = animator;
            Agent = agent;
            Target = target;
            SpineAim = spineAim;
            Shooter = shooter;
            Profile = profile;
            UpperBodyLayer = animator.GetLayerIndex(EnemyAnimParams.UpperBodyLayer);
        }

        public Vector3 EyePosition => EyePositionAt(Self.position);
        public Vector3 EyePositionAt(Vector3 feet) => feet + Vector3.up * Profile.EyeHeight;

        /// <summary>Horizontal distance, so height differences don't count as "too close".</summary>
        public float DistanceToTarget
        {
            get
            {
                Vector3 delta = Target.position - Self.position;
                delta.y = 0f;
                return delta.magnitude;
            }
        }

        public bool CanSeeTarget() => Target != null && Shooter.HasLineOfSight(EyePosition);

        public void MoveTo(Vector3 destination, float speed)
        {
            if (!Agent.isActiveAndEnabled || !Agent.isOnNavMesh) return;
            Agent.speed = speed;
            Agent.SetDestination(destination);
            Agent.isStopped = false;
        }

        public void StopMoving()
        {
            if (!Agent.isActiveAndEnabled || !Agent.isOnNavMesh) return;
            Agent.isStopped = true;
            Agent.ResetPath();
        }

        public bool HasArrived =>
            !Agent.isOnNavMesh || (!Agent.pathPending && Agent.remainingDistance <= Agent.stoppingDistance + 0.3f);

        public AnimatorStateInfo RifleState => Animator.GetCurrentAnimatorStateInfo(UpperBodyLayer);

        public bool IsRifleUp()
        {
            AnimatorStateInfo state = RifleState;
            if (state.shortNameHash == EnemyAnimParams.RaiseState)
                return state.normalizedTime >= AimStartRaiseProgress;

            return IsInFiringStance(state);
        }

        public bool IsInFiringStance() => IsInFiringStance(RifleState);

        private static bool IsInFiringStance(AnimatorStateInfo state)
        {
            return state.shortNameHash == EnemyAnimParams.AimState
                || state.shortNameHash == EnemyAnimParams.FireState;
        }
    }
}
