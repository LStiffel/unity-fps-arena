using UnityEngine;

public class PlayerLook : MonoBehaviour
{
    [SerializeField]
    private Camera cam;
    private float xRotation = 0f;
    [SerializeField]
    private float xSensitivity = 15f;
    [SerializeField]
    private float ySensitivity = 15f;

    public void ProcessLook(Vector2 input)
    {
        float mouseX = input.x;
        float mouseY = input.y;
        //calculate the rotation of the camera based on the mouse input
        xRotation -= mouseY * ySensitivity * 0.01f;
        xRotation = Mathf.Clamp(xRotation, -90f, 90f);
        //apply the rotation to the camera
        cam.transform.localRotation = Quaternion.Euler(xRotation, 0f, 0f);
        //rotate the player body based on the mouse input
        transform.Rotate(Vector3.up * mouseX * xSensitivity * 0.01f);
    }

    public Camera GetCamera()
    {
        return cam;
    }
}
