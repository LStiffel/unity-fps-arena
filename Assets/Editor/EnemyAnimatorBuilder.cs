using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace MyFPS.Combat.Editor
{
    /// <summary>
    /// Tools > Combat > Build Enemy Animator.
    /// Generates the rifle enemy's Animator Controller and upper-body mask, then assigns the controller to
    /// EnemyRifle.prefab. Safe to re-run: the two generated assets are replaced, so edit this file rather
    /// than the controller by hand.
    ///
    /// Base layer  (legs)        Idle, or a 2D locomotion blend tree driven by MoveX / MoveZ (local m/s).
    /// UpperBody   (mask)        Rifle stance: raise, aim, fire, reload. Stands down while running.
    /// Flinch      (mask, 0.6)   Hit reaction layered over everything else.
    /// </summary>
    public static class EnemyAnimatorBuilder
    {
        private const string ControllerPath = "Assets/Animations/EnemyRifle/EnemyRifle.controller";
        private const string MaskPath = "Assets/Animations/EnemyRifle/EnemyRifleUpperBody.mask";
        private const string PrefabPath = "Assets/Prefabs/Characters/EnemyRifle/EnemyRifle.prefab";
        private const string ClipFolder = "Assets/Prefabs/Characters/EnemyRifle/Animations/";
        private const string FbxFolder = "Assets/Animations/EnemyRifle/";

        private const string IsHostile = "IsHostile";
        private const string Fire = "Fire";
        private const string Reload = "Reload";
        private const string Hit = "Hit";
        private const string MoveX = "MoveX";
        private const string MoveZ = "MoveZ";
        private const string ReloadSpeed = "ReloadSpeed"; // Multiplier from the enemy profile

        // Speed the walk and strafe clips are normalised to, so they share one ring in the blend tree.
        private const float AimedMoveSpeed = 1.4f;
        // Measured from the clips' hip travel.
        private const float WalkClipSpeed = 1.40f;
        private const float BackwardClipSpeed = 1.06f;
        private const float StrafeLeftClipSpeed = 1.48f;
        private const float StrafeRightClipSpeed = 0.81f;
        private const float RunClipSpeed = 3.37f;

        // Forward speed where the rifle comes down for running. Two values, so it can't flicker at the boundary.
        private const float RunStartSpeed = 2.2f;
        private const float RunStopSpeed = 2f;

        private const float FlinchWeight = 0.6f;

        private class Clips
        {
            public AnimationClip Idle, Aim, Raise, Shoot;
            public AnimationClip Walk, Backward, StrafeLeft, StrafeRight, Run, ReloadRifle, HitReaction;

            public bool AllFound => new[]
            {
                Idle, Aim, Raise, Shoot, Walk, Backward, StrafeLeft, StrafeRight, Run, ReloadRifle, HitReaction
            }.All(clip => clip != null);
        }

        [MenuItem("Tools/Combat/Build Enemy Animator")]
        private static void Build()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("Enemy Animator: exit Play mode before building.");
                return;
            }

            Clips clips = LoadClips();
            if (!clips.AllFound)
            {
                Debug.LogError("Enemy Animator: nothing was changed because a clip is missing. See the errors above.");
                return;
            }

            AssetDatabase.DeleteAsset(ControllerPath);
            AssetDatabase.DeleteAsset(MaskPath);

            AvatarMask mask = CreateUpperBodyMask();
            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

            controller.AddParameter(IsHostile, AnimatorControllerParameterType.Bool);
            controller.AddParameter(Fire, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(Reload, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(Hit, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(MoveX, AnimatorControllerParameterType.Float);
            controller.AddParameter(MoveZ, AnimatorControllerParameterType.Float);
            controller.AddParameter(new AnimatorControllerParameter
            {
                name = ReloadSpeed,
                type = AnimatorControllerParameterType.Float,
                defaultFloat = 1f,
            });

            BuildBaseLayer(controller, clips);
            BuildUpperBodyLayer(AddMaskedLayer(controller, "UpperBody", mask, 1f), clips);
            BuildFlinchLayer(AddMaskedLayer(controller, "Flinch", mask, FlinchWeight), clips);

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();

            AssignToPrefab(controller);
            Debug.Log($"Enemy Animator: built {ControllerPath} and assigned it to {PrefabPath}.", controller);
        }

        #region Assets

        private static Clips LoadClips()
        {
            return new Clips
            {
                Idle = LoadAnim("Idle"),
                Aim = LoadAnim("Rifle Aiming Idle"),
                Raise = LoadAnim("Rifle Down To Aim"),
                Shoot = LoadAnim("Firing Rifle"),
                Walk = LoadFbxClip("Walk With Rifle"),
                Backward = LoadFbxClip("Backwards Rifle Walk"),
                StrafeLeft = LoadFbxClip("Strafe Left"),
                StrafeRight = LoadFbxClip("Strafe Right"),
                Run = LoadFbxClip("Rifle Run"),
                ReloadRifle = LoadFbxClip("Reloading"),
                HitReaction = LoadFbxClip("Hit Reaction"),
            };
        }

        private static AnimationClip LoadAnim(string clipName)
        {
            string path = $"{ClipFolder}{clipName}.anim";
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null) Debug.LogError($"Enemy Animator: clip not found at {path}");
            return clip;
        }

        private static AnimationClip LoadFbxClip(string clipName)
        {
            string path = $"{FbxFolder}{clipName}.fbx";
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
            if (clip == null) Debug.LogError($"Enemy Animator: no clip found in {path}");
            return clip;
        }

        private static AvatarMask CreateUpperBodyMask()
        {
            var mask = new AvatarMask();
            for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
                mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);

            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftHandIK, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightHandIK, true);

            AssetDatabase.CreateAsset(mask, MaskPath);
            return mask;
        }

        private static void AssignToPrefab(AnimatorController controller)
        {
            GameObject prefab = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                prefab.GetComponentInChildren<Animator>().runtimeAnimatorController = controller;
                PrefabUtility.SaveAsPrefabAsset(prefab, PrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefab);
            }
        }

        #endregion

        #region Layers

        private static void BuildBaseLayer(AnimatorController controller, Clips clips)
        {
            AnimatorStateMachine machine = controller.layers[0].stateMachine;

            AnimatorState idle = machine.AddState("Idle");
            idle.motion = clips.Idle;

            AnimatorState locomotion = controller.CreateBlendTreeInController("Locomotion", out BlendTree tree, 0);
            tree.blendType = BlendTreeType.FreeformDirectional2D;
            tree.blendParameter = MoveX;
            tree.blendParameterY = MoveZ;
            tree.useAutomaticThresholds = false;
            tree.children = new[]
            {
                Child(clips.Aim, 0f, 0f, 1f),
                Child(clips.Walk, 0f, AimedMoveSpeed, AimedMoveSpeed / WalkClipSpeed),
                Child(clips.Backward, 0f, -AimedMoveSpeed, AimedMoveSpeed / BackwardClipSpeed),
                Child(clips.StrafeLeft, -AimedMoveSpeed, 0f, AimedMoveSpeed / StrafeLeftClipSpeed),
                Child(clips.StrafeRight, AimedMoveSpeed, 0f, AimedMoveSpeed / StrafeRightClipSpeed),
                Child(clips.Run, 0f, RunClipSpeed, 1f),
            };

            machine.defaultState = idle;
            Transition(idle, locomotion, 0.15f).AddCondition(AnimatorConditionMode.If, 0f, IsHostile);
            Transition(locomotion, idle, 0.25f).AddCondition(AnimatorConditionMode.IfNot, 0f, IsHostile);
        }

        private static void BuildUpperBodyLayer(AnimatorStateMachine machine, Clips clips)
        {
            AnimatorState empty = machine.AddState("Empty"); // No motion: the legs' clip shows through
            AnimatorState raise = AddClipState(machine, "Raise", clips.Raise);
            AnimatorState aim = AddClipState(machine, "Aim", clips.Aim);
            AnimatorState fire = AddClipState(machine, "Fire", clips.Shoot);
            AnimatorState reload = AddClipState(machine, "Reload", clips.ReloadRifle);
            reload.speedParameterActive = true;
            reload.speedParameter = ReloadSpeed;
            machine.defaultState = empty;

            AnimatorStateTransition toRaise = Transition(empty, raise, 0.15f);
            toRaise.AddCondition(AnimatorConditionMode.If, 0f, IsHostile);
            toRaise.AddCondition(AnimatorConditionMode.Less, RunStopSpeed, MoveZ);

            ExitTimeTransition(raise, aim, 0.9f, 0.1f);
            Transition(raise, empty, 0.2f).AddCondition(AnimatorConditionMode.IfNot, 0f, IsHostile);
            Transition(raise, empty, 0.2f).AddCondition(AnimatorConditionMode.Greater, RunStartSpeed, MoveZ);

            Transition(aim, empty, 0.2f).AddCondition(AnimatorConditionMode.IfNot, 0f, IsHostile);
            Transition(aim, empty, 0.2f).AddCondition(AnimatorConditionMode.Greater, RunStartSpeed, MoveZ);

            Transition(aim, fire, 0f).AddCondition(AnimatorConditionMode.If, 0f, Fire);
            Transition(fire, fire, 0f).AddCondition(AnimatorConditionMode.If, 0f, Fire);
            ExitTimeTransition(fire, aim, 0.9f, 0.05f);

            AnimatorStateTransition startReload = machine.AddAnyStateTransition(reload);
            Configure(startReload, 0.15f);
            startReload.canTransitionToSelf = false;
            startReload.AddCondition(AnimatorConditionMode.If, 0f, Reload);
            ExitTimeTransition(reload, aim, 0.95f, 0.15f);
        }

        private static void BuildFlinchLayer(AnimatorStateMachine machine, Clips clips)
        {
            AnimatorState empty = machine.AddState("Empty");
            AnimatorState hit = AddClipState(machine, "Hit", clips.HitReaction);
            machine.defaultState = empty;

            AnimatorStateTransition startHit = machine.AddAnyStateTransition(hit);
            Configure(startHit, 0.05f);
            startHit.canTransitionToSelf = true; // Each new hit restarts the flinch
            startHit.AddCondition(AnimatorConditionMode.If, 0f, Hit);
            ExitTimeTransition(hit, empty, 0.85f, 0.15f);
        }

        #endregion

        #region Helpers

        private static AnimatorStateMachine AddMaskedLayer(AnimatorController controller, string layerName,
            AvatarMask mask, float weight)
        {
            var machine = new AnimatorStateMachine
            {
                name = layerName,
                hideFlags = HideFlags.HideInHierarchy,
            };
            AssetDatabase.AddObjectToAsset(machine, controller);

            controller.AddLayer(new AnimatorControllerLayer
            {
                name = layerName,
                stateMachine = machine,
                avatarMask = mask,
                defaultWeight = weight,
                blendingMode = AnimatorLayerBlendingMode.Override,
            });
            return machine;
        }

        private static AnimatorState AddClipState(AnimatorStateMachine machine, string stateName, Motion motion)
        {
            AnimatorState state = machine.AddState(stateName);
            state.motion = motion;
            return state;
        }

        private static ChildMotion Child(Motion motion, float x, float z, float timeScale)
        {
            return new ChildMotion { motion = motion, position = new Vector2(x, z), timeScale = timeScale };
        }

        private static AnimatorStateTransition Transition(AnimatorState from, AnimatorState to, float duration)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            Configure(transition, duration);
            return transition;
        }

        private static void ExitTimeTransition(AnimatorState from, AnimatorState to, float exitTime, float duration)
        {
            AnimatorStateTransition transition = Transition(from, to, duration);
            transition.hasExitTime = true;
            transition.exitTime = exitTime;
        }

        private static void Configure(AnimatorStateTransition transition, float duration)
        {
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = duration;
        }

        #endregion
    }
}
