using System;
using System.Collections;
using UnityEngine;

namespace MyFPS.Game
{
    /// <summary>
    /// Starts the round that turns enemies hostile. Minimal for now: one round, started automatically after a
    /// delay or by calling StartRound(). The full arena flow (waves, end of round, rewards) builds on this.
    /// </summary>
    public class RoundManager : MonoBehaviour
    {
        [SerializeField] private bool _startOnPlay = true;
        [SerializeField] private float _startDelay = 3f;

        /// <summary>Raised when a round starts. Enemies listen to this to turn hostile.</summary>
        public static event Action RoundStarted;
        public static event Action RoundEnded;

        /// <summary>True between StartRound() and EndRound(). Enemies spawned mid-round go hostile at once.</summary>
        public static bool RoundInProgress { get; private set; }

        // Static state survives Play mode when domain reload is disabled, so clear it on every start
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            RoundStarted = null;
            RoundEnded = null;
            RoundInProgress = false;
        }

        private IEnumerator Start()
        {
            if (!_startOnPlay) yield break;
            if (_startDelay > 0f) yield return new WaitForSeconds(_startDelay);
            StartRound();
        }

        /// <summary>
        /// Hands the round start over to someone else (GameFlowManager starts it when its countdown says GO).
        /// Must be called before Start() runs, e.g. from Awake or a sceneLoaded callback.
        /// </summary>
        public void DisableAutoStart() => _startOnPlay = false;

        [ContextMenu("Start Round")]
        public void StartRound()
        {
            if (RoundInProgress) return;
            RoundInProgress = true;
            RoundStarted?.Invoke();
        }

        [ContextMenu("End Round")]
        public void EndRound()
        {
            if (!RoundInProgress) return;
            RoundInProgress = false;
            RoundEnded?.Invoke();
        }

        private void OnDestroy()
        {
            RoundInProgress = false;
        }
    }
}
