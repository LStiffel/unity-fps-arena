using System.Runtime.InteropServices;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using MyFPS.Combat;

namespace MyFPS.Game
{
    /// <summary>
    /// Web builds only (or Tools > Web Build > Simulate Web Build in the editor).
    /// Browsers lock the mouse only in answer to a click, and always release it on Escape. While the player is alive
    /// and the mouse isn't locked, this pauses the game behind a "Click to play" screen. The click that dismisses it
    /// grants the lock, and isn't fired as a shot.
    /// </summary>
    public class ClickToPlay : MonoBehaviour
    {
        public static bool IsPaused { get; private set; }

        /// <summary>Unscaled seconds spent paused here since startup, for clocks that run on real time.</summary>
        public static float TotalPausedTime => _pausedTotal + (IsPaused ? Time.unscaledTime - _pauseStart : 0f);

        private static float _pausedTotal;
        private static float _pauseStart;

        private InputManager _input;
        private float _savedTimeScale = 1f;
        private CanvasGroup _overlay;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int FPS_IsPointerLocked();
#endif

        #region Auto-install

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!ShouldRun) return;
            var go = new GameObject("ClickToPlay (auto)");
            DontDestroyOnLoad(go);
            go.AddComponent<ClickToPlay>();
        }

        private static bool ShouldRun
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return true;
#elif UNITY_EDITOR
                return UnityEditor.EditorPrefs.GetBool(VfxFallback.SimulateWebKey, false);
#else
                return false;
#endif
            }
        }

        #endregion

        private void Awake()
        {
            BuildOverlay();
            _overlay.alpha = 0f;
        }

        private void Update()
        {
            // InputManager is per scene: find it again after each load. It is disabled on death.
            if (_input == null) _input = FindAnyObjectByType<InputManager>();
            bool playing = _input != null && _input.isActiveAndEnabled;

            if (!playing)
            {
                if (IsPaused) Resume();
                _overlay.alpha = 0f;
                return;
            }

            bool locked = IsPointerLocked();
            if (!IsPaused)
            {
                if (!locked) Pause();
                return;
            }

            if (locked)
            {
                // Wait for the button to come up, so the click that granted the lock doesn't shoot
                if (!LeftButtonHeld()) Resume();
                return;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            // Keep a lock request pending: the browser grants it on the player's next click on the page
            if (Cursor.lockState != CursorLockMode.Locked) Cursor.lockState = CursorLockMode.Locked;
#else
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
#endif
        }

        private void OnDestroy()
        {
            if (IsPaused) Resume();
        }

        private static bool IsPointerLocked()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return FPS_IsPointerLocked() != 0;
#else
            // Editor simulation: Escape stands in for the browser releasing the mouse
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                Cursor.lockState = CursorLockMode.None;
            return Cursor.lockState == CursorLockMode.Locked && Application.isFocused;
#endif
        }

        private static bool LeftButtonHeld() => Mouse.current != null && Mouse.current.leftButton.isPressed;

        private void Pause()
        {
            IsPaused = true;
            _pauseStart = Time.unscaledTime;
            _savedTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            _input.SetGameplayInputEnabled(false);

            // Drop any stale request so a fresh one is made (web) or the cursor is free to click (editor)
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            _overlay.alpha = 1f;
        }

        private void Resume()
        {
            _pausedTotal += Time.unscaledTime - _pauseStart;
            IsPaused = false;
            Time.timeScale = _savedTimeScale;
            AudioListener.pause = false;
            if (_input != null && _input.isActiveAndEnabled)
            {
                _input.SetGameplayInputEnabled(true);
                Cursor.visible = false;
            }
            _overlay.alpha = 0f;
        }

        #region Build

        private void BuildOverlay()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100; // above HUD and death screen
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _overlay = gameObject.AddComponent<CanvasGroup>();
            _overlay.blocksRaycasts = false;
            _overlay.interactable = false;

            var bg = new GameObject("Dim", typeof(RectTransform)).AddComponent<Image>();
            bg.transform.SetParent(transform, false);
            bg.color = new Color(0f, 0f, 0f, 0.65f);
            bg.raycastTarget = false;
            Stretch(bg.rectTransform);

            NewText("Title", "CLICK TO PLAY", 72f, new Vector2(0f, 30f));
            NewText("Hint", "Esc releases the mouse and pauses the game", 28f, new Vector2(0f, -45f))
                .color = new Color(1f, 1f, 1f, 0.6f);
        }

        private TextMeshProUGUI NewText(string name, string content, float size, Vector2 pos)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(transform, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            text.text = content;
            text.fontSize = size;
            text.fontStyle = FontStyles.Bold;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            var rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(1600f, 100f);
            rect.anchoredPosition = pos;
            return text;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        #endregion
    }
}
