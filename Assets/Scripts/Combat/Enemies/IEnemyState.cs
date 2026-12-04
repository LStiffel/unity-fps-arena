namespace MyFPS.Combat
{
    /// <summary>
    /// Every enemy state implements this interface.
    /// Enter/Exit handle setup and cleanup, Tick runs every frame.
    /// </summary>
    public interface IEnemyState
    {
        void Enter();
        void Tick(float deltaTime);
        void Exit();
    }
}