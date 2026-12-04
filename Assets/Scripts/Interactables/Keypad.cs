using UnityEngine;

public class Keypad : Interactable
{
    private bool doorOpen;
    public GameObject door;
    // this function is where we will design our interaction using code
    protected override void Interact()
    {
        doorOpen = !doorOpen;
        door.GetComponent<Animator>().SetBool("IsOpen", doorOpen);
    }
}
