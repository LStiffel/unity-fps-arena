# Improve AI of the Enemy

Label: AI

**Why:**

The base enemy AI works (Idle → Reposition ⇄ Combat → Reload, fair accuracy model, firing position finder, back-off when the player is too close), but in a fight the enemy feels like a turret with legs:

- It stands completely still as long as it can see the player (it only moves when the player is closer than 6 m)
- Getting shot changes nothing: no flinch, no aim disruption, no repositioning (`Enemy.HandleHealthChanged` only logs)
- It never looks for cover, and reloads standing in the open
- Every enemy that sees the player shoots at the same time, so damage stacks fast with 4+ enemies
- If no firing spot is found it runs straight at the player, then immediately backs off (looks like dithering)

The game's main objective is dynamic gameplay, so enemies need to move and react, not just shoot.

**What:**

Make the enemy feel like an opponent instead of a target, without making it unfair. Each point below is independent and can be done (and tested) one at a time, in this order of priority:

1. **Move during Combat:** strafe sideways while shooting, and pick a new firing spot every few seconds even with line of sight
2. **React to damage:** flinch (short aim disruption / aim warm-up reset) and sometimes reposition after taking a hit or a burst of hits
3. **Shooting tokens:** only 2-3 enemies are allowed to shoot at the same time, the others reposition or wait. They take turns
4. **Cover for reload:** when the magazine is low/empty, move to a spot without line of sight before reloading. Also reload early when out of sight with a partial magazine
5. **Fix the "no spot found" case:** instead of running straight at the player, move to the closest reachable point and keep searching

Not in scope: stealth / searching for the player (the enemy always knows where the player is, it's an arena game), new enemy types.

**How:**

- Everything is in `Assets/Scripts/Combat/Enemies/`. States are in `EnemyStates.cs`, transitions in `Enemy.cs`, shared queries in `EnemyContext.cs`
- New tuning numbers (strafe distance, reposition interval, flinch duration, max shooters...) go in `EnemyProfile`, so difficulty stays data-driven
- 1: in `EnemyCombatState`, add a timer that picks a sideways point with `NavMesh.SamplePosition` + `NavMesh.Raycast` (same as `TryFindBackOff`), moving at `BackOffSpeed` so the aimed walk clips don't slide. Shooting while moving already lowers accuracy (`ShootingWhileMovingHitChanceMultiplier`)
- 2: subscribe to `HealthComponent.OnHealthChanged` in `Enemy`, call `Shooter.BeginEngagement()` to reset the aim warm-up, and maybe add a short "Flinch" state or animation trigger
- 3: a static token pool (like `Enemy.Active`): Combat requests a token before `TryFire()` and releases it on exit / after a burst
- 4: add a `TryFindCover` in `EnemyFiringPositionFinder` (same ring sampling, but keep candidates where `HasLineOfSight` is **false**)
- Test with 1 enemy, then 4+ enemies, and use the `_logStates` / `_logShots` debug toggles to check the transitions
- Reference: the "attack token" and cover selection talks from GDC (e.g. Doom 2016, Halo AI) cover these ideas
