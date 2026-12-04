using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace MyFPS.Combat
{
    /// <summary>
    /// Picks a spot the enemy can shoot the target from: samples points on the NavMesh in a ring around the
    /// target (the profile's preferred distance), drops the ones too close to other enemies, then takes the
    /// nearest one that has line of sight. Built for an open arena, so a handful of samples is plenty.
    /// </summary>
    public static class EnemyFiringPositionFinder
    {
        private const int Directions = 12;
        private const int RingsPerDirection = 2;
        private const float NavMeshSnapDistance = 2f;

        private struct Candidate
        {
            public Vector3 Position;
            public float Cost;
        }

        private static readonly float[] BackOffAngles = { 0f, 45f, -45f, 90f, -90f };
        private static readonly List<Candidate> s_candidates = new List<Candidate>(Directions * RingsPerDirection);

        public static bool TryFind(EnemyContext context, out Vector3 position)
        {
            EnemyProfile profile = context.Profile;
            Vector3 self = context.Self.position;
            Vector3 target = context.Target.position;

            // Start the ring on the enemy's side of the target, so the cheapest spots are tried first
            Vector3 fromTarget = self - target;
            fromTarget.y = 0f;
            float baseAngle = fromTarget.sqrMagnitude > 0.01f
                ? Mathf.Atan2(fromTarget.z, fromTarget.x)
                : Random.value * Mathf.PI * 2f;

            s_candidates.Clear();
            for (int i = 0; i < Directions; i++)
            {
                float angle = baseAngle + (i + Random.Range(-0.3f, 0.3f)) * (Mathf.PI * 2f / Directions);
                Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));

                for (int ring = 0; ring < RingsPerDirection; ring++)
                {
                    float t = (ring + Random.value) / RingsPerDirection;
                    float distance = Mathf.Lerp(profile.PreferredDistance.x, profile.PreferredDistance.y, t);

                    if (!NavMesh.SamplePosition(target + direction * distance, out NavMeshHit hit,
                            NavMeshSnapDistance, NavMesh.AllAreas))
                        continue;

                    if (IsClaimedByOther(context, hit.position, profile.Spacing)) continue;

                    s_candidates.Add(new Candidate
                    {
                        Position = hit.position,
                        // Straight-line distance stands in for path length — good enough on an open map
                        Cost = Vector3.Distance(self, hit.position),
                    });
                }
            }

            s_candidates.Sort((a, b) => a.Cost.CompareTo(b.Cost));

            // Raycasts are the expensive part, so only test candidates in order until one works
            foreach (Candidate candidate in s_candidates)
            {
                if (context.Shooter.HasLineOfSight(context.EyePositionAt(candidate.Position)))
                {
                    position = candidate.Position;
                    return true;
                }
            }

            position = default;
            return false;
        }

        /// <summary>
        /// A spot a few metres further from the target, for backing off while shooting. Tries straight back
        /// first, then diagonals and sideways, so an enemy with its back to a wall strafes along it instead.
        /// </summary>
        public static bool TryFindBackOff(EnemyContext context, float stepDistance, out Vector3 position)
        {
            Vector3 self = context.Self.position;
            Vector3 away = self - context.Target.position;
            away.y = 0f;
            away = away.sqrMagnitude > 0.01f ? away.normalized : -context.Self.forward;

            // Random side, so backing-off enemies don't all drift the same way
            float sideSign = Random.value < 0.5f ? 1f : -1f;

            foreach (float angle in BackOffAngles)
            {
                Vector3 direction = Quaternion.AngleAxis(angle * sideSign, Vector3.up) * away;
                if (!NavMesh.SamplePosition(self + direction * stepDistance, out NavMeshHit hit, 1f, NavMesh.AllAreas))
                    continue;

                // A NavMesh raycast hit means a wall or edge is in the way
                if (NavMesh.Raycast(self, hit.position, out _, NavMesh.AllAreas)) continue;

                position = hit.position;
                return true;
            }

            position = default;
            return false;
        }

        private static bool IsClaimedByOther(EnemyContext context, Vector3 point, float spacing)
        {
            float spacingSqr = spacing * spacing;
            foreach (Enemy other in Enemy.Active)
            {
                if (other == context.Owner) continue;
                if ((other.ClaimedPosition - point).sqrMagnitude < spacingSqr) return true;
            }
            return false;
        }
    }
}
