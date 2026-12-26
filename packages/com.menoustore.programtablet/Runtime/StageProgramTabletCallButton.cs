using UdonSharp;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class StageProgramTabletCallButton : UdonSharpBehaviour
{
    public StageProgramTablet manager;
    public bool openInFront;

    public override void Interact()
    {
        if (!Utilities.IsValid(manager)) return;
        if (openInFront) manager._CallHere();
        else manager._Call();
    }
}
