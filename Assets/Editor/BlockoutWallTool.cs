using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditorInternal;
using UnityEngine;

namespace MyFPS.Level.Editor
{
    /// <summary>
    /// Component tool for <see cref="BlockoutWall"/> (shortcut: B, shared with the block tool). Draws each path on
    /// top of the wall with a handle per point: drag = move (snapped to the world grid), Shift+drag an open end =
    /// extend the path with a new point, Ctrl+click = delete. A small dot in the middle of each segment inserts a
    /// point. The green arrow sets the height. In draw mode (inspector "Draw New Path", or GameObject > Blockout >
    /// Wall (Draw)), each click on the wall's base level adds a point to a new path.
    /// </summary>
    [EditorTool("Wall Edit", typeof(BlockoutWall))]
    public class BlockoutWallTool : EditorTool
    {
        private static readonly Color PathColor = new Color(1f, 0.8f, 0.2f);
        private static readonly Color EndColor = new Color(1f, 0.55f, 0.1f);
        private static readonly Color InsertColor = new Color(0.2f, 0.9f, 1f);
        private static readonly Color DeleteColor = new Color(1f, 0.3f, 0.3f);
        private static readonly int PointHint = "BlockoutWallPoint".GetHashCode();
        private static readonly int DrawHint = "BlockoutWallDraw".GetHashCode();

        /// <summary>Wall in draw mode: Scene view clicks add points to its path being drawn.</summary>
        internal static BlockoutWall DrawTarget { get; private set; }
        private static int _drawPath = -1;

        // Shift+drag on an end: the point added at that end, moved instead of the grabbed one until release.
        private static BlockoutWall _extendWall;
        private static int _extendPath, _extendIndex;

        private GUIContent _icon;

        public override GUIContent toolbarIcon =>
            _icon ??= new GUIContent(EditorGUIUtility.IconContent("EditCollider").image, "Wall Edit (B)");

        internal static void StartDrawing(BlockoutWall wall)
        {
            DrawTarget = wall;
            _drawPath = -1;
            Selection.activeGameObject = wall.gameObject;
            // A selection change reaches the ToolManager on a later editor update, so a wall created and selected
            // just now isn't a valid target yet: keep retrying until it is.
            _activateAttempts = 0;
            EditorApplication.update -= TryActivateTool;
            if (!TryActivateToolNow()) EditorApplication.update += TryActivateTool;
            SceneView.RepaintAll();
        }

        private static int _activateAttempts;

        private static void TryActivateTool()
        {
            if (DrawTarget == null || TryActivateToolNow())
            {
                EditorApplication.update -= TryActivateTool;
            }
            else if (++_activateAttempts > 30)
            {
                EditorApplication.update -= TryActivateTool;
                StopDrawing(); // the wall never became a valid target (selection changed meanwhile)
            }
        }

        private static bool TryActivateToolNow()
        {
            try
            {
                ToolManager.SetActiveTool<BlockoutWallTool>();
                SceneView.RepaintAll();
                return true;
            }
            catch (System.InvalidOperationException)
            {
                return false;
            }
        }

        /// <summary>Leaves draw mode. A path left with a single point is removed.</summary>
        internal static void StopDrawing()
        {
            BlockoutWall wall = DrawTarget;
            DrawTarget = null;
            if (wall != null && _drawPath >= 0 && _drawPath < wall.Paths.Count && wall.Paths[_drawPath].Points.Count < 2)
            {
                Undo.RecordObject(wall, "Draw Wall Path");
                wall.Paths.RemoveAt(_drawPath);
                wall.Rebuild();
            }
            _drawPath = -1;
            SceneView.RepaintAll();
            InternalEditorUtility.RepaintAllViews();
        }

        public override void OnWillBeDeactivated()
        {
            if (DrawTarget != null) StopDrawing();
        }

        public override void OnToolGUI(EditorWindow window)
        {
            if (!(window is SceneView)) return;

            if (_extendWall != null && GUIUtility.hotControl == 0) _extendWall = null;

            bool drawTargetSelected = false;
            foreach (Object t in targets)
            {
                if (!(t is BlockoutWall wall)) continue;
                if (wall == DrawTarget)
                {
                    drawTargetSelected = true;
                    DrawPaths(wall, false);
                    DrawMode(wall);
                    continue;
                }
                if (DrawPaths(wall, true) || DrawHeightHandle(wall)) return;
            }
            if (DrawTarget != null && !drawTargetSelected) StopDrawing();
        }

        #region Points

        /// <summary>
        /// Draws the paths of one wall at its top. When interactive, adds the point, insert and delete handles.
        /// Returns true if the wall was changed this event.
        /// </summary>
        private static bool DrawPaths(BlockoutWall wall, bool interactive)
        {
            Event e = Event.current;
            Vector3 up = Vector3.up * wall.Height;

            for (int p = 0; p < wall.Paths.Count; p++)
            {
                BlockoutWallPath path = wall.Paths[p];
                int m = path.Points.Count;
                if (m == 0) continue;

                var tops = new Vector3[path.Closed && m > 2 ? m + 1 : m];
                for (int i = 0; i < m; i++) tops[i] = ToWorld(wall, path.Points[i]) + up;
                if (tops.Length > m) tops[m] = tops[0];
                Handles.color = PathColor;
                Handles.DrawAAPolyLine(4f, tops);

                if (!interactive) continue;

                // Points first, with their own control id hint, so inserting a point doesn't change their ids
                // in the middle of a drag.
                for (int i = 0; i < m; i++)
                {
                    int id = GUIUtility.GetControlID(PointHint, FocusType.Passive);
                    Vector3 pos = tops[i];
                    float size = HandleUtility.GetHandleSize(pos) * 0.08f;

                    if (e.type == EventType.MouseDown && e.button == 0 && e.control && HandleUtility.nearestControl == id)
                    {
                        DeletePoint(wall, p, i);
                        e.Use();
                        return true;
                    }

                    bool isEnd = !path.Closed && (i == 0 || i == m - 1);
                    Handles.color = e.control ? DeleteColor : isEnd ? EndColor : Color.white;

                    EditorGUI.BeginChangeCheck();
                    Vector3 moved = Handles.Slider2D(id, pos, Vector3.up, Vector3.right, Vector3.forward, size, Handles.CubeHandleCap, Vector2.zero);
                    if (!EditorGUI.EndChangeCheck()) continue;

                    Vector3 local = SnapLocal(wall, ToLocal(wall, moved - up));
                    Undo.RecordObject(wall, "Move Wall Point");
                    if (_extendWall == wall && _extendPath < wall.Paths.Count && _extendIndex < wall.Paths[_extendPath].Points.Count)
                    {
                        wall.Paths[_extendPath].Points[_extendIndex] = local;
                    }
                    else if (isEnd && e.shift)
                    {
                        int index = i == 0 ? 0 : m;
                        path.Points.Insert(index, local);
                        _extendWall = wall;
                        _extendPath = p;
                        _extendIndex = index;
                    }
                    else
                    {
                        path.Points[i] = local;
                    }
                    wall.Rebuild();
                    return true;
                }

                // Insert handles in the middle of each segment.
                int segments = path.Closed && m > 2 ? m : m - 1;
                Handles.color = InsertColor;
                for (int s = 0; s < segments; s++)
                {
                    Vector3 mid = (tops[s] + tops[(s + 1) % m]) * 0.5f;
                    float size = HandleUtility.GetHandleSize(mid) * 0.05f;
                    if (!Handles.Button(mid, Quaternion.identity, size, size * 1.5f, Handles.DotHandleCap)) continue;

                    // Not snapped: the new point stays exactly on the wall, so the wall doesn't bend.
                    Undo.RecordObject(wall, "Insert Wall Point");
                    path.Points.Insert(s + 1, ToLocal(wall, mid - up));
                    wall.Rebuild();
                    return true;
                }
            }
            return false;
        }

        private static void DeletePoint(BlockoutWall wall, int pathIndex, int pointIndex)
        {
            Undo.RecordObject(wall, "Delete Wall Point");
            BlockoutWallPath path = wall.Paths[pathIndex];
            path.Points.RemoveAt(pointIndex);
            if (path.Closed && path.Points.Count < 3) path.Closed = false;
            if (path.Points.Count < 2) wall.Paths.RemoveAt(pathIndex);
            wall.Rebuild();
        }

        private static bool DrawHeightHandle(BlockoutWall wall)
        {
            Vector3 center = Vector3.zero;
            int count = 0;
            foreach (BlockoutWallPath path in wall.Paths)
            foreach (Vector3 p in path.Points) { center += ToWorld(wall, p); count++; }
            if (count == 0) return false;
            center /= count;

            Vector3 top = center + Vector3.up * wall.Height;
            Handles.color = Handles.yAxisColor;
            EditorGUI.BeginChangeCheck();
            Vector3 moved = Handles.Slider(top, Vector3.up, HandleUtility.GetHandleSize(top) * 0.8f, Handles.ArrowHandleCap, 0f);
            if (!EditorGUI.EndChangeCheck()) return false;

            float snap = BlockoutBoxEditor.Snap;
            Undo.RecordObject(wall, "Change Wall Height");
            wall.Height = Mathf.Max(snap, Mathf.Round((moved.y - center.y) / snap) * snap);
            wall.Rebuild();
            return true;
        }

        #endregion

        #region Draw Mode

        private static void DrawMode(BlockoutWall wall)
        {
            Event e = Event.current;
            int id = GUIUtility.GetControlID(DrawHint, FocusType.Passive);
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(id);

            BlockoutWallPath path = _drawPath >= 0 && _drawPath < wall.Paths.Count ? wall.Paths[_drawPath] : null;
            float baseY = wall.transform.position.y;
            var plane = new Plane(Vector3.up, new Vector3(0f, baseY, 0f));
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            bool hit = plane.Raycast(ray, out float distance);
            Vector3 cursor = hit ? ToWorld(wall, SnapLocal(wall, ToLocal(wall, ray.GetPoint(distance)))) : Vector3.zero;

            // Clicking near the first point (3+ points) closes the loop.
            bool closing = false;
            if (path != null && path.Points.Count >= 3)
            {
                Vector2 first = HandleUtility.WorldToGUIPoint(ToWorld(wall, path.Points[0]));
                closing = (first - e.mousePosition).magnitude < 12f;
            }

            if (e.type == EventType.Repaint)
            {
                if (path != null)
                {
                    var line = new Vector3[path.Points.Count];
                    for (int i = 0; i < line.Length; i++) line[i] = ToWorld(wall, path.Points[i]);
                    Handles.color = InsertColor;
                    Handles.DrawAAPolyLine(4f, line);
                    if (hit && line.Length > 0)
                        Handles.DrawDottedLine(line[line.Length - 1], closing ? line[0] : cursor, 4f);
                    foreach (Vector3 point in line) Handles.DotHandleCap(0, point, Quaternion.identity, HandleUtility.GetHandleSize(point) * 0.05f, EventType.Repaint);
                    if (closing) Handles.CircleHandleCap(0, line[0], Quaternion.LookRotation(Vector3.up), HandleUtility.GetHandleSize(line[0]) * 0.15f, EventType.Repaint);
                }
                if (hit && !closing)
                {
                    Handles.color = InsertColor;
                    Handles.DrawWireDisc(cursor, Vector3.up, HandleUtility.GetHandleSize(cursor) * 0.1f);
                }

                Handles.BeginGUI();
                GUI.Label(new Rect(10f, 10f, 420f, 20f), "Drawing wall: click to add points, click the first point to close, Enter / Esc to finish.", EditorStyles.whiteLabel);
                Handles.EndGUI();
            }

            switch (e.type)
            {
                case EventType.MouseMove:
                    HandleUtility.Repaint();
                    break;

                case EventType.MouseDown when e.button == 0 && !e.alt && HandleUtility.nearestControl == id:
                    if (!hit && !closing) break;
                    Undo.RecordObject(wall, "Draw Wall Path");
                    if (path == null)
                    {
                        path = new BlockoutWallPath();
                        wall.Paths.Add(path);
                        _drawPath = wall.Paths.Count - 1;
                    }

                    if (closing)
                    {
                        path.Closed = true;
                        wall.Rebuild();
                        e.Use();
                        StopDrawing();
                        break;
                    }

                    Vector3 local = ToLocal(wall, cursor);
                    if (path.Points.Count == 0 || (path.Points[path.Points.Count - 1] - local).magnitude > 0.001f)
                        path.Points.Add(local);
                    wall.Rebuild();
                    e.Use();
                    break;

                case EventType.KeyDown when e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.Escape:
                    e.Use();
                    StopDrawing();
                    break;
            }
        }

        #endregion

        #region Coordinates

        private static Vector3 ToWorld(BlockoutWall wall, Vector3 local) =>
            wall.transform.TransformPoint(new Vector3(local.x, 0f, local.z));

        private static Vector3 ToLocal(BlockoutWall wall, Vector3 world)
        {
            Vector3 local = wall.transform.InverseTransformPoint(world);
            return new Vector3(local.x, 0f, local.z);
        }

        /// <summary>Snaps a point of the wall (in its own axes) to the world grid in X / Z.</summary>
        internal static Vector3 SnapLocal(BlockoutWall wall, Vector3 local)
        {
            Vector3 world = ToWorld(wall, local);
            world.x = BlockoutBoxEditor.SnapValue(world.x);
            world.z = BlockoutBoxEditor.SnapValue(world.z);
            return ToLocal(wall, world);
        }

        #endregion
    }
}
