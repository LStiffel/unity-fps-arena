using UnityEngine;

public class DebugDrawLine : MonoBehaviour
{
    void OnDrawGizmos()
    {
        Debug.DrawLine(transform.position,transform.position + transform.forward * 50);
    }
}
