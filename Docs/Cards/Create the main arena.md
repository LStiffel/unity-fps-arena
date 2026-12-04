# Create the main arena

Label: Level

**Why:**

It's an arena game, so we need a main arena to fight in. Right now we only have `SampleScene`, a flat test floor with a few loose cubes. That's fine for testing mechanics, but it doesn't show how the movement, the shooting and the enemy AI play in a real fight.

The main arena is also where the next systems will be tested and tuned (enemy waves from `RoundManager`, cover for the enemy AI), so they need a proper space to build on.

**What:**

A big, closed arena that is mostly open, with some verticality. In more detail:

1. **Big:** about 60 x 60 m to start (a full sprint across takes about 8 s at 8 m/s). Change the size after playtesting, not before
2. **Closed:** walls all around, high enough that the player can't jump or climb out, and no holes to fall through. No invisible walls
3. **Pretty open:** one main open space with long sightlines, broken up by scattered cover (low walls, pillars, crates). The longest clear sightlines should be about 30-40 m (enemies engage up to 30 m and prefer 10-20 m, see `EnemyProfile`). No corridors and no closed rooms
4. **A bit of verticality:** 2 levels, maybe 3: the ground plus some raised platforms or walkways about 3-4 m high, reached by ramps and stairs. Enemies must be able to walk up too (NavMesh), so no jump-only paths. Small steps (0.5-0.9 m) can be jumped by the player (jump height 1 m)
5. **Ready for the next cards:** a few marked spawn points for enemies (empty GameObjects, e.g. on the edges) and one for the player, plus enough cover for the "Cover for reload" point in "Improve AI of the Enemy"

Not in scope: final art / lighting pass, other maps, the wave / round flow itself (only the spawn points), destructible or moving parts.

**How:**

- New scene `Assets/Scenes/MainArena.unity`. Keep `SampleScene` as the test scene
- Build everything with the blockout tool (`BlockoutBox`, `Assets/Scripts/Level/BlockoutBox.cs`): add a box, press **B** for the Blockout Edit tool, drag a face to move it, Shift+drag to resize symmetrically, Ctrl+drag to pull a new box out of a face. Faces snap to the world grid, so walls and floors line up. Boxes are axis-aligned only: to turn a wall, swap its X/Z size
- Order: floor and outer walls first → the raised platforms and their ramps → cover pieces → spawn points. Group them under parent objects (`Floor`, `Walls`, `Platforms`, `Cover`, `Spawns`) to keep the hierarchy readable
- Ramps: `BlockoutBox` can't be rotated, so use stairs made of boxes (steps of about 0.3 m high, under the NavMesh agent's step height) or a plain ProBuilder / scaled cube for the few sloped ramps
- Bake the NavMesh for the arena (same setup as `SampleScene`, which already has NavMesh assets) and check that the platforms are connected to the ground (no islands)
- Add the Player prefab, a `RoundManager` and a few enemies to test
- Test:
  - walk and sprint the full arena: every area can be reached, no spot where the player gets stuck or can leave the map
  - fight 1 enemy, then 4+ enemies: enemies find firing spots on both levels, there's somewhere to break line of sight, and no spot lets the player (or an enemy) win without moving
  - check that the NavMesh covers the platforms and that enemies use the ramps
- Assets (optional, after the blockout plays well): the desert environment pack (`Assets/DowloadedAssets/desert-environment`) can replace some cover boxes with rocks / props. Keep the colliders simple (boxes) so the NavMesh and the AI's line-of-sight checks stay predictable
- Reference: the "blockout" / "greybox" level design talks and articles (e.g. the GDC level design workshops, the Doom 2016 / Doom Eternal arena design talks for open combat spaces with verticality)
