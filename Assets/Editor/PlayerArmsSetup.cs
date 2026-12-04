using System.Linq;
using MyFPS.Weapons;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace MyFPS.EditorTools
{
    /// <summary>
    /// One-click setup of the first-person arms (PlayerArms.fbx) on a weapon:
    /// import settings, blue material, arms instance aligned to the camera,
    /// grip targets on the weapon model and a ViewmodelArms component wired to them.
    /// Select the weapon (or anything under it) in the scene, then run the menu item.
    /// Running it again rebuilds the arms but keeps existing grips, so tweaks aren't lost.
    /// </summary>
    public static class PlayerArmsSetup
    {
        private const string ArmsModelPath = "Assets/Art/Models/Characters/PlayerArms.fbx";
        private const string BaseMaterialPath = "Assets/Art/Materials/MaterialEnemy.mat";
        private const string ArmsMaterialPath = "Assets/Art/Materials/PlayerArms_Blue.mat";
        private static readonly Color ArmsColor = new Color(0.08f, 0.33f, 0.95f, 1f);

        // Shoulder joints relative to the camera (x = right, y = up, z = forward), in metres
        private static readonly Vector3 ShoulderOffset = new Vector3(0f, -0.32f, -0.1f);   // low and back: only the forearms end up on screen
        private const float TargetArmLength = 0.55f;   // shoulder -> wrist of an adult

        private const string RightGripName = "RightHandGrip";
        private const string LeftGripName = "LeftHandGrip";

        private const float ReachRatio = 0.85f;       // grips at 85% of arm length: elbows clearly bent
        private const float MaxArmStretch = 1.15f;    // a little longer than real is fine; more and the arms get fat
        private const float RealGunLength = 0.9f;     // AK-sized rifle; hand offsets below are scaled by gun length / this

        [MenuItem("Tools/Combat/Player Arms/Setup Manual Pose On Selected Weapon")]
        private static void SetupManual() => Run(resetGrips: false, manual: true);

        [MenuItem("Tools/Combat/Player Arms/Setup On Selected Weapon (IK)")]
        private static void Setup() => Run(resetGrips: false, manual: false);

        [MenuItem("Tools/Combat/Player Arms/Setup On Selected Weapon (IK, Reset Grips)")]
        private static void SetupResetGrips() => Run(resetGrips: true, manual: false);

        private static void Run(bool resetGrips, bool manual)
        {
            var weapon = FindSelectedWeapon();
            if (weapon == null)
            {
                EditorUtility.DisplayDialog("Player Arms",
                    "Select the weapon (the object with WeaponController, or anything under it) in the scene first.", "OK");
                return;
            }

            var so = new SerializedObject(weapon);
            var cam = so.FindProperty("_camera").objectReferenceValue as Camera;
            if (cam == null) cam = weapon.GetComponentInParent<Camera>();
            if (cam == null)
            {
                EditorUtility.DisplayDialog("Player Arms", "No camera found: assign _camera on the WeaponController.", "OK");
                return;
            }
            var muzzle = so.FindProperty("_muzzlePoint").objectReferenceValue as Transform;

            if (!ConfigureImporter()) return;
            var material = GetOrCreateMaterial();

            // Rebuild: drop old arms, keep grips (they live on the weapon model)
            var existing = weapon.GetComponentsInChildren<ViewmodelArms>(true);
            if (existing.Length > 0 && !EditorUtility.DisplayDialog("Player Arms",
                    "Arms already exist on this weapon. Replace them? Any pose made by hand will be lost (Ctrl+Z restores it).",
                    "Replace", "Cancel"))
                return;
            foreach (var old in existing)
                Undo.DestroyObjectImmediate(old.gameObject);

            var weaponModel = FindWeaponModel(weapon.transform);
            if (weaponModel == null)
            {
                EditorUtility.DisplayDialog("Player Arms", "No weapon model (Animator or Renderer) found under the WeaponController.", "OK");
                return;
            }

            var armsGo = CreateArms(weapon.transform, material);
            if (armsGo == null) return;

            var arms = armsGo.AddComponent<ViewmodelArms>();
            if (!FindBones(armsGo.transform, arms))
            {
                Undo.DestroyObjectImmediate(armsGo);
                return;
            }
            arms.Right.CaptureRest();
            arms.Left.CaptureRest();

            AlignToCamera(armsGo.transform, arms, cam);

            if (manual)
            {
                SetupManualPose(armsGo, arms, weaponModel, muzzle, cam);
                return;
            }

            if (resetGrips)
            {
                foreach (var gripName in new[] { RightGripName, LeftGripName })
                {
                    var old = weaponModel.Find(gripName);
                    if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
                }
            }

            arms.Right.grip = GetOrCreateGrip(weaponModel, RightGripName, out bool newRight);
            arms.Left.grip = GetOrCreateGrip(weaponModel, LeftGripName, out bool newLeft);
            if (newRight || newLeft)
                PlaceDefaultGrips(weaponModel, muzzle, cam, newRight ? arms.Right : null, newLeft ? arms.Left : null);

            FitReach(armsGo.transform, arms, cam);

            // Hand rotation needs the final arm size, so it comes after the fit
            if (newRight) OrientGrip(arms, arms.Right);
            if (newLeft) OrientGrip(arms, arms.Left);

            EditorUtility.SetDirty(arms);
            EditorSceneManager.MarkSceneDirty(weapon.gameObject.scene);
            Selection.activeGameObject = armsGo;

            Debug.Log("[PlayerArmsSetup] Arms ready. Adjust 'RightHandGrip' / 'LeftHandGrip' under " +
                      $"'{weaponModel.name}' (position = wrist, rotation = hand) and the hands follow in the Scene view.", armsGo);
        }

        [MenuItem("Tools/Combat/Player Arms/Setup Manual Pose On Selected Weapon", true)]
        [MenuItem("Tools/Combat/Player Arms/Setup On Selected Weapon (IK)", true)]
        [MenuItem("Tools/Combat/Player Arms/Setup On Selected Weapon (IK, Reset Grips)", true)]
        private static bool SetupValidate() => FindSelectedWeapon() != null;

        /// <summary>
        /// Arms posed by hand: IK runs once to give a starting pose near the gun, then is turned off.
        /// The arms become children of the weapon model so they follow its recoil/reload animation,
        /// and a BoneRenderer makes the arm bones clickable in the Scene view.
        /// </summary>
        private static void SetupManualPose(GameObject armsGo, ViewmodelArms arms, Transform weaponModel,
                                            Transform muzzle, Camera cam)
        {
            // Throwaway grips, only used for the starting pose
            var tempRight = new GameObject("TempRightGrip").transform;
            var tempLeft = new GameObject("TempLeftGrip").transform;
            tempRight.SetParent(weaponModel, false);
            tempLeft.SetParent(weaponModel, false);
            arms.Right.grip = tempRight;
            arms.Left.grip = tempLeft;

            PlaceDefaultGrips(weaponModel, muzzle, cam, arms.Right, arms.Left);
            FitReach(armsGo.transform, arms, cam);
            foreach (var arm in new[] { arms.Right, arms.Left })
            {
                Vector3 hint = arm.upper.position + arms.transform.TransformDirection(arm.elbowHint);
                ViewmodelArms.SolveTwoBoneIK(arm.upper, arm.lower, arm.hand, arm.grip.position, hint, 1f);
            }

            arms.Right.grip = null;
            arms.Left.grip = null;
            Object.DestroyImmediate(tempRight.gameObject);
            Object.DestroyImmediate(tempLeft.gameObject);

            arms.UseIK = false;
            ViewmodelArmsEditor.RecordBones(arms);
            Undo.SetTransformParent(armsGo.transform, weaponModel, "Setup Player Arms");

            // Clickable bones: both arms from the shoulder down, fingers included
            var boneRenderer = Undo.AddComponent<BoneRenderer>(armsGo);
            var shoulderR = FindBone(armsGo.transform, "RightShoulder");
            var shoulderL = FindBone(armsGo.transform, "LeftShoulder");
            boneRenderer.transforms = new[] { shoulderR ? shoulderR : arms.Right.upper, shoulderL ? shoulderL : arms.Left.upper }
                .SelectMany(t => t.GetComponentsInChildren<Transform>(true))
                .ToArray();

            EditorUtility.SetDirty(arms);
            EditorSceneManager.MarkSceneDirty(armsGo.scene);
            Selection.activeGameObject = arms.Right.upper.gameObject;

            Debug.Log("[PlayerArmsSetup] Manual arms ready. Click a bone in the Scene view (or in the hierarchy under " +
                      "PlayerArms) and rotate it with E. Shoulder -> Arm -> ForeArm -> Hand. Save the scene to keep the pose.", armsGo);
        }

        // ---------------------------------------------------------------------------------

        private static WeaponController FindSelectedWeapon()
        {
            var go = Selection.activeGameObject;
            if (go == null || !go.scene.IsValid()) return null;
            var weapon = go.GetComponentInParent<WeaponController>();
            if (weapon == null) weapon = go.GetComponentInChildren<WeaponController>();
            return weapon;
        }

        private static bool ConfigureImporter()
        {
            var importer = AssetImporter.GetAtPath(ArmsModelPath) as ModelImporter;
            if (importer == null)
            {
                EditorUtility.DisplayDialog("Player Arms", $"Model not found at {ArmsModelPath}.", "OK");
                return false;
            }

            // Generic rig (Rig "None" would import the mesh without its skin), no avatar,
            // and bones kept as GameObjects so the IK can drive them.
            // The Animator Unity adds is removed on the instance: the arms are posed by IK only.
            bool dirty = false;
            if (importer.animationType != ModelImporterAnimationType.Generic) { importer.animationType = ModelImporterAnimationType.Generic; dirty = true; }
            if (importer.avatarSetup != ModelImporterAvatarSetup.NoAvatar) { importer.avatarSetup = ModelImporterAvatarSetup.NoAvatar; dirty = true; }
            if (importer.optimizeGameObjects) { importer.optimizeGameObjects = false; dirty = true; }
            if (importer.importAnimation) { importer.importAnimation = false; dirty = true; }
            if (importer.importCameras) { importer.importCameras = false; dirty = true; }
            if (importer.importLights) { importer.importLights = false; dirty = true; }
            if (importer.materialImportMode != ModelImporterMaterialImportMode.None) { importer.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
            if (dirty) importer.SaveAndReimport();
            return true;
        }

        private static Material GetOrCreateMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(ArmsMaterialPath);
            if (mat != null) return mat;

            if (!AssetDatabase.CopyAsset(BaseMaterialPath, ArmsMaterialPath))
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, ArmsMaterialPath);
            }
            mat = AssetDatabase.LoadAssetAtPath<Material>(ArmsMaterialPath);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", ArmsColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", ArmsColor);
            // Double-sided: the open cut at the shoulders shows as solid arm instead of a hole
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        private static Transform FindWeaponModel(Transform weaponRoot)
        {
            var animator = weaponRoot.GetComponentsInChildren<Animator>(true)
                .FirstOrDefault(a => a.GetComponentInParent<ViewmodelArms>() == null);
            if (animator != null) return animator.transform;

            var renderer = weaponRoot.GetComponentsInChildren<Renderer>(true)
                .FirstOrDefault(r => r.GetComponentInParent<ViewmodelArms>() == null);
            return renderer != null ? renderer.transform : null;
        }

        private static GameObject CreateArms(Transform parent, Material material)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ArmsModelPath);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
            Undo.RegisterCreatedObjectUndo(go, "Setup Player Arms");
            go.name = "PlayerArms";
            go.transform.SetAsLastSibling();   // after the gun, so GetComponentInChildren<Animator> still finds the gun first
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            // WeaponController grabs the first Animator under the weapon: it must be the gun's
            foreach (var animator in go.GetComponentsInChildren<Animator>(true))
                Undo.DestroyObjectImmediate(animator);

            var renderers = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (renderers.Length == 0)
            {
                EditorUtility.DisplayDialog("Player Arms", "PlayerArms.fbx has no skinned mesh. Check its Rig tab (should be Generic) and that the Armature was exported with the mesh.", "OK");
                Undo.DestroyObjectImmediate(go);
                return null;
            }
            foreach (var smr in renderers)
            {
                smr.sharedMaterials = Enumerable.Repeat(material, smr.sharedMaterials.Length).ToArray();
                smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                smr.receiveShadows = false;
                smr.updateWhenOffscreen = true;   // bounds are computed from the rest pose otherwise; avoids culling
            }
            return go;
        }

        private static bool FindBones(Transform root, ViewmodelArms arms)
        {
            arms.Right.upper = FindBone(root, "RightArm");
            arms.Right.lower = FindBone(root, "RightForeArm");
            arms.Right.hand = FindBone(root, "RightHand");
            arms.Left.upper = FindBone(root, "LeftArm");
            arms.Left.lower = FindBone(root, "LeftForeArm");
            arms.Left.hand = FindBone(root, "LeftHand");

            if (arms.Right.IsValid && arms.Left.IsValid) return true;
            EditorUtility.DisplayDialog("Player Arms",
                "Couldn't find the arm bones (mixamorig:RightArm / RightForeArm / RightHand and Left...). " +
                "Check that the Armature was exported with the mesh.", "OK");
            return false;
        }

        // Matches "mixamorig:RightArm" or "RightArm", but not "RightArmRoll" / "RightHandIndex1"
        private static Transform FindBone(Transform root, string name)
        {
            return root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t =>
                t.name == name || t.name.EndsWith(":" + name) || t.name.EndsWith("_" + name));
        }

        private static void AlignToCamera(Transform root, ViewmodelArms arms, Camera cam)
        {
            // Character axes, read from the skeleton so the export axes don't matter
            Vector3 rightL = root.InverseTransformPoint(arms.Right.upper.position) - root.InverseTransformPoint(arms.Left.upper.position);
            var hips = FindBone(root, "Hips");
            var head = FindBone(root, "Head");
            if (head == null) head = FindBone(root, "Neck");
            Vector3 upL = hips != null && head != null
                ? root.InverseTransformPoint(head.position) - root.InverseTransformPoint(hips.position)
                : Vector3.up;
            Vector3 fwdL = Vector3.Cross(rightL, upL);
            if (fwdL.sqrMagnitude < 1e-8f) fwdL = Vector3.forward;
            upL = Vector3.Cross(fwdL, rightL);
            var characterInRoot = Quaternion.LookRotation(fwdL, upL);

            root.rotation = cam.transform.rotation * Quaternion.Inverse(characterInRoot);

            // Bring arms to a human size if the export units are off
            float armLength = Vector3.Distance(arms.Right.upper.position, arms.Right.lower.position)
                            + Vector3.Distance(arms.Right.lower.position, arms.Right.hand.position);
            if (armLength > 1e-5f)
            {
                float ratio = TargetArmLength / armLength;
                if (ratio < 0.67f || ratio > 1.5f)
                    root.localScale *= ratio;
            }

            root.position += cam.transform.TransformPoint(ShoulderOffset) - ShoulderCenter(arms);
        }

        private static Transform GetOrCreateGrip(Transform weaponModel, string name, out bool created)
        {
            var existing = weaponModel.Find(name);
            created = existing == null;
            if (!created) return existing;

            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Setup Player Arms");
            go.transform.SetParent(weaponModel, false);
            return go.transform;
        }

        /// <summary>
        /// First guess for the wrists, from the gun's extent along the view axis:
        /// right wrist behind the pistol grip, left wrist under the handguard.
        /// Hand rotation = whatever the IK gives (hand in line with the forearm); tweak from there.
        /// </summary>
        private static void PlaceDefaultGrips(Transform weaponModel, Transform muzzle, Camera cam,
                                              ViewmodelArms.Arm right, ViewmodelArms.Arm left)
        {
            var camT = cam.transform;
            var renderers = weaponModel.GetComponentsInChildren<Renderer>(true)
                .Where(r => r.GetComponentInParent<ViewmodelArms>() == null).ToArray();

            // Gun bounds in camera space
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (var r in renderers)
            {
                var b = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3(
                        (i & 1) == 0 ? b.min.x : b.max.x,
                        (i & 2) == 0 ? b.min.y : b.max.y,
                        (i & 4) == 0 ? b.min.z : b.max.z);
                    var p = camT.InverseTransformPoint(corner);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
            if (renderers.Length == 0) { min = new Vector3(-0.05f, -0.1f, 0.2f); max = new Vector3(0.05f, 0f, 0.9f); }
            if (muzzle != null) max.z = Mathf.Max(max.z, camT.InverseTransformPoint(muzzle.position).z);

            float len = max.z - min.z;
            float height = max.y - min.y;
            float cx = (min.x + max.x) * 0.5f;
            float cy = (min.y + max.y) * 0.5f;

            float k = len / RealGunLength;   // gun scale, so offsets in metres still fit a scaled model

            // Fallback: proportions of the gun's bounding box (top = receiver/barrel line)
            var rightWrist = new Vector3(cx + 0.02f * k, max.y - 0.45f * height, min.z + 0.33f * len);
            var leftWrist = new Vector3(cx - 0.02f * k, max.y - 0.3f * height, min.z + 0.72f * len);

            // Better: from the trigger (right hand) and the muzzle (barrel line, left hand)
            var trigger = weaponModel.GetComponentsInChildren<Renderer>(true)
                .FirstOrDefault(r => r.name.ToLowerInvariant().Contains("trigger"));
            if (trigger != null)
            {
                Vector3 t = camT.InverseTransformPoint(trigger.bounds.center);
                // Wrist sits behind and below the trigger guard; the hand wraps the pistol grip
                rightWrist = t + new Vector3(0.015f, -0.06f, -0.06f) * k;

                if (muzzle != null)
                {
                    Vector3 m = camT.InverseTransformPoint(muzzle.position);
                    // Handguard: ~45% of the way from trigger to muzzle, just under the barrel line
                    Vector3 handguard = Vector3.Lerp(t, m, 0.45f);
                    leftWrist = handguard + new Vector3(-0.02f, -0.07f, -0.04f) * k;
                }
            }

            if (right != null) right.grip.position = camT.TransformPoint(rightWrist);
            if (left != null) left.grip.position = camT.TransformPoint(leftWrist);
        }

        /// <summary>
        /// The gun is usually held further out than real arms can reach.
        /// Stretch the arms (around the shoulders) up to MaxArmStretch, then slide the
        /// shoulders towards the gun until both grips sit at ReachRatio of the arm length.
        /// </summary>
        private static void FitReach(Transform root, ViewmodelArms arms, Camera cam)
        {
            float armLength = ArmLength(arms.Right);
            float needed = Mathf.Max(
                Vector3.Distance(arms.Right.upper.position, arms.Right.grip.position),
                Vector3.Distance(arms.Left.upper.position, arms.Left.grip.position)) / ReachRatio;
            if (armLength < 1e-5f || needed <= armLength) return;

            float stretch = Mathf.Min(needed / armLength, MaxArmStretch);
            Vector3 shoulders = ShoulderCenter(arms);
            root.localScale *= stretch;
            root.position += shoulders - ShoulderCenter(arms);   // scale around the shoulders

            // Slide the shoulders towards the gun, horizontally only, so they stay below the view
            armLength = ArmLength(arms.Right);
            var camT = cam.transform;
            Vector3 toGrips = camT.InverseTransformDirection(
                (arms.Right.grip.position + arms.Left.grip.position) * 0.5f - ShoulderCenter(arms));
            toGrips.y = 0f;
            if (toGrips.sqrMagnitude < 1e-6f) toGrips = Vector3.forward;
            Vector3 step = camT.TransformDirection(toGrips.normalized) * 0.01f;
            for (int i = 0; i < 100 && MaxGripDistance(arms) > armLength * ReachRatio; i++)
                root.position += step;
        }

        private static float ArmLength(ViewmodelArms.Arm arm) =>
            Vector3.Distance(arm.upper.position, arm.lower.position) + Vector3.Distance(arm.lower.position, arm.hand.position);

        private static Vector3 ShoulderCenter(ViewmodelArms arms) =>
            (arms.Right.upper.position + arms.Left.upper.position) * 0.5f;

        private static float MaxGripDistance(ViewmodelArms arms) => Mathf.Max(
            Vector3.Distance(arms.Right.upper.position, arms.Right.grip.position),
            Vector3.Distance(arms.Left.upper.position, arms.Left.grip.position));

        private static void OrientGrip(ViewmodelArms arms, ViewmodelArms.Arm arm)
        {
            Vector3 wristWorld = arm.grip.position;

            // Solve once to read the natural hand orientation, then go back to rest
            arm.RestoreRest();
            Vector3 hint = arm.upper.position + arms.transform.TransformDirection(arm.elbowHint);
            ViewmodelArms.SolveTwoBoneIK(arm.upper, arm.lower, arm.hand, wristWorld, hint, 1f);
            arm.grip.rotation = arm.hand.rotation;
            arm.RestoreRest();
        }
    }
}
