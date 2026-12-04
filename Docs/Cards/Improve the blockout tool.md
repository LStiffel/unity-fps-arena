# Improve the blockout tool

Label: Level

**Why:**

The blockout tool (`BlockoutBox`) can only make full boxes: nothing at an angle, nothing rounded, nothing that isn't perpendicular. Rotation and scale are reset every frame on purpose, and the only shape is the box. That's not enough to build the main arena ("Create the main arena"), which needs:

- ramps that the player and the enemies (NavMesh) can walk up to the raised platforms
- walls and cover that aren't aligned with the grid (diagonal corners, angled cover)
- rounded pieces (pillars, curved walls) so the arena isn't only right angles

The workarounds in the arena card (stairs made of boxes, loose ProBuilder cubes for ramps) mix two tools, lose the grid snapping and the face handles, and are slow to tweak during playtesting.

**What:**

Keep what works today (center + size, no hidden pivot, faces that snap to the grid, drag / Shift+drag / Ctrl+drag on faces, world-space grid UVs), and add the shapes and angles the arena needs. In order of priority, each point can be done and tested on its own:

1. **Rotation around Y:** a block can be turned around the vertical axis, snapping to 15° steps by default (45° and 90° cover most cases). The face handles and the size work in the block's own axes, so a turned wall is still resized by dragging its faces. Rotations around X / Z stay blocked (slopes come from shapes, not from tilting)
2. **Ramp / wedge shape:** a block whose top slopes from one edge to the other, with a direction (which side is high). Its size gives the slope, and the inspector shows the angle, with a warning above 45° (the NavMesh agent and the player's `CharacterController` both have a 45° slope limit)
3. **Stairs shape:** steps generated inside the block's size from a step height (default 0.25 m, under the player's 0.3 m step offset and the agent's 0.75 m climb). Easier to tweak than stacked boxes
4. **Cylinder shape:** round pillars, with a number of sides (e.g. 8-24). The size gives the diameter, so it still snaps like a box
5. **Curved wall shape:** a piece of a ring (inner radius, thickness, height, angle from 0 to 360°) for rounded walls and corners of the arena
6. **Hollow shapes and openings:** a "Hollow" option on the box (and later the cylinder): the block keeps its outer size and gets a wall thickness, with an optional floor and roof, e.g. a room with 4 walls. Openings (door, window, hatch) are rectangles placed on a wall, floor or roof (width, height, position along the face), snapping to the grid. On a solid box an opening goes all the way through (a wall with a door, a tunnel under a platform, a hatch in a walkway)

All shapes keep the same rules: one component, center + size, grid snapping, world-space grid UVs, a collider that matches the mesh, and they work with the existing menu (**GameObject > Blockout**), the **B** tool and Ctrl+drag extrude.

Not in scope: free-form mesh editing (moving single vertices or edges), real boolean operations (cutting any shape out of any other; openings in 6 are only rectangles on flat faces), openings in curved walls, tilting blocks around X / Z, final art. If something needs that, use ProBuilder for that one piece.

**How:**

- Files: `Assets/Scripts/Level/BlockoutBox.cs` (data, mesh, collider), `Assets/Editor/BlockoutBoxTool.cs` (Scene view handles), `Assets/Editor/BlockoutBoxEditor.cs` (inspector, menu items)
- First, decide between extending our tool and switching to ProBuilder (already installed, 6.0.9, has stairs / cylinders / arches and rotation). Try building one ramp + one diagonal wall + one pillar with ProBuilder in 10 minutes. If the workflow is fine, the card becomes "use ProBuilder for these shapes" and stops there. Otherwise, extend `BlockoutBox` as below (the main reason to keep ours: absolute grid snapping of faces, and one simple size field)
- 1, rotation:
  - in `Update()`, only reset X / Z rotation and the scale; keep Y, snapped to a "Rotation Snap" (EditorPrefs, like `Snap`)
  - the mesh is built in local space and the collider is already local, so only the UVs need care: compute them from the world position of each vertex (as today), so the grid texture still lines up
  - `Min` / `Max` become local (center ± size/2 in the block's axes). In `BlockoutBoxTool`, draw the face handles with `Handles.matrix = transform.localToWorldMatrix` and snap in local space. For a block at 0° nothing changes. For a turned block, snapping to the world grid doesn't make sense, so snap the size (and the center to the grid)
  - add a Y rotation handle (a disc, or a Shift+R shortcut that turns by the snap step)
  - check that "Convert Selected To Blockout Boxes" still works (it uses world bounds, so it's only right for unrotated sources: keep it like that, or read the source's Y rotation)
- 2-5, shapes:
  - add a `Shape` enum field (`Box`, `Ramp`, `Stairs`, `Cylinder`, `Arc`) plus the few settings each one needs (ramp direction, step height, sides, arc angle / thickness), shown only for the selected shape in the inspector
  - split `BuildMesh` into one function per shape. Every shape fits inside the same center ± size/2 volume, so the face handles keep working unchanged
  - colliders: `BoxCollider` for `Box`, a `MeshCollider` from the generated mesh for the others (convex for `Ramp` / `Cylinder`, not convex for `Stairs` / `Arc`; it's static level geometry so that's fine). Remove the `RequireComponent(typeof(BoxCollider))` and add / remove the right collider when the shape changes
  - ramp UVs: project on the slope plane, not the top face, so the grid isn't stretched
- 6, hollow shapes and openings:
  - add a `Hollow` toggle with `WallThickness`, `HasFloor`, `HasRoof`, and a list of openings (`Face`, `Offset`, `Width`, `Height`, plus door / window / hatch presets)
  - no boolean cutting: build each wall from the rectangles *around* its openings (split the face into up to 4 strips: below, above, left and right of each hole), plus the inner faces of the hole (its thickness). Several openings on one wall: sort them along the wall and fill the gaps between them
  - colliders: one `BoxCollider` per wall piece (on child objects or as several colliders on the block), not a `MeshCollider`, so the AI's line-of-sight raycasts and the NavMesh stay predictable. Doors then go through the NavMesh on their own
  - Scene view: draw each opening as a rectangle on its face, with handles to move / resize it, snapped to the grid like the faces
  - keep the inside size readable in the inspector (outer size − 2 × thickness), and warn if a door is under 2 m high or 1 m wide (agent height 2 m, radius 0.5 m)
- Order: 1 (rotation) and 2 (ramp) first, they unblock the arena, then 3-6
- Done (2026-11-26): 1-6. Arc = `Arc` shape, it fills the block's size (elliptical unless the size matches a circle, "Make Circular" fixes Size Z). Hollow / openings share one `Thickness` field with the arc; a box with cutouts is split on a 3D grid at every room / opening edge, merged into BoxColliders and greedy-meshed quads. New menu items: **GameObject > Blockout > Arc / Room**
- Test:
  - create each shape from the menu, resize it with the face handles at 0° and at 45°, Ctrl+drag a face, undo / redo every step
  - Ctrl+D a block and edit the copy: the original must not change
  - hollow box: a room with a door, a window and a roof hatch. Walk through the door, shoot through the window, check an enemy walks in through the door after a NavMesh bake and can't see through the walls
  - in a test scene: a 3 m platform with a ramp (about 30°), stairs and a diagonal wall. Bake the NavMesh, check the ramp and the stairs are connected, walk / sprint / jump on them with the player, and have an enemy walk up
  - open `MainArena` and `SampleScene`: the existing boxes must look and behave the same (no change to old data)
- Reference: ProBuilder's shape tool (for the shape list and settings), Unity `EditorTool` / `Handles` docs, and the greybox / blockout level design articles already linked in "Create the main arena"
