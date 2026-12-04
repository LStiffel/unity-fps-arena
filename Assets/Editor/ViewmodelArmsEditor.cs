using MyFPS.Weapons;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MyFPS.EditorTools
{
    /// <summary>
    /// Inspector buttons to move the shoulders without losing a hand-made hand placement:
    /// "Pin Hands" drops targets where the hands are and turns IK on, so PlayerArms can be
    /// moved freely while the hands stay on the gun; "Bake Pose" freezes the result and goes
    /// back to manual posing.
    /// </summary>
    [CustomEditor(typeof(ViewmodelArms))]
    public class ViewmodelArmsEditor : Editor
    {
        private const string PinPrefix = "PinnedHand_";

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var arms = (ViewmodelArms)target;
            if (!arms.Right.IsValid || !arms.Left.IsValid) return;

            EditorGUILayout.Space();
            bool pinned = IsPinned(arms);

            if (!arms.UseIK)
            {
                EditorGUILayout.HelpBox(
                    "Manual pose. To move the shoulders without moving the hands: Pin Hands, " +
                    "move/rotate PlayerArms (and the Elbow Hints), then Bake Pose.", MessageType.Info);
                if (GUILayout.Button("Pin Hands (move shoulders freely)"))
                    Pin(arms);
            }
            else if (pinned)
            {
                EditorGUILayout.HelpBox(
                    "Hands pinned to the gun. Move/rotate PlayerArms to place the shoulders, " +
                    "then Bake Pose to go back to manual posing.", MessageType.Info);
                if (GUILayout.Button("Bake Pose (back to manual)"))
                    Bake(arms);
            }
        }

        private static bool IsPinned(ViewmodelArms arms) =>
            arms.Right.grip != null && arms.Right.grip.name.StartsWith(PinPrefix);

        private static void Pin(ViewmodelArms arms)
        {
            if (!arms.Right.hasRest || !arms.Left.hasRest)
            {
                EditorUtility.DisplayDialog("Player Arms", "No rest pose stored: rerun the Player Arms setup first.", "OK");
                return;
            }

            // Pins live on the arms' parent (the gun), so they don't move with PlayerArms
            Transform holder = arms.transform.parent;
            Undo.RecordObject(arms, "Pin Hands");
            arms.Right.grip = CreatePin(holder, "Right", arms.Right.hand);
            arms.Left.grip = CreatePin(holder, "Left", arms.Left.hand);
            arms.UseIK = true;
            arms.SolveNow();
            MarkDirty(arms);
        }

        private static Transform CreatePin(Transform holder, string side, Transform hand)
        {
            var go = new GameObject(PinPrefix + side);
            Undo.RegisterCreatedObjectUndo(go, "Pin Hands");
            go.transform.SetParent(holder, false);
            go.transform.SetPositionAndRotation(hand.position, hand.rotation);
            return go.transform;
        }

        private static void Bake(ViewmodelArms arms)
        {
            arms.SolveNow();   // make sure the bones hold the latest solve

            Undo.RecordObject(arms, "Bake Pose");
            var pins = new[] { arms.Right.grip, arms.Left.grip };
            arms.Right.grip = null;
            arms.Left.grip = null;
            arms.UseIK = false;
            foreach (var pin in pins)
                if (pin != null) Undo.DestroyObjectImmediate(pin.gameObject);

            RecordBones(arms);
            MarkDirty(arms);
        }

        /// <summary>
        /// The bones were moved by script, and the arms are a prefab (FBX) instance:
        /// without this the new rotations aren't saved as overrides and the pose is lost.
        /// </summary>
        public static void RecordBones(ViewmodelArms arms)
        {
            foreach (var arm in new[] { arms.Right, arms.Left })
                foreach (var bone in new[] { arm.upper, arm.lower, arm.hand })
                {
                    EditorUtility.SetDirty(bone);
                    if (PrefabUtility.IsPartOfPrefabInstance(bone))
                        PrefabUtility.RecordPrefabInstancePropertyModifications(bone);
                }
        }

        private static void MarkDirty(ViewmodelArms arms)
        {
            EditorUtility.SetDirty(arms);
            EditorSceneManager.MarkSceneDirty(arms.gameObject.scene);
        }
    }
}
