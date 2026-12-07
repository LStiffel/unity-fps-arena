# FPS Arena (Unity 6)

A first-person arena shooter built in **Unity 6 (6000.4) with URP**. It's my first 3D game. I built it alone, from the player controller and the gunplay to the enemy AI and a custom level-design tool for the Unity editor.

The goal is fast, dynamic combat: the weapons should feel good to shoot, and the enemies should be fair opponents, not bullet sponges.

<!-- TODO: add a gameplay GIF / video here -->

**Status:** in progress. The core is done (movement, weapons, game feel, enemy AI, hit feedback). Right now I'm building the main arena and improving the AI.

---

## Highlights

### Player and gunplay
- **Player controller** on a `CharacterController`, using the new **Input System**: walk, sprint, crouch, jump. Enemies aren't treated as ground, so the player slides off their heads instead of standing on them
- **Data-driven weapon system** (`WeaponData` ScriptableObjects): semi-auto, full-auto, burst and bolt-action fire modes, hitscan or projectile, magazine and reload, aim-down-sights
- **Hitscan** with **pooled** bullet trails, impact particles and decals. Shaders are warmed up at load time so the first shot doesn't hitch
- **Weapon viewmodel** drawn by a URP overlay camera, so the gun never clips into walls. Its FOV stays matched to the world camera during ADS and FOV kick

### Game feel
- **Spring/damper procedural recoil**, with separate hip-fire and ADS values
- **Weapon sway and bob**, driven by the player's real speed (walking into a wall doesn't bob the gun)
- **FOV kick**, upgraded muzzle flash (VFX Graph) and bullet impacts
- **Hit feedback**: hitmarker UI and hit / headshot / kill sounds, decoupled through an event (`HitFeedback`) so weapons never reference the UI. The placeholder sounds are made by an editor script I wrote (`HitSoundGenerator`)

### Enemy AI (`Assets/Scripts/Combat/Enemies/`)
- **State machine**: Idle → Reposition ⇄ Combat → Reload. States are in `EnemyStates.cs`, shared queries in `EnemyContext.cs`
- **Firing position finder**: samples points on the NavMesh in a ring around the player at the enemy's preferred distance, drops the ones too close to other enemies, and keeps the closest one with line of sight
- **Fair accuracy model**: each shot first rolls hit or miss. A miss is aimed just outside the player's body, so it reads as a visible near-miss, not random spread. There is an aim warm-up when the enemy spots the player, and accuracy drops when the enemy shoots while moving
- **Backs off while shooting** when the player rushes it (straight back first, then diagonals and sideways, so an enemy with its back to a wall strafes along it)
- **Procedural spine aim** on top of **Animation Rigging**. Aiming is measured from a pivot on the rifle's axis, not from the muzzle, and the pitch is clamped. This fixed the aim overshooting and flipping when the player is right next to the enemy
- The enemy's **low-poly character model** is my own (animations from Mixamo)
- **Hitboxes** per body part (headshots), a hit flash, a death effect, and an editor script that builds the enemy's Animator Controller
- Difficulty is data-driven (`EnemyProfile` ScriptableObject)

### Level-design tooling (`Assets/Scripts/Level/`, `Assets/Editor/`)
A custom **blockout tool** for greyboxing levels quickly in the Scene view:
- **`BlockoutBox`**: blocks set by a center and a size, with faces that snap to the world grid. Drag a face to move it, Shift+drag to resize symmetrically, Ctrl+drag to extrude a new block. It has a custom `EditorTool` (shortcut **B**) and world-space grid UVs (triplanar Shader Graph)
- Shapes: box, ramp, stairs, cylinder, arc (curved wall), and **hollow rooms with door / window / hatch openings**. Openings are built without boolean operations: the block is split on a grid at every opening edge, then merged into box colliders and greedy-meshed quads, so the NavMesh and the AI's line-of-sight raycasts stay predictable
- **`BlockoutWall`**: draws walls along a path, open or closed, and can merge walls

### Other
- Interaction system (`Interactable` base class with a custom inspector, plus event-only interactables and a keypad)
- `RoundManager`: starts the round that turns enemies hostile (base for the upcoming wave system)

## How I work
I planned the project as **cards on a kanban board** (Backlog → Ready → In progress → Testing → Done). Each card is written as **Why / What / How**: the problem, the scope (and what's not in scope), the plan, and how to test it. A few examples are in [`Docs/Cards`](Docs/Cards), such as the analysis of the [enemy aim bug at close range](Docs/Cards/Solve%20the%20problem%20when%20the%20player%20is%20too%20close%20to%20the%20enemy.md) and the [blockout tool upgrade](Docs/Cards/Improve%20the%20blockout%20tool.md).

## Tech
Unity 6000.4 · URP 17 · C# · Input System · AI Navigation (NavMesh) · Animation Rigging · Cinemachine · VFX Graph · Shader Graph · ProBuilder

## Project structure
```
Assets/
  Scripts/
    Player/         movement, look, health, interaction, hitmarker UI
    Combat/         weapons, hitscan / projectiles, damage, hit feedback
      Enemies/      AI state machine, firing positions, rifle shooter, spine aim, hitboxes
    Feel_Effects/   recoil, weapon sway / bob, FOV kick
    Level/          blockout tool (BlockoutBox, BlockoutWall)
    Game/           round management
  Editor/           Scene view tools, inspectors, generators
  Scenes/           MainArena (WIP), SampleScene (test scene)
Docs/Cards/         design cards (Why / What / How)
```

## Running the project
1. Open the folder with **Unity 6000.4.2f1** (or a newer 6000.4 version)
2. Open `Assets/Scenes/SampleScene.unity` and press Play

**Note:** the third-party art packs (weapon models and environment / texture packs from the Unity Asset Store and devassets.com) are **not included** in this repository, because their licenses don't allow redistributing them. Some props and weapon meshes will show up as missing in the editor, but all the code and the scenes are here. The weapon sounds come from Asset Store packs too: after importing them, run `python Tools/Audio/build_weapon_sounds.py` to rebuild the player rifle's empty click and reload (see `Assets/Audio/CREDITS.md`).

Controls: WASD to move, mouse to look, Shift to sprint, Ctrl to crouch, Space to jump, left click to shoot, right click to aim, R to reload, E to interact.
