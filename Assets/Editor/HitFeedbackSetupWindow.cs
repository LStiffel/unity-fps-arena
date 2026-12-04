using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using MyFPS.Combat;
using MyFPS.UI;

namespace MyFPS.Combat.Editor
{
    /// <summary>
    /// Tools > Combat > Hit Feedback Setup.
    /// Audits and fixes everything the hit feedback system needs:
    ///   - a HitmarkerUI centred on a Canvas in the open scene (+ its sound clips)
    ///   - EnemyHitFlash on every enemy
    ///   - the head Hitbox of every enemy flagged Is Head
    /// Enemy prefabs are edited as assets (base prefabs before variants, so variants inherit instead of
    /// getting duplicates). Enemies in the scene that aren't prefab instances are edited in place.
    /// </summary>
    public class HitFeedbackSetupWindow : EditorWindow
    {
        private const string HeadKeyword = "head";

        private Vector2 _scroll;
        private readonly List<EnemyEntry> _enemies = new List<EnemyEntry>();
        private HitmarkerUI _hitmarker;
        private Canvas _canvas;

        /// <summary>One enemy to audit: either a prefab asset or a non-prefab enemy in the scene.</summary>
        private class EnemyEntry
        {
            public string Label;
            public string PrefabPath;   // null for scene objects
            public Enemy SceneEnemy;    // null for prefabs
            public bool IsVariant;
            public bool HasFlash;
            public int HitboxCount;
            public int HeadCount;
            public bool HasHitTrigger;

            public bool NeedsFix => !HasFlash || (HitboxCount > 0 && HeadCount == 0);
        }

        [MenuItem("Tools/Combat/Hit Feedback Setup")]
        private static void Open()
        {
            var window = GetWindow<HitFeedbackSetupWindow>("Hit Feedback");
            window.minSize = new Vector2(380, 300);
            window.Refresh();
        }

        private void OnEnable()
        {
            Refresh();
            EditorSceneManager.activeSceneChangedInEditMode += OnSceneChanged;
        }

        private void OnDisable()
        {
            EditorSceneManager.activeSceneChangedInEditMode -= OnSceneChanged;
        }

        private void OnSceneChanged(UnityEngine.SceneManagement.Scene a, UnityEngine.SceneManagement.Scene b) => Refresh();

        #region Audit

        private void Refresh()
        {
            _hitmarker = FindFirstObjectByType<HitmarkerUI>(FindObjectsInactive.Include);
            _canvas = _hitmarker != null
                ? _hitmarker.GetComponentInParent<Canvas>()
                : FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .FirstOrDefault(c => c.isRootCanvas);

            _enemies.Clear();

            foreach (string guid in AssetDatabase.FindAssets("t:Prefab"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/")) continue;

                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var enemy = root != null ? root.GetComponentInChildren<Enemy>(true) : null;
                if (enemy == null) continue;

                var entry = new EnemyEntry
                {
                    Label = System.IO.Path.GetFileNameWithoutExtension(path),
                    PrefabPath = path,
                    IsVariant = PrefabUtility.GetPrefabAssetType(root) == PrefabAssetType.Variant,
                };
                Audit(enemy, entry);
                _enemies.Add(entry);
            }

            foreach (var enemy in FindObjectsByType<Enemy>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (PrefabUtility.IsPartOfPrefabInstance(enemy)) continue; // covered by its prefab asset

                var entry = new EnemyEntry { Label = $"{enemy.name} (scene)", SceneEnemy = enemy };
                Audit(enemy, entry);
                _enemies.Add(entry);
            }

            Repaint();
        }

        private static void Audit(Enemy enemy, EnemyEntry entry)
        {
            entry.HasFlash = enemy.GetComponent<EnemyHitFlash>() != null;

            var hitboxes = enemy.GetComponentsInChildren<Hitbox>(true);
            entry.HitboxCount = hitboxes.Length;
            entry.HeadCount = hitboxes.Count(h => new SerializedObject(h).FindProperty("_isHead").boolValue);

            var animator = enemy.GetComponentInChildren<Animator>(true);
            var controller = animator != null ? animator.runtimeAnimatorController as UnityEditor.Animations.AnimatorController : null;
            entry.HasHitTrigger = controller != null && controller.parameters.Any(p =>
                p.name == "Hit" && p.type == AnimatorControllerParameterType.Trigger);
        }

        #endregion

        #region GUI

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            DrawHitmarkerSection();
            EditorGUILayout.Space(12);
            DrawEnemySection();

            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Refresh", GUILayout.Height(24))) Refresh();

                using (new EditorGUI.DisabledScope(_hitmarker != null && !HasMissingSounds(_hitmarker) && !_enemies.Any(e => e.NeedsFix)))
                {
                    if (GUILayout.Button("Fix Everything", GUILayout.Height(24)))
                    {
                        if (_hitmarker == null) CreateHitmarker();
                        if (HasMissingSounds(_hitmarker))
                        {
                            var clips = HitSoundGenerator.LoadExisting();
                            AssignSounds(_hitmarker, clips.Complete ? clips : HitSoundGenerator.GenerateAll(), overwriteCustom: false);
                        }
                        FixAllEnemies();
                        GUIUtility.ExitGUI(); // assets were imported mid-frame — skip the rest of this layout pass
                    }
                }
            }
            EditorGUILayout.Space(4);
        }

        private void DrawHitmarkerSection()
        {
            EditorGUILayout.LabelField("Crosshair Hitmarker (open scene)", EditorStyles.boldLabel);

            if (_hitmarker == null)
            {
                EditorGUILayout.HelpBox(
                    _canvas == null
                        ? "No HitmarkerUI and no Canvas in the scene. One will be created."
                        : $"No HitmarkerUI in the scene. It will be added under '{_canvas.name}'.",
                    MessageType.Warning);

                if (GUILayout.Button("Create Hitmarker")) CreateHitmarker();
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("✔ Found", GUILayout.Width(60));
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField(_hitmarker, typeof(HitmarkerUI), true);
            }

            // Sound clips edited straight from here — the rest of the tuning is on the component
            var so = new SerializedObject(_hitmarker);
            so.Update();
            EditorGUILayout.PropertyField(so.FindProperty("_hitClip"), new GUIContent("Hit Sound"));
            EditorGUILayout.PropertyField(so.FindProperty("_headClip"), new GUIContent("Headshot Sound"));
            EditorGUILayout.PropertyField(so.FindProperty("_killClip"), new GUIContent("Kill Sound"));
            so.ApplyModifiedProperties();

            if (HasMissingSounds(_hitmarker))
                EditorGUILayout.HelpBox("Some sounds are empty — generate placeholders or assign your own clips.", MessageType.Info);

            bool generated = HitSoundGenerator.LoadExisting().Complete;
            if (GUILayout.Button(generated ? "Regenerate Placeholder Sounds" : "Generate Placeholder Sounds"))
            {
                // Only fills empty slots and slots already using generated clips — custom clips are kept
                AssignSounds(_hitmarker, HitSoundGenerator.GenerateAll(), overwriteCustom: false);
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.LabelField($"Synthesized .wav files in {HitSoundGenerator.Folder}", EditorStyles.miniLabel);
        }

        private static bool HasMissingSounds(HitmarkerUI hitmarker)
        {
            var so = new SerializedObject(hitmarker);
            return so.FindProperty("_hitClip").objectReferenceValue == null
                || so.FindProperty("_headClip").objectReferenceValue == null
                || so.FindProperty("_killClip").objectReferenceValue == null;
        }

        private static void AssignSounds(HitmarkerUI hitmarker, HitSoundGenerator.Clips clips, bool overwriteCustom)
        {
            var so = new SerializedObject(hitmarker);
            Assign(so.FindProperty("_hitClip"), clips.Hit, overwriteCustom);
            Assign(so.FindProperty("_headClip"), clips.Head, overwriteCustom);
            Assign(so.FindProperty("_killClip"), clips.Kill, overwriteCustom);
            so.ApplyModifiedProperties();
        }

        private static void Assign(SerializedProperty slot, AudioClip clip, bool overwriteCustom)
        {
            if (clip == null) return;
            var current = slot.objectReferenceValue as AudioClip;
            if (current == null || overwriteCustom || HitSoundGenerator.IsGenerated(current))
                slot.objectReferenceValue = clip;
        }

        private void DrawEnemySection()
        {
            EditorGUILayout.LabelField("Enemies", EditorStyles.boldLabel);

            if (_enemies.Count == 0)
            {
                EditorGUILayout.HelpBox("No prefab or scene object with an Enemy component found.", MessageType.Info);
                return;
            }

            foreach (var e in _enemies)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(e.Label + (e.IsVariant ? "  (variant)" : ""), EditorStyles.boldLabel);
                        if (GUILayout.Button("Select", GUILayout.Width(60))) Select(e);
                        using (new EditorGUI.DisabledScope(!e.NeedsFix))
                            if (GUILayout.Button("Fix", GUILayout.Width(40)))
                            {
                                // Deferred: fixing refreshes _enemies, which we're iterating right now
                                var entry = e;
                                EditorApplication.delayCall += () => { Fix(entry); Refresh(); };
                            }
                    }

                    StatusLine(e.HasFlash, "EnemyHitFlash", "missing EnemyHitFlash");

                    if (e.HitboxCount == 0)
                        StatusLine(false, "", "no Hitbox components — shots won't register as enemy hits");
                    else
                        StatusLine(e.HeadCount > 0,
                            $"{e.HeadCount} head hitbox(es) of {e.HitboxCount}",
                            $"no head hitbox flagged ({e.HitboxCount} hitboxes) — Fix looks for '{HeadKeyword}' / the humanoid Head bone");

                    // Optional: only informational
                    EditorGUILayout.LabelField(e.HasHitTrigger
                        ? "✔ Animator has 'Hit' trigger (flinch)"
                        : "– No 'Hit' trigger in Animator (optional: add one for a flinch animation)",
                        EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.HelpBox(
                "If Fix can't find the head, select the head Hitbox yourself and tick 'Is Head'.",
                MessageType.None);
        }

        private static void StatusLine(bool ok, string okText, string badText)
        {
            var style = new GUIStyle(EditorStyles.label) { richText = true };
            EditorGUILayout.LabelField(ok ? $"✔ {okText}" : $"<color=#E8A33C>✖ {badText}</color>", style);
        }

        private static void Select(EnemyEntry e)
        {
            Object target = e.SceneEnemy != null
                ? e.SceneEnemy.gameObject
                : AssetDatabase.LoadAssetAtPath<GameObject>(e.PrefabPath);
            Selection.activeObject = target;
            EditorGUIUtility.PingObject(target);
        }

        #endregion

        #region Fixes

        private void CreateHitmarker()
        {
            if (_canvas == null)
            {
                var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                Undo.RegisterCreatedObjectUndo(canvasGo, "Create Canvas");
                _canvas = canvasGo.GetComponent<Canvas>();
                _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.matchWidthOrHeight = 0.5f;
            }

            var go = new GameObject("Hitmarker", typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(go, "Create Hitmarker");
            var rt = (RectTransform)go.transform;
            rt.SetParent(_canvas.transform, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            rt.SetAsLastSibling(); // drawn on top of the rest of the HUD

            _hitmarker = Undo.AddComponent<HitmarkerUI>(go);
            AssignSounds(_hitmarker, HitSoundGenerator.LoadExisting(), overwriteCustom: false);
            EditorSceneManager.MarkSceneDirty(go.scene);
            Selection.activeGameObject = go;
            Refresh();
        }

        private void FixAllEnemies()
        {
            // Base prefabs first: variants then inherit the added components instead of getting their own copy
            foreach (var e in _enemies.Where(e => e.NeedsFix).OrderBy(e => e.IsVariant))
            {
                // A variant may already be fixed by its base — re-audit before touching it
                if (e.PrefabPath != null && e.IsVariant && !PrefabNeedsFix(e.PrefabPath)) continue;
                Fix(e);
            }
            Refresh();
        }

        private static bool PrefabNeedsFix(string path)
        {
            var enemy = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponentInChildren<Enemy>(true);
            var entry = new EnemyEntry();
            Audit(enemy, entry);
            return entry.NeedsFix;
        }

        private static void Fix(EnemyEntry e)
        {
            if (e.SceneEnemy != null)
            {
                FixEnemy(e.SceneEnemy, useUndo: true);
                EditorSceneManager.MarkSceneDirty(e.SceneEnemy.gameObject.scene);
                return;
            }

            using (var scope = new PrefabUtility.EditPrefabContentsScope(e.PrefabPath))
            {
                var enemy = scope.prefabContentsRoot.GetComponentInChildren<Enemy>(true);
                if (enemy != null) FixEnemy(enemy, useUndo: false);
            }
        }

        private static void FixEnemy(Enemy enemy, bool useUndo)
        {
            if (enemy.GetComponent<EnemyHitFlash>() == null)
            {
                if (useUndo) Undo.AddComponent<EnemyHitFlash>(enemy.gameObject);
                else enemy.gameObject.AddComponent<EnemyHitFlash>();
            }

            var hitboxes = enemy.GetComponentsInChildren<Hitbox>(true);
            if (hitboxes.Length == 0) return;
            if (hitboxes.Any(h => new SerializedObject(h).FindProperty("_isHead").boolValue)) return;

            foreach (var head in FindHeadHitboxes(enemy, hitboxes))
            {
                var so = new SerializedObject(head);
                so.FindProperty("_isHead").boolValue = true;
                if (useUndo) so.ApplyModifiedProperties();
                else so.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log($"[Hit Feedback Setup] Flagged '{head.name}' as head hitbox on '{enemy.name}'.", head);
            }
        }

        /// <summary>
        /// Head = hitbox on/under the humanoid Head bone, otherwise any hitbox with "head" in its own
        /// or a parent's name (up to the enemy root).
        /// </summary>
        private static IEnumerable<Hitbox> FindHeadHitboxes(Enemy enemy, Hitbox[] hitboxes)
        {
            var animator = enemy.GetComponentInChildren<Animator>(true);
            Transform headBone = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;

            if (headBone != null)
            {
                var onBone = hitboxes.Where(h => h.transform == headBone || h.transform.IsChildOf(headBone)).ToList();
                if (onBone.Count > 0) return onBone;
            }

            return hitboxes.Where(h => NameChainContains(h.transform, enemy.transform, HeadKeyword));
        }

        private static bool NameChainContains(Transform t, Transform stopAt, string keyword)
        {
            for (; t != null && t != stopAt; t = t.parent)
                if (t.name.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        #endregion
    }
}
