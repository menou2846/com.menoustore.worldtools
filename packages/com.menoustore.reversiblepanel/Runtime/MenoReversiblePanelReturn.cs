using UdonSharp;
using UnityEngine;

// 押した人の画面で、両面パネルを元の位置・表へ戻すボタン。
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MenoReversiblePanelReturn : UdonSharpBehaviour
{
    public MenoReversiblePanel panel;

    public override void Interact()
    {
        if (panel != null) panel._ReturnHome();
    }
}
