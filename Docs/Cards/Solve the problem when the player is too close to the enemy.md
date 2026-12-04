# Solve the problem when the player is too close to the enemy

Label: AI

**Why:**

When the player gets close to an enemy (about 3 m or less), the enemy's aim goes wrong:

- The torso bends down hard and the rifle points at the player's feet or into the ground instead of the chest
- Very close (about 1 m or less, the player almost touching the rifle), the spine can twist sharply or flip, and the rifle points sideways or backward
- If the player circles around the enemy, the body turn and the spine twist can't keep up, so the rifle trails behind the player
- The shots themselves still come out and hit fairly (the shooter aims at the player's collider center), so what the player sees doesn't match where the bullets go

This breaks immersion. Getting close to an enemy will happen a lot in an arena game, so it has to look right.

**Likely causes** (found in the code, to confirm in Play mode):

1. **The aim target and the shot target are different points.** `EnemySpineAim` aims at `_targetTransform.position` (the player root, probably at the feet), while `EnemyRifleShooter` aims at `GetTargetCenter()` (collider bounds center). Far away, the angle between the two is tiny. Close up it gets big: with the muzzle at about 1.4 m high and the target at the feet, the downward angle is about 35° at 2 m and about 55° at 1 m
2. **Nothing limits the up/down angle.** `AimAtTarget()` applies the full `FromToRotation` to the spine, 5 iterations per frame. `_verticalLimit` (45°) is declared but never used
3. **The muzzle is in front of the pivot.** The spine bone rotates around the chest, but the aim direction is measured from the muzzle, about 0.5-0.8 m in front. Each spine rotation moves the muzzle, so close up the solve overshoots and swings. Once the target is between the chest and the muzzle, `toTarget` points backward and the solve flips
4. **The body turns too late.** The body only turns once the target is more than 20° off (`_horizontalLimit`), and the spine twist is capped at 60° (`_maxYawCorrection`). A player strafing around the enemy at 1-2 m moves through those angles very quickly
5. **Backing off can't create distance.** The enemy backs off at 1.4 m/s (`BackOffSpeed`), while the player runs much faster (up to 8 m/s sprint). A player who wants to stay close always can, so the enemy has to look right at close range too

**What:**

The enemy should look like it is aiming at the player at any distance, including point blank, and the rifle should point where the bullets go.

1. **Same target for aiming and shooting:** the spine aims at the same point the shooter uses (the collider center / chest), not the player's root
2. **Stable aim close up:** measure the aim from a point that doesn't move when the spine rotates, clamp the up/down angle, and never flip
3. **Body turn keeps up:** the closer the player, the faster and earlier the body turns, so circling the enemy doesn't leave the rifle behind
4. **Point blank (player closer than about 1.2 m):** stop trying to aim through the player. Either hold the last good aim (rifle level at chest height) and keep backing off, or play a short shove / step-back. Start with the simple option (hold aim + back off), the shove is an extra

Not in scope: melee attacks, a full close-range enemy behaviour (e.g. switching weapon), the general AI improvements from the "Improve AI of the Enemy" card.

**How:**

- Everything is in `Assets/Scripts/Combat/Enemies/`: `EnemySpineAim.cs` (aim solve), `EnemyRifle/EnemyRifleShooter.cs` (shot target), `EnemyStates.cs` (`EnemyCombatState`, back-off)
- First, confirm the causes: put the player at 5 m, 2 m, 1 m and 0.5 m from a still enemy, draw `_aimTransform.forward` and the line to the target with `DebugDrawLine`, and check where the Player root pivot is
- 1: expose an aim point from the shooter (e.g. make `GetTargetCenter()` public, or `Enemy` gives a `Func<Vector3>` to `EnemySpineAim`) and use it everywhere `EnemySpineAim` reads `_targetTransform.position`. Keep the `Target` override used for test dummies working
- 2: in `AimAtTarget()`, build the direction from a point behind the muzzle on the rifle's axis (e.g. the spine bone position projected onto the muzzle's forward line), not from the muzzle itself. Clamp the pitch to `_verticalLimit` and use the current muzzle forward as a fallback when the target is too close (`toTarget` shorter than the muzzle offset). Fewer iterations may be enough once the lever-arm problem is gone
- 3: in `Update()`, scale `_horizontalLimit` down and `_bodyTurnSpeed` up when the distance gets small (e.g. lerp over 0-4 m). Expose the numbers as serialized fields so they can be tuned
- 4: in `EnemyCombatState`, add a "point blank" distance (in `EnemyProfile`, with the other engagement numbers). Under it, keep the last valid aim and keep backing off. `TryFire()` can stay as is: the shooter's `_maxAimAngle` check already stops shots the rifle isn't pointing at
- Test: still player at several distances, player circling the enemy while strafing, player walking into the enemy, player above / below on a slope or stairs. Also check that aiming at 10-30 m isn't changed (the pitch clamp must not cut normal shots)
- Reference: aim offset / "look at" IK with a pivot at the chest is the standard setup (Unity Animation Rigging Multi-Aim Constraint docs, the Unreal Aim Offset docs)
