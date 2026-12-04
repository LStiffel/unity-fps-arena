using UnityEngine;

public abstract class Interactable : MonoBehaviour
{
    //Add or remove an InteractionEvent component to this gameObject.
    public bool useEvents;
    // Message that is displayed when the player is looking at the interactable object
    public string promptMessage;
    public void BaseInteract()
    {
        if (useEvents)
        {
            GetComponent<InteractionEvent>().OnInteract.Invoke();
        }
        Interact();
    }
    protected virtual void Interact()
    {
        // We wont have any code written here
        // This is a template function to be overridden by the child classes
    }
}
