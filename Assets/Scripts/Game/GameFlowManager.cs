using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using MyFPS.Combat;
using MyFPS.UI;

namespace MyFPS.Game
{
    /// <summary>
    /// Level flow: 3-2-1-GO countdown (player frozen, can still look around) → kill every enemy →
    /// "well played" message and the RestartCube appears → shoot it to reload the level.
    /// A run timer starts on GO and stops on the last kill; the best time per level is saved (see BestTimes).
    /// Runs played in invincible mode are timed but never saved as a record.
    ///
    /// Added automatically to any scene that has enemies (see Install), so nothing needs to be placed by hand.
    /// Put one in the scene yourself to tweak its settings or to point it at a specific restart cube;
    /// the automatic one is then skipped.
    /// </summary>
    public class GameFlowManager : MonoBehaviour
    {
        [Header("Restart Cube")]
        [Tooltip("Hidden until every enemy is dead. Left empty, the scene is searched for an object with the name below.")]
        [SerializeField] private GameObject _restartCube;
        [SerializeField] private string _restartCubeName = "RestartCube";

        [Header("Countdown")]
        [SerializeField, Min(0)] private int _countdownFrom = 3;
        [SerializeField, Min(0.1f)] private float _stepDuration = 0.8f;
        [Tooltip("Block moving, shooting and aiming until GO. Looking around stays allowed.")]
        [SerializeField] private bool _freezePlayerDuringCountdown = true;

        [Header("Victory")]
        [Tooltip("Pause between the last kill and the victory message, so the kill feedback reads first.")]
        [SerializeField, Min(0f)] private float _victoryDelay = 0.6f;

        [Header("Run Timer")]
        [Tooltip("Real time, so hit-stop and kill slow-mo don't change the clock.")]
        [SerializeField] private bool _timerUsesRealTime = true;

        private GameHUD _hud;
        private RoundManager _round;
        private InputManager _input;
        private int _total;
        private bool _won;

        private string _level;
        private float _runStart;
        private float _runTime;
        private bool _timerRunning;
        private bool _timed; // the last kill stopped a running clock, so _runTime is a real clear time
        private PlayerHealth _player;

        // Real time minus the web build's "Click to play" pauses, which freeze the game
        private float Now => _timerUsesRealTime ? Time.unscaledTime - ClickToPlay.TotalPausedTime : Time.time;

        #region Auto-install

        // The first scene of Play mode never raises sceneLoaded for a handler registered this early in the editor,
        // so install for it directly here, and use sceneLoaded for every later load (restarts, scene changes).
        // Both run after the scene's Awake/OnEnable but before any Start, so RoundManager can still be told
        // not to auto-start.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TryCreate();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) TryCreate();
        }

        private static void TryCreate()
        {
            if (FindAnyObjectByType<GameFlowManager>() != null) return;
            if (FindAnyObjectByType<Enemy>() == null) return;
            new GameObject("GameFlow (auto)").AddComponent<GameFlowManager>();
        }

        #endregion

        private void Awake()
        {
            _round = FindAnyObjectByType<RoundManager>();
            _round?.DisableAutoStart(); // the round starts on GO instead
            _input = FindAnyObjectByType<InputManager>();

            _hud = FindAnyObjectByType<GameHUD>();
            if (_hud == null) _hud = new GameObject("GameHUD").AddComponent<GameHUD>();

            if (_restartCube == null) _restartCube = FindInScene(_restartCubeName);
            if (_restartCube != null)
            {
                _restartCube.SetActive(false);
                if (!_restartCube.TryGetComponent(out RestartTarget _))
                    _restartCube.AddComponent<RestartTarget>();
            }
            else
            {
                Debug.LogWarning($"[GameFlowManager] No restart cube found (looked for '{_restartCubeName}'). " +
                                 "The level can't be restarted by shooting.", this);
            }
        }

        private void OnEnable() => Enemy.Died += HandleEnemyDied;

        private void OnDisable()
        {
            Enemy.Died -= HandleEnemyDied;
            if (_player != null) _player.Died -= HandlePlayerDied;
        }

        private IEnumerator Start()
        {
            _total = Enemy.Active.Count;
            _hud.SetEnemyCount(_total, _total);

            _level = SceneManager.GetActiveScene().name;
            _hud.ShowTimer(BestTimes.Get(_level), PlayerHealth.InvincibleMode);
            _player = FindAnyObjectByType<PlayerHealth>();
            if (_player != null) _player.Died += HandlePlayerDied;

            if (_freezePlayerDuringCountdown) SetPlayerFrozen(true);

            for (int i = _countdownFrom; i > 0; i--)
            {
                _hud.ShowCountdown(i.ToString(), false);
                yield return new WaitForSecondsRealtime(_stepDuration);
            }

            _hud.ShowCountdown("GO!", true);
            if (_freezePlayerDuringCountdown) SetPlayerFrozen(false);
            _round?.StartRound();
            _runStart = Now;
            _timerRunning = !_won && (_player == null || !_player.IsDead);
        }

        private void Update()
        {
            if (!_timerRunning) return;
            _runTime = Now - _runStart;
            _hud.SetTimer(_runTime);
        }

        private void HandlePlayerDied()
        {
            if (!_timerRunning) return;
            _timerRunning = false;
            _hud.StopTimer(failed: true);
        }

        private void HandleEnemyDied(Enemy enemy)
        {
            int remaining = Enemy.Active.Count;
            _total = Mathf.Max(_total, remaining + 1); // enemies spawned after Start still count
            _hud.OnEnemyKilled(remaining, _total);

            if (remaining == 0 && !_won)
            {
                _won = true;
                if (_timerRunning)
                {
                    // Stop the clock on the kill itself, not after the victory delay
                    _timerRunning = false;
                    _timed = true;
                    _runTime = Now - _runStart;
                    _hud.SetTimer(_runTime);
                    _hud.StopTimer(failed: false);
                }
                StartCoroutine(VictoryRoutine());
            }
        }

        private IEnumerator VictoryRoutine()
        {
            yield return new WaitForSecondsRealtime(_victoryDelay);
            _round?.EndRound();

            if (_timed)
            {
                float? previousBest = BestTimes.Get(_level);
                bool invincible = PlayerHealth.InvincibleMode;
                bool record = !invincible && BestTimes.Submit(_level, _runTime);
                _hud.ShowVictory(_runTime, previousBest, record, invincible);
            }
            else
            {
                _hud.ShowVictory();
            }
            if (_restartCube != null) _restartCube.SetActive(true);
        }

        /// <summary>Reloads the current scene, also when it isn't in the Build Settings (editor only).</summary>
        public static void RestartScene()
        {
            Time.timeScale = 1f;
            Scene scene = SceneManager.GetActiveScene();
#if UNITY_EDITOR
            if (scene.buildIndex < 0)
            {
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                    scene.path, new LoadSceneParameters(LoadSceneMode.Single));
                return;
            }
#endif
            SceneManager.LoadScene(scene.buildIndex);
        }

        private void SetPlayerFrozen(bool frozen)
        {
            if (_input == null) return;
            var onFoot = _input.onFoot;
            UnityEngine.InputSystem.InputAction[] actions =
                { onFoot.Movement, onFoot.Jump, onFoot.Crouch, onFoot.Sprint, onFoot.Fire, onFoot.Reload, onFoot.Aim };
            foreach (var action in actions)
            {
                if (frozen) action.Disable();
                else action.Enable();
            }
        }

        /// <summary>Finds an object by name in the active scene, inactive ones included (GameObject.Find skips those).</summary>
        private static GameObject FindInScene(string objectName)
        {
            if (string.IsNullOrEmpty(objectName)) return null;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == objectName) return t.gameObject;
            return null;
        }
    }
}
