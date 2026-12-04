using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace MyFPS.Level.Editor
{
    /// <summary>
    /// Inspector for <see cref="BlockoutWall"/>: shared height / thickness / corners, the list of paths, and the
    /// buttons to draw a new path, join paths and snap points. Selecting a wall switches the Scene view to
    /// <see cref="BlockoutWallTool"/> (its points are the main way to edit it); W / E still give the usual tools.
    /// </summary>
    [CustomEditor(typeof(BlockoutWall))]
    [CanEditMultipleObjects]
    public class BlockoutWallEditor : UnityEditor.Editor
    {
        private SerializedProperty _height, _thickness, _alignment, _cornerRadius, _cornerSegments, _metersPerTile, _paths;

        private void OnEnable()
        {
            _height = serializedObject.FindProperty("_height");
            _thickness = serializedObject.FindProperty("_thickness");
            _alignment = serializedObject.FindProperty("_alignment");
            _cornerRadius = serializedObject.FindProperty("_cornerRadius");
            _cornerSegments = serializedObject.FindProperty("_cornerSegments");
            _metersPerTile = serializedObject.FindProperty("_metersPerTile");
            _paths = serializedObject.FindProperty("_paths");

            if (targets.Length == 1 && ToolManager.activeToolType != typeof(BlockoutWallTool))
                EditorApplication.delayCall += () =>
                {
                    if (Selection.activeGameObject != null && Selection.activeGameObject.GetComponent<BlockoutWall>() != null)
                        ToolManager.SetActiveTool<BlockoutWallTool>();
                };
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(_height);
            EditorGUILayout.PropertyField(_thickness);
            EditorGUILayout.PropertyField(_alignment);
            EditorGUILayout.PropertyField(_cornerRadius);
            if (_cornerRadius.hasMultipleDifferentValues || _cornerRadius.floatValue > 0f) EditorGUILayout.PropertyField(_cornerSegments);
            EditorGUILayout.PropertyField(_metersPerTile);

            int reverse = -1, remove = -1;
            if (targets.Length == 1) DrawPathList(out reverse, out remove);

            serializedObject.ApplyModifiedProperties();

            if (targets.Length != 1) return;
            var wall = (BlockoutWall)target;

            if (reverse >= 0)
            {
                Undo.RecordObject(wall, "Reverse Wall Path");
                wall.Paths[reverse].Points.Reverse();
                wall.Rebuild();
            }
            if (remove >= 0)
            {
                Undo.RecordObject(wall, "Remove Wall Path");
                wall.Paths.RemoveAt(remove);
                wall.Rebuild();
            }

            DrawWarnings(wall);
            DrawButtons(wall);

            EditorGUILayout.Space();
            BlockoutBoxEditor.Snap = EditorGUILayout.FloatField("Handle Snap (m)", BlockoutBoxEditor.Snap);
            EditorGUILayout.HelpBox(
                "Scene view (Wall Edit tool, B):\n" +
                "• Drag a point to move it (snaps to the grid)\n" +
                "• Click a small blue dot to add a point in the middle of a segment\n" +
                "• Shift+drag the end of an open path to extend it\n" +
                "• Ctrl+click a point to delete it\n" +
                "• Drag the green arrow to change the height",
                MessageType.None);
        }

        private void DrawPathList(out int reverse, out int remove)
        {
            reverse = remove = -1;
            var wall = (BlockoutWall)target;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Paths", EditorStyles.boldLabel);
            if (_paths.arraySize == 0)
                EditorGUILayout.LabelField("None yet. Click Draw New Path, then click in the Scene view.", EditorStyles.miniLabel);

            for (int i = 0; i < _paths.arraySize; i++)
            {
                SerializedProperty path = _paths.GetArrayElementAtIndex(i);
                SerializedProperty closed = path.FindPropertyRelative("Closed");
                SerializedProperty points = path.FindPropertyRelative("Points");
                float length = i < wall.Paths.Count ? BlockoutWall.PathLength(wall.Paths[i]) : 0f;

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField($"Path {i + 1}", $"{points.arraySize} points, {length:0.##} m");
                        if (GUILayout.Button(new GUIContent("Reverse", "Flips the path's direction: swaps the Inside / Outside sides of an open path."), GUILayout.Width(60f))) reverse = i;
                        if (GUILayout.Button("Remove", GUILayout.Width(60f))) remove = i;
                    }
                    EditorGUILayout.PropertyField(closed, new GUIContent("Closed Loop"));
                    EditorGUILayout.PropertyField(points, true);
                }
            }
        }

        private static void DrawWarnings(BlockoutWall wall)
        {
            if (wall.CornerRadius > 0f && wall.CornerRadius < wall.InnerOffset)
                EditorGUILayout.HelpBox($"The corner radius is smaller than the wall's inner side ({wall.InnerOffset:0.##} m): the inside of the corners folds over. Use at least {wall.InnerOffset:0.##} m, or 0 for sharp corners.", MessageType.Warning);

            int touching = BlockoutWallMerge.CountTouchingEnds(wall);
            if (touching > 0)
                EditorGUILayout.HelpBox($"{touching} pair(s) of path ends touch: the walls overlap there. Join them into one path (button below) so the corner is clean.", MessageType.Info);
        }

        private static void DrawButtons(BlockoutWall wall)
        {
            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                bool drawing = BlockoutWallTool.DrawTarget == wall;
                if (GUILayout.Button(drawing ? "Finish Drawing" : "Draw New Path"))
                {
                    if (drawing) BlockoutWallTool.StopDrawing();
                    else BlockoutWallTool.StartDrawing(wall);
                }
                if (GUILayout.Button(new GUIContent("Join Touching Paths", "Joins paths whose ends meet into one path (or a closed loop).")))
                    BlockoutWallMerge.JoinTouchingPaths(wall);
                if (GUILayout.Button("Snap Points To Grid"))
                {
                    Undo.RecordObject(wall, "Snap Wall Points");
                    foreach (BlockoutWallPath path in wall.Paths)
                        for (int i = 0; i < path.Points.Count; i++)
                            path.Points[i] = BlockoutWallTool.SnapLocal(wall, path.Points[i]);
                    wall.Rebuild();
                }
            }
            if (BlockoutWallTool.DrawTarget == wall)
                EditorGUILayout.HelpBox("Drawing: click to add points. Click the first point to close the loop. Enter or Escape to finish.", MessageType.Info);
        }

        #region Menu Items

        /// <summary>An empty wall at the Scene view's pivot, with the Scene view ready to draw its first path.</summary>
        [MenuItem("GameObject/Blockout/Wall (Draw)", false, 20)]
        private static void CreateDrawnWall(MenuCommand command)
        {
            BlockoutWall wall = CreateFromMenu(command);
            if (wall != null) BlockoutWallTool.StartDrawing(wall);
        }

        /// <summary>A closed 8 × 8 m square of wall, 4 m high, 0.5 m thick.</summary>
        [MenuItem("GameObject/Blockout/Wall Loop", false, 21)]
        private static void CreateWallLoop(MenuCommand command)
        {
            BlockoutWall wall = CreateFromMenu(command);
            if (wall == null) return;
            wall.Paths.Add(new BlockoutWallPath
            {
                Closed = true,
                Points = { new Vector3(-4f, 0f, -4f), new Vector3(-4f, 0f, 4f), new Vector3(4f, 0f, 4f), new Vector3(4f, 0f, -4f) },
            });
            wall.Rebuild();
        }

        private static BlockoutWall CreateFromMenu(MenuCommand command)
        {
            // The menu runs once per selected object when several are selected: only create one wall.
            if (command.context != null && Selection.gameObjects.Length > 1 && command.context != Selection.gameObjects[0]) return null;

            Vector3 pivot = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
            GameObject go = CreateWallObject("Wall", BlockoutBoxEditor.SnapVector(pivot), null);
            GameObjectUtility.SetParentAndAlign(go, command.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "Create Blockout Wall");
            Selection.activeGameObject = go;
            return go.GetComponent<BlockoutWall>();
        }

        internal static GameObject CreateWallObject(string name, Vector3 position, Material material)
        {
            var go = new GameObject(name, typeof(BlockoutWall));
            go.transform.position = position;
            go.GetComponent<MeshRenderer>().sharedMaterial = material != null
                ? material
                : AssetDatabase.LoadAssetAtPath<Material>(BlockoutBoxEditor.DefaultMaterialPath);
            return go;
        }

        #endregion
    }
}
