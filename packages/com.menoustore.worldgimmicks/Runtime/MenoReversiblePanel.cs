using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// 持って裏返せる両面パネル。各自のローカルで動き、同期しない。
// 手放した位置・向き・表裏はそのまま残り、「戻す」ボタンが _ReturnHome を送った時だけ初期状態へ戻る。
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MenoReversiblePanel : UdonSharpBehaviour
{
    [Tooltip("裏返す見た目。180度回して表と裏を切り替える。")]
    public Transform visual;

    private VRC_Pickup pickup;
    private Vector3 homePosition;
    private Quaternion homeRotation;

    void Start()
    {
        pickup = (VRC_Pickup)GetComponent(typeof(VRC_Pickup));
        homePosition = transform.position;
        homeRotation = transform.rotation;
    }

    public override void OnPickupUseDown()
    {
        visual.localRotation *= Quaternion.Euler(0f, 180f, 0f);
    }

    public void _ReturnHome()
    {
        if (pickup.IsHeld) pickup.Drop();
        transform.SetPositionAndRotation(homePosition, homeRotation);
        visual.localRotation = Quaternion.identity;
    }
}
