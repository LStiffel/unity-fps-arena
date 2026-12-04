using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace MyFPS.Level.Editor
{
    /// <summary>
    /// Component tool for <see cref="BlockoutBox"/>, listed in the Scene view Tools overlay whenever a block is
    /// selected (shortcut: B). Draws one handle per face, in the block's own axes, independent of the Gizmos toggle:
    /// drag = move that face, Shift+drag = resize symmetrically, Ctrl+drag = pull a new block out of the face.
    /// A disc around the center turns the block around Y (snapped to the rotation snap); Shift+R turns the
    /// selected blocks by one rotation step. Openings of a box get a rectangle with edge dots (resize) and a
    /// center square (move).
    /// Faces of a block turned by a multiple of 90° snap to an absolute world grid (not relative to where the drag
    /// started), so edges always land on grid lines. On other angles the world grid can't line up with the faces,
    /// so the size snaps instead.
    /// </summary>
    [EditorTool("Blockout Edit", typeof(BlockoutBox))]
    public class BlockoutBoxTool : EditorTool
    {
        private static readonly Vector3[] Axes = { Vector3.right, Vector3.up, Vector3.forward };
        private static readonly Color RotationColor = new Color(1f, 0.8f, 0.2f);
        private static readonly Color OpeningColor = new Color(0.2f, 0.9f, 1f);
        private static readonly Color OpeningFill = new Color(0.2f, 0.9f, 1f, 0.1f);

        // Block being pulled out of a face by a Ctrl+drag. The source block stays selected (and unchanged) until
        // the mouse is released, so its face handle keeps the drag; then the new block gets selected.
        private static BlockoutBox _extruded;
        private static int _extrudeUndoGroup;

        private GUIContent _icon;

        public override GUIContent toolbarIcon =>
            _icon ??= new GUIContent(EditorGUIUtility.IconContent("EditCollider").image, "Blockout Edit (B)");

        [Shortcut("Blockout/Edit Box Tool", typeof(SceneView), KeyCode.B)]
        private static void ActivateTool()
        {
            if (Selection.GetFiltered<BlockoutBox>(SelectionMode.Editable).Length > 0)
                ToolManager.SetActiveTool<BlockoutBoxTool>();
            else if (Selection.GetFiltered<BlockoutWall>(SelectionMode.Editable).Length > 0)
                ToolManager.SetActiveTool<BlockoutWallTool>();
        }

        [Shortcut("Blockout/Rotate Block", typeof(SceneView), KeyCode.R, ShortcutModifiers.Shift)]
        private static void RotateSelected()
        {
            BlockoutBox[] boxes = Selection.GetFiltered<BlockoutBox>(SelectionMode.Editable);
            if (boxes.Length == 0) return;

            float step = BlockoutBoxEditor.RotationSnap > 0f ? BlockoutBoxEditor.RotationSnap : 90f;
            foreach (BlockoutBox box in boxes)
            {
                Undo.RecordObjects(new Object[] { box, box.transform }, "Rotate Blockout Block");
                box.Yaw += step;
                box.Rebuild();
            }
        }

        public override void OnToolGUI(EditorWindow window)
        {
            if (!(window is SceneView)) return;

            if (_extruded != null && GUIUtility.hotControl == 0) FinishExtrude();

            foreach (Object t in targets)
            {
                if (t is BlockoutBox box && (DrawFaceHandles(box) || DrawRotationHandle(box) || DrawOpeningHandles(box))) return;
            }
        }

        #region Opening Handles

        /// <summary>
        /// Draws each opening of a box as a rectangle on its face, with a dot on each edge to resize it and a
        /// square in the middle to move it. Edges snap like the faces (to the world grid when the block is
        /// grid-aligned). Returns true if one of them was dragged this event.
        /// </summary>
        private static bool DrawOpeningHandles(BlockoutBox box)
        {
            if (box.Shape != BlockoutShape.Box || box.Openings.Count == 0) return false;

            Vector3 half = box.Size * 0.5f;
            float snap = BlockoutBoxEditor.Snap;

            using (new Handles.DrawingScope(Matrix4x4.TRS(box.transform.position, box.transform.rotation, Vector3.one)))
            {
                for (int i = 0; i < box.Openings.Count; i++)
                {
                    BlockoutOpening o = box.Openings[i];
                    BlockoutBox.FaceAxes(o.Face, out int n, out int u, out int v);
                    float plane = BlockoutBox.IsPositive(o.Face) ? half[n] : -half[n];

                    Vector3 Point(float pu, float pv)
                    {
                        Vector3 p = Vector3.zero;
                        p[n] = plane; p[u] = pu; p[v] = pv;
                        return p;
                    }

                    Vector2 min = o.Center - o.Size * 0.5f, max = o.Center + o.Size * 0.5f;
                    Handles.DrawSolidRectangleWithOutline(
                        new[] { Point(min.x, min.y), Point(max.x, min.y), Point(max.x, max.y), Point(min.x, max.y) },
                        OpeningFill, OpeningColor);
                    Handles.color = OpeningColor;

                    // Edges: index 0 = along u, 1 = along v.
                    for (int e = 0; e < 4; e++)
                    {
                        int k = e / 2;
                        bool high = e % 2 == 1;
                        int axis = k == 0 ? u : v;
                        Vector3 dir = Vector3.zero;
                        dir[axis] = high ? 1f : -1f;
                        Vector3 mid = k == 0
                            ? Point(high ? max.x : min.x, o.Center.y)
                            : Point(o.Center.x, high ? max.y : min.y);

                        EditorGUI.BeginChangeCheck();
                        Vector3 moved = Handles.Slider(mid, dir, HandleUtility.GetHandleSize(mid) * 0.06f, Handles.DotHandleCap, 0f);
                        if (!EditorGUI.EndChangeCheck()) continue;

                        float value = SnapOpeningEdge(box, axis, moved[axis]);
                        Vector2 newMin = min, newMax = max;
                        if (high) newMax[k] = Mathf.Max(value, min[k] + snap);
                        else newMin[k] = Mathf.Min(value, max[k] - snap);

                        Undo.RecordObject(box, "Resize Blockout Opening");
                        o.Center = (newMin + newMax) * 0.5f;
                        o.Size = newMax - newMin;
                        box.Rebuild();
                        return true;
                    }

                    // Move: snaps the bottom-left corner, so the edges stay on the grid.
                    Vector3 center = Point(o.Center.x, o.Center.y);
                    Vector3 uDir = Vector3.zero, vDir = Vector3.zero, normal = Vector3.zero;
                    uDir[u] = 1f; vDir[v] = 1f; normal[n] = 1f;
                    EditorGUI.BeginChangeCheck();
                    Vector3 movedCenter = Handles.Slider2D(center, normal, uDir, vDir,
                        HandleUtility.GetHandleSize(center) * 0.08f, Handles.RectangleHandleCap, 0f);
                    if (!EditorGUI.EndChangeCheck()) continue;

                    Undo.RecordObject(box, "Move Blockout Opening");
                    o.Center = new Vector2(
                        SnapOpeningEdge(box, u, movedCenter[u] - o.Size.x * 0.5f) + o.Size.x * 0.5f,
                        SnapOpeningEdge(box, v, movedCenter[v] - o.Size.y * 0.5f) + o.Size.y * 0.5f);
                    box.Rebuild();
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Snaps an opening edge at <paramref name="local"/> along the block's local <paramref name="axis"/>:
        /// to the world grid when that axis lines up with a world axis, else to whole snap steps from the center.
        /// </summary>
        internal static float SnapOpeningEdge(BlockoutBox box, int axis, float local) =>
            SnapFace(box.transform.position, box.transform.rotation, axis, local, 0f, BlockoutBoxEditor.Snap);

        #endregion

        #region Rotation Handle

        /// <summary>Draws the Y rotation disc of one block. Returns true if it was dragged this event.</summary>
        private static bool DrawRotationHandle(BlockoutBox box)
        {
            Transform tr = box.transform;
            float radius = HandleUtility.GetHandleSize(tr.position) * 0.8f;

            Handles.color = RotationColor;
            EditorGUI.BeginChangeCheck();
            Quaternion rot = Handles.Disc(tr.rotation, tr.position, Vector3.up, radius, false, BlockoutBoxEditor.RotationSnap);
            if (!EditorGUI.EndChangeCheck()) return false;

            Undo.RecordObjects(new Object[] { box, box.transform }, "Rotate Blockout Block");
            float yaw = BlockoutBox.YawOf(rot);
            float snap = BlockoutBoxEditor.RotationSnap;
            box.Yaw = snap > 0f ? Mathf.Round(yaw / snap) * snap : yaw;
            box.Rebuild();
            return true;
        }

        #endregion

        #region Face Handles

        /// <summary>Draws the six face handles of one block. Returns true if one of them was dragged this event.</summary>
        private static bool DrawFaceHandles(BlockoutBox box)
        {
            Vector3 center = box.transform.position;
            Quaternion rot = box.transform.rotation;
            // Local bounds, relative to the block's center and in its own axes.
            Vector3 max = box.Size * 0.5f, min = -max;
            float snap = BlockoutBoxEditor.Snap;

            using (new Handles.DrawingScope(Matrix4x4.TRS(center, rot, Vector3.one)))
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        Vector3 dir = side == 0 ? -Axes[axis] : Axes[axis];
                        Vector3 facePos = Vector3.zero;
                        facePos[axis] = side == 0 ? min[axis] : max[axis];

                        Handles.color = axis == 0 ? Handles.xAxisColor : axis == 1 ? Handles.yAxisColor : Handles.zAxisColor;
                        float handleSize = HandleUtility.GetHandleSize(facePos) * 0.12f;

                        EditorGUI.BeginChangeCheck();
                        Vector3 moved = Handles.Slider(facePos, dir, handleSize, Handles.CubeHandleCap, 0f);
                        if (!EditorGUI.EndChangeCheck()) continue;

                        float opposite = side == 0 ? max[axis] : min[axis];

                        if (_extruded != null || Event.current.control)
                        {
                            float value = SnapFace(center, rot, axis, moved[axis], facePos[axis], snap);
                            ExtrudeFace(box, center, rot, min, max, axis, side, value);
                            return true;
                        }

                        Vector3 newMin = min, newMax = max;
                        if (Event.current.shift)
                        {
                            // Symmetric: the opposite face moves by the same amount the other way.
                            float value = SnapFace(center, rot, axis, moved[axis], 0f, snap * 0.5f);
                            float delta = value - facePos[axis];
                            if (side == 0) { newMin[axis] += delta; newMax[axis] -= delta; }
                            else { newMax[axis] += delta; newMin[axis] -= delta; }
                            if (newMax[axis] - newMin[axis] < snap - 0.0001f) return true;
                        }
                        else
                        {
                            // Never let a face cross its opposite face: keep at least one snap step of thickness.
                            float value = SnapFace(center, rot, axis, moved[axis], opposite, snap);
                            if (side == 0) newMin[axis] = Mathf.Min(value, opposite - snap);
                            else newMax[axis] = Mathf.Max(value, opposite + snap);
                        }

                        Undo.RecordObjects(new Object[] { box, box.transform }, "Resize Blockout Block");
                        box.SetLocalBounds(newMin, newMax);
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Snaps a face position along one of the block's local axes. If that axis lines up with a world axis
        /// (always true for Y, and for X / Z at multiples of 90°), the face snaps to the absolute world grid.
        /// Otherwise its distance from <paramref name="reference"/> snaps to a multiple of <paramref name="step"/>.
        /// </summary>
        private static float SnapFace(Vector3 center, Quaternion rot, int axis, float local, float reference, float step)
        {
            Vector3 worldDir = rot * Axes[axis];
            for (int w = 0; w < 3; w++)
            {
                if (Mathf.Abs(worldDir[w]) < 0.9999f) continue;
                float sign = Mathf.Sign(worldDir[w]);
                float world = center[w] + sign * local;
                return (BlockoutBoxEditor.SnapValue(world) - center[w]) * sign;
            }
            return reference + Mathf.Round((local - reference) / step) * step;
        }

        /// <summary>
        /// Ctrl+drag on a face: creates (on the first drag step) or resizes a new block that shares the face's
        /// footprint and reaches from the face out to the dragged position, at least one snap step deep.
        /// The new block has the same rotation. It's a plain box, except out of a cylinder (to stack pillars) or
        /// out of the top / bottom of an arc (to stack curved walls).
        /// </summary>
        private static void ExtrudeFace(BlockoutBox source, Vector3 center, Quaternion rot, Vector3 min, Vector3 max,
            int axis, int side, float value)
        {
            float snap = BlockoutBoxEditor.Snap;
            Vector3 newMin = min, newMax = max;
            if (side == 0)
            {
                newMax[axis] = min[axis];
                newMin[axis] = Mathf.Min(value, min[axis] - snap);
            }
            else
            {
                newMin[axis] = max[axis];
                newMax[axis] = Mathf.Max(value, max[axis] + snap);
            }

            Vector3 worldCenter = center + rot * ((newMin + newMax) * 0.5f);
            Vector3 size = newMax - newMin;

            if (_extruded == null)
            {
                _extrudeUndoGroup = Undo.GetCurrentGroup();
                var renderer = source.GetComponent<MeshRenderer>();
                bool keepShape = source.Shape == BlockoutShape.Cylinder || (source.Shape == BlockoutShape.Arc && axis == 1);
                BlockoutShape shape = keepShape ? source.Shape : BlockoutShape.Box;
                GameObject go = BlockoutBoxEditor.CreateBlockObject(source.name, shape, worldCenter, rot, size, renderer.sharedMaterial);
                var block = go.GetComponent<BlockoutBox>();
                if (keepShape) block.CopyShapeFrom(source);
                block.Rebuild();
                go.transform.SetParent(source.transform.parent, true);
                go.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);
                go.name = GameObjectUtility.GetUniqueNameForSibling(source.transform.parent, source.name);
                go.layer = source.gameObject.layer;
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(source.gameObject));
                Undo.RegisterCreatedObjectUndo(go, "Extrude Blockout Block");
                _extruded = block;
                return;
            }

            Undo.RecordObjects(new Object[] { _extruded, _extruded.transform }, "Extrude Blockout Block");
            _extruded.transform.SetPositionAndRotation(worldCenter, rot);
            _extruded.Size = size;
            _extruded.Rebuild();
        }

        private static void FinishExtrude()
        {
            Undo.CollapseUndoOperations(_extrudeUndoGroup);
            Selection.activeGameObject = _extruded.gameObject;
            _extruded = null;
        }

        #endregion
    }
}
