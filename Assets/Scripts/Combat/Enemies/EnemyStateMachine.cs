using UnityEngine;

namespace MyFPS.Combat
{
    /// <summary>
    /// Owns the current state and handles transitions.
    /// Deliberately kept dumb — no game logic lives here.
    /// </summary>
    public class EnemyStateMachine
    {
        public IEnemyState CurrentState { get; private set; }

        /// <summary>
        /// Transition to a new state. Calls Exit on the old, Enter on the new.
        /// Pass null to clear state (e.g. on death).
        /// </summary>
        public void ChangeState(IEnemyState newState)
        {
            if (newState == CurrentState) return;

            CurrentState?.Exit();
            CurrentState = newState;
            CurrentState?.Enter();
        }

        /// <summary>Call every frame from Enemy.Update().</summary>
        public void Tick(float deltaTime)
        {
            CurrentState?.Tick(deltaTime);
        }
    }
}