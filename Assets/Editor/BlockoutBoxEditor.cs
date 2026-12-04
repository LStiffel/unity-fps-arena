using MyFPS.Level;
using UnityEditor;
using UnityEngine;

namespace MyFPS.Level.Editor
{
    /// <summary>
    /// Inspector for <see cref="BlockoutBox"/> (shape settings, rotation, world Min/Max fields, snap steps) plus
    /// menu items to create blocks and convert existing objects. The Scene view handles live in
    /// <see cref="BlockoutBoxTool"/>.
    /// </summary>
    [CustomEditor(typeof(BlockoutBox))]
    [CanEditMultipleObjects]
    public class BlockoutBoxEditor : UnityEditor.Editor
    {
        private const string SnapPrefKey = "MyFPS.Blockout.Snap";
        private const string RotationSnapPrefKey = "MyFPS.Blockout.RotationSnap";
        internal const string DefaultMaterialPath = "Packages/com.unity.probuilder/Content/Resources/Materials/ProBuilderDefault.mat";

        // Limits of the player's CharacterController and of the NavMesh agent (Player.prefab, Navigation settings).
        private const float MaxWalkableSlope = 45f;
        private const float PlayerStepOffset = 0.3f;

        internal static float Snap
        {
            get => EditorPrefs.GetFloat(SnapPrefKey, 0.5f);
            set => EditorPrefs.SetFloat(SnapPrefKey, Mathf.Max(0.01f, value));
        }

        /// <summary>Y rotation step in degrees (0 = free). Mirrored into <see cref="BlockoutBox.RotationSnap"/>.</summary>
        internal static float RotationSnap
        {
            get => BlockoutBox.RotationSnap;
            set
            {
                BlockoutBox.RotationSnap = Mathf.Clamp(value, 0f, 90f);
                EditorPrefs.SetFloat(RotationSnapPrefKey, BlockoutBox.RotationSnap);
            }
        }

        [InitializeOnLoadMethod]
        private static void LoadRotationSnap() => BlockoutBox.RotationSnap = EditorPrefs.GetFloat(RotationSnapPrefKey, 15f);

        // Door / window / hatch sizes: multiples of the default 0.5 m snap. A door is 1.5 m wide (NavMesh agents
        // are 1 m wide) and 2.5 m high (agents are 2 m high).
        private static readonly Vector2 DoorSize = new Vector2(1.5f, 2.5f);
        private static readonly Vector2 WindowSize = new Vector2(1.5f, 1f);
        private const float WindowSill = 1f;
        private static readonly Vector2 HatchSize = new Vector2(1f, 1f);
        private const float MinDoorHeight = 2f;
        private const float MinDoorWidth = 1f;

        private static BlockoutFace _presetFace = BlockoutFace.NegativeZ;

        private SerializedProperty _shape, _size, _metersPerTile, _highSide, _stepHeight, _sides;
        private SerializedProperty _arcAngle, _thickness, _hollow, _hasFloor, _hasRoof, _openings;

        private void OnEnable()
        {
            _shape = serializedObject.FindProperty("_shape");
            _size = serializedObject.FindProperty("_size");
            _metersPerTile = serializedObject.FindProperty("_metersPerTile");
            _highSide = serializedObject.FindProperty("_highSide");
            _stepHeight = serializedObject.FindProperty("_stepHeight");
            _sides = serializedObject.FindProperty("_sides");
            _arcAngle = serializedObject.FindProperty("_arcAngle");
            _thickness = serializedObject.FindProperty("_thickness");
            _hollow = serializedObject.FindProperty("_hollow");
            _hasFloor = serializedObject.FindProperty("_hasFloor");
            _hasRoof = serializedObject.FindProperty("_hasRoof");
            _openings = serializedObject.FindProperty("_openings");
        }

        #region Inspector

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(_shape);
            EditorGUILayout.PropertyField(_size);
            EditorGUILayout.PropertyField(_metersPerTile);

            bool mixed = _shape.hasMultipleDifferentValues;
            var shape = (BlockoutShape)_shape.enumValueIndex;
            bool box = mixed || shape == BlockoutShape.Box;
            bool hollow = box && (_hollow.boolValue || _hollow.hasMultipleDifferentValues);
            if (mixed || shape == BlockoutShape.Ramp || shape == BlockoutShape.Stairs) EditorGUILayout.PropertyField(_highSide);
            if (mixed || shape == BlockoutShape.Stairs) EditorGUILayout.PropertyField(_stepHeight);
            if (mixed || shape == BlockoutShape.Cylinder || shape == BlockoutShape.Arc) EditorGUILayout.PropertyField(_sides);
            if (mixed || shape == BlockoutShape.Arc) EditorGUILayout.PropertyField(_arcAngle);
            if (box) EditorGUILayout.PropertyField(_hollow);
            if (hollow || mixed || shape == BlockoutShape.Arc) EditorGUILayout.PropertyField(_thickness);
            if (hollow)
            {
                EditorGUILayout.PropertyField(_hasFloor);
                EditorGUILayout.PropertyField(_hasRoof);
            }

            if (targets.Length == 1 && shape == BlockoutShape.Box) DrawOpeningList((BlockoutBox)target);

            serializedObject.ApplyModifiedProperties();

            if (targets.Length == 1 && shape == BlockoutShape.Box) DrawOpeningPresets((BlockoutBox)target);

            DrawRotation();

            if (targets.Length == 1)
            {
                var block = (BlockoutBox)target;
                DrawShapeInfo(block);
                DrawWorldBounds(block);
            }

            EditorGUILayout.Space();
            Snap = EditorGUILayout.FloatField("Handle Snap (m)", Snap);
            RotationSnap = EditorGUILayout.FloatField(new GUIContent("Rotation Snap (°)", "0 = free rotation"), RotationSnap);

            if (GUILayout.Button("Snap Edges To Grid"))
            {
                foreach (Object t in targets) SnapToGrid((BlockoutBox)t);
            }

            if (targets.Length > 1 && GUILayout.Button(new GUIContent("Merge Selected Into One Wall",
                    "Replaces the selected straight wall blocks and arcs with one Blockout Wall: one height, one thickness and one corner radius for all of them.")))
                EditorApplication.delayCall += BlockoutWallMerge.MergeSelected;
        }

        private void DrawRotation()
        {
            float yaw = ((BlockoutBox)target).Yaw;
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = false;
            foreach (Object t in targets)
                if (!Mathf.Approximately(((BlockoutBox)t).Yaw, yaw)) EditorGUI.showMixedValue = true;
            float newYaw = EditorGUILayout.FloatField(new GUIContent("Rotation Y (°)", "Turn around Y. Shift+R in the Scene view turns by one rotation step."), yaw);
            EditorGUI.showMixedValue = false;
            if (!EditorGUI.EndChangeCheck()) return;

            foreach (Object t in targets)
            {
                var box = (BlockoutBox)t;
                Undo.RecordObjects(new Object[] { box, box.transform }, "Rotate Blockout Block");
                box.Yaw = RotationSnap > 0f ? Mathf.Round(newYaw / RotationSnap) * RotationSnap : newYaw;
                box.Rebuild();
            }
        }

        private static void DrawShapeInfo(BlockoutBox box)
        {
            switch (box.Shape)
            {
                case BlockoutShape.Ramp:
                    float angle = box.RampAngle;
                    EditorGUILayout.LabelField("Slope", $"{angle:0.#}°");
                    if (angle > MaxWalkableSlope)
                        EditorGUILayout.HelpBox($"Steeper than {MaxWalkableSlope}°: the player and the NavMesh agents can't walk up it. Make it longer or lower.", MessageType.Warning);
                    break;

                case BlockoutShape.Stairs:
                    int count = box.StepCount;
                    float rise = box.Size.y / count, tread = box.Run / count;
                    EditorGUILayout.LabelField("Steps", $"{count} × {rise:0.###} m high, {tread:0.###} m deep");
                    if (rise > PlayerStepOffset)
                        EditorGUILayout.HelpBox($"Steps over {PlayerStepOffset} m are higher than the player's step offset: they have to be jumped.", MessageType.Warning);
                    break;

                case BlockoutShape.Arc:
                    box.GetArcRadii(out float rx, out float rz);
                    float inner = Mathf.Max(0f, Mathf.Min(rx, rz) - box.Thickness);
                    if (Mathf.Abs(rx - rz) < 0.01f)
                    {
                        EditorGUILayout.LabelField("Radius", $"{rx:0.##} m outside, {inner:0.##} m inside");
                    }
                    else
                    {
                        EditorGUILayout.LabelField("Radius", $"{rx:0.##} m (X) × {rz:0.##} m (Z): elliptical");
                        if (GUILayout.Button(new GUIContent("Make Circular", "Changes Size Z so the radius is the same along X and Z.")))
                        {
                            Undo.RecordObject(box, "Make Blockout Arc Circular");
                            box.MakeArcCircular();
                        }
                    }
                    if (inner <= 0f)
                        EditorGUILayout.HelpBox("Thicker than the radius: the arc is a solid slice. Make it bigger or thinner.", MessageType.Info);
                    break;

                case BlockoutShape.Box when box.Hollow:
                    Vector3 inside = box.InsideSize;
                    EditorGUILayout.LabelField("Inside", $"{inside.x:0.##} × {inside.y:0.##} × {inside.z:0.##} m");
                    if (inside.x <= 0f || inside.y <= 0f || inside.z <= 0f)
                        EditorGUILayout.HelpBox("The walls fill the whole block: it's solid. Make it bigger or the walls thinner.", MessageType.Warning);
                    break;
            }
        }

        private void DrawOpeningList(BlockoutBox box)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Openings", EditorStyles.boldLabel);
            if (_openings.arraySize == 0)
                EditorGUILayout.LabelField(box.Hollow ? "None. Add one below." : "None. On a solid box, an opening goes all the way through.", EditorStyles.miniLabel);

            int remove = -1;
            for (int i = 0; i < _openings.arraySize; i++)
            {
                SerializedProperty element = _openings.GetArrayElementAtIndex(i);
                SerializedProperty face = element.FindPropertyRelative("Face");
                SerializedProperty center = element.FindPropertyRelative("Center");
                SerializedProperty size = element.FindPropertyRelative("Size");
                var faceValue = (BlockoutFace)face.enumValueIndex;
                BlockoutBox.FaceAxes(faceValue, out int normal, out _, out _);

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.PropertyField(face, new GUIContent($"Opening {i + 1}"));
                        if (GUILayout.Button("Remove", GUILayout.Width(60f))) remove = i;
                    }

                    string centerLabel = normal == 0 ? "Center (Z, Y)" : normal == 1 ? "Center (X, Z)" : "Center (X, Y)";
                    EditorGUILayout.PropertyField(center, new GUIContent(centerLabel));
                    EditorGUILayout.PropertyField(size, new GUIContent(normal == 1 ? "Size (X, Z)" : "Size (W, H)"));

                    var opening = new BlockoutOpening { Face = faceValue, Center = center.vector2Value, Size = size.vector2Value };
                    if (box.IsDoor(opening) && (opening.Size.y < MinDoorHeight || opening.Size.x < MinDoorWidth))
                        EditorGUILayout.HelpBox($"Door under {MinDoorHeight} m high or {MinDoorWidth} m wide: the NavMesh agents can't walk through it.", MessageType.Warning);
                }
            }

            if (remove >= 0) _openings.DeleteArrayElementAtIndex(remove);
        }

        // Applied directly to the block (outside the SerializedObject), so it runs after ApplyModifiedProperties.
        private static void DrawOpeningPresets(BlockoutBox box)
        {
            _presetFace = (BlockoutFace)EditorGUILayout.EnumPopup(new GUIContent("Add To Wall", "Doors and windows go on this wall. Hatches go in the roof."), _presetFace);
            BlockoutBox.FaceAxes(_presetFace, out int wallNormal, out _, out _);
            BlockoutFace wall = wallNormal == 1 ? BlockoutFace.NegativeZ : _presetFace;
            float floor = box.FloorLevel;

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Add Door"))
                    AddOpening(box, "Add Blockout Door", wall, new Vector2(0f, floor + DoorSize.y * 0.5f), DoorSize, false);
                if (GUILayout.Button("Add Window"))
                    AddOpening(box, "Add Blockout Window", wall, new Vector2(0f, floor + WindowSill + WindowSize.y * 0.5f), WindowSize, false);
                if (GUILayout.Button("Add Hatch"))
                {
                    // Without a roof, a hollow box only has a floor to put it in.
                    BlockoutFace face = box.Hollow && !box.HasRoof ? BlockoutFace.NegativeY : BlockoutFace.PositiveY;
                    AddOpening(box, "Add Blockout Hatch", face, Vector2.zero, HatchSize, true);
                }
            }
        }

        /// <summary>
        /// Adds an opening with its edges snapped to the grid. Doors and windows keep their height above the floor
        /// (only their horizontal position snaps), so a door always starts on the floor.
        /// </summary>
        private static void AddOpening(BlockoutBox box, string undoName, BlockoutFace face, Vector2 center, Vector2 size, bool snapBoth)
        {
            BlockoutBox.FaceAxes(face, out _, out int u, out int v);
            center.x = BlockoutBoxTool.SnapOpeningEdge(box, u, center.x - size.x * 0.5f) + size.x * 0.5f;
            if (snapBoth) center.y = BlockoutBoxTool.SnapOpeningEdge(box, v, center.y - size.y * 0.5f) + size.y * 0.5f;

            Undo.RecordObject(box, undoName);
            box.Openings.Add(new BlockoutOpening { Face = face, Center = center, Size = size });
            box.Rebuild();
        }

        private static void DrawWorldBounds(BlockoutBox box)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("World Bounds", EditorStyles.boldLabel);

            if (!box.IsGridAligned)
            {
                EditorGUILayout.HelpBox("Turned off the grid: edit Size and the Transform position instead. Face handles snap the size.", MessageType.None);
                return;
            }

            EditorGUI.BeginChangeCheck();
            Vector3 min = EditorGUILayout.Vector3Field("Min", box.Min);
            Vector3 max = EditorGUILayout.Vector3Field("Max", box.Max);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObjects(new Object[] { box, box.transform }, "Edit Blockout Bounds");
                box.SetBounds(min, max);
            }
        }

        /// <summary>
        /// Grid-aligned block: snaps its world edges. Turned block: snaps its center to the grid and its size to
        /// whole snap steps (its edges can't all be on the world grid).
        /// </summary>
        private static void SnapToGrid(BlockoutBox box)
        {
            Undo.RecordObjects(new Object[] { box, box.transform }, "Snap Blockout To Grid");
            if (box.IsGridAligned)
            {
                box.SetBounds(SnapVector(box.Min), SnapVector(box.Max));
                return;
            }

            Vector3 size = box.Size;
            for (int i = 0; i < 3; i++) size[i] = Mathf.Max(Snap, SnapValue(size[i]));
            box.transform.position = SnapVector(box.transform.position);
            box.Size = size;
            box.Rebuild();
        }

        #endregion

        #region Shared Helpers

        internal static float SnapValue(float v) => Mathf.Round(v / Snap) * Snap;

        internal static Vector3 SnapVector(Vector3 v) => new Vector3(SnapValue(v.x), SnapValue(v.y), SnapValue(v.z));

        #endregion

        #region Menu Items

        [MenuItem("GameObject/Blockout/Box", false, 10)]
        private static void CreateBox(MenuCommand command) => CreateFromMenu(command, BlockoutShape.Box, new Vector3(4f, 4f, 1f));

        // About 27°: walkable by the player and the agents.
        [MenuItem("GameObject/Blockout/Ramp", false, 11)]
        private static void CreateRamp(MenuCommand command) => CreateFromMenu(command, BlockoutShape.Ramp, new Vector3(2f, 2f, 4f));

        // 8 steps of 0.25 m high, 0.5 m deep.
        [MenuItem("GameObject/Blockout/Stairs", false, 12)]
        private static void CreateStairs(MenuCommand command) => CreateFromMenu(command, BlockoutShape.Stairs, new Vector3(2f, 2f, 4f));

        [MenuItem("GameObject/Blockout/Cylinder", false, 13)]
        private static void CreateCylinder(MenuCommand command) => CreateFromMenu(command, BlockoutShape.Cylinder, new Vector3(1f, 4f, 1f));

        // A quarter ring of 4 m radius, 0.5 m thick: a rounded corner.
        [MenuItem("GameObject/Blockout/Arc", false, 14)]
        private static void CreateArc(MenuCommand command) => CreateFromMenu(command, BlockoutShape.Arc, new Vector3(4f, 4f, 4f));

        // Hollow box with a roof and a door: 5 × 2.5 × 5 m inside.
        [MenuItem("GameObject/Blockout/Room", false, 25)]
        private static void CreateRoom(MenuCommand command)
        {
            BlockoutBox room = CreateFromMenu(command, BlockoutShape.Box, new Vector3(6f, 3f, 6f), "Room");
            if (room == null) return;
            room.Hollow = true;
            room.HasRoof = true;
            room.Openings.Add(new BlockoutOpening
            {
                Face = BlockoutFace.NegativeZ,
                Center = new Vector2(0f, room.FloorLevel + DoorSize.y * 0.5f),
                Size = DoorSize,
            });
            room.Rebuild();
        }

        private static BlockoutBox CreateFromMenu(MenuCommand command, BlockoutShape shape, Vector3 size, string name = null)
        {
            // The menu runs once per selected object when several are selected: only create one block.
            if (command.context != null && Selection.gameObjects.Length > 1 && command.context != Selection.gameObjects[0]) return null;

            Vector3 pivot = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
            Vector3 min = SnapVector(pivot - size * 0.5f);

            name ??= shape.ToString();
            GameObject go = CreateBlockObject(name, shape, min + size * 0.5f, Quaternion.identity, size, null);
            GameObjectUtility.SetParentAndAlign(go, command.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "Create Blockout " + name);
            Selection.activeGameObject = go;
            return go.GetComponent<BlockoutBox>();
        }

        /// <summary>
        /// Replaces each selected mesh object with a BlockoutBox covering exactly the same world bounds.
        /// Keeps name, parent, layer, static flags and material, so it works on ProBuilder cubes and plain cubes.
        /// Uses world bounds, so it's only exact for sources that aren't rotated.
        /// </summary>
        [MenuItem("Tools/Blockout/Convert Selected To Blockout Boxes")]
        private static void ConvertSelected()
        {
            int converted = 0;
            foreach (GameObject source in Selection.gameObjects)
            {
                if (source.GetComponent<BlockoutBox>() != null) continue;
                var renderer = source.GetComponent<MeshRenderer>();
                if (renderer == null) continue;

                Bounds b = renderer.bounds;
                GameObject go = CreateBoxObject(source.name, b.min, b.max, renderer.sharedMaterial);
                Undo.RegisterCreatedObjectUndo(go, "Convert To Blockout Box");
                go.transform.SetParent(source.transform.parent, true);
                go.transform.SetSiblingIndex(source.transform.GetSiblingIndex());
                go.layer = source.layer;
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(source));

                Undo.DestroyObjectImmediate(source);
                converted++;
            }
            Debug.Log($"[Blockout] Converted {converted} object(s).");
        }

        [MenuItem("Tools/Blockout/Convert Selected To Blockout Boxes", true)]
        private static bool ConvertSelectedValidate() => Selection.gameObjects.Length > 0;

        internal static GameObject CreateBoxObject(string name, Vector3 min, Vector3 max, Material material)
        {
            Vector3 lo = Vector3.Min(min, max), hi = Vector3.Max(min, max);
            return CreateBlockObject(name, BlockoutShape.Box, (lo + hi) * 0.5f, Quaternion.identity, hi - lo, material);
        }

        internal static GameObject CreateBlockObject(string name, BlockoutShape shape, Vector3 center, Quaternion rotation,
            Vector3 size, Material material)
        {
            var go = new GameObject(name, typeof(BlockoutBox));
            go.transform.SetPositionAndRotation(center, rotation);
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material != null
                ? material
                : AssetDatabase.LoadAssetAtPath<Material>(DefaultMaterialPath);
            var block = go.GetComponent<BlockoutBox>();
            block.Shape = shape;
            block.Size = size;
            block.Rebuild();
            return go;
        }

        #endregion
    }
}
