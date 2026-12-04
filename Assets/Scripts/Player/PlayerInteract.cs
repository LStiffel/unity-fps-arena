using UnityEngine;

public class PlayerInteract : MonoBehaviour
{
    private Camera cam;
    [SerializeField]
    private float distance = 3f;
    [SerializeField]
    private LayerMask mask; 
    private PlayerUI playerUI;
    private InputManager inputManager;
    private Transform camTransform;
    private string currentPrompt;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        cam = GetComponent<PlayerLook>().GetCamera();
        camTransform = cam.transform;
        playerUI = GetComponent<PlayerUI>();
        inputManager = GetComponent<InputManager>();
    }

    // Update is called once per frame
    void Update()
    {
        string prompt = string.Empty;
        // create a ray that starts at the camera's position and points forward
        Ray ray = new Ray(camTransform.position, camTransform.forward);
        RaycastHit hitInfo; // variable to store information about what the ray hits
        if(Physics.Raycast(ray, out hitInfo, distance, mask, QueryTriggerInteraction.Ignore))
        {
            // Do something when the ray hits an object in the specified layer mask
            if(hitInfo.collider.TryGetComponent(out Interactable interactable))
            {
                prompt = interactable.promptMessage;
                if(inputManager.onFoot.Interact.triggered)
                {
                    interactable.BaseInteract();
                }
            }
        }
        SetPrompt(prompt);
    }

    // Setting TMP text rebuilds its mesh and the canvas, so only do it when the prompt actually changes
    private void SetPrompt(string prompt)
    {
        if (prompt == currentPrompt) return;
        currentPrompt = prompt;
        playerUI.UpdateText(prompt);
    }
}
