using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// パーティクル省エネスクリプト。
// トリガーColliderにプレイヤーが「誰か1人でも」入っている間だけ
// 登録したParticleSystemを再生し、範囲外では停止してCPU/描画コストを避ける。
//
// 使い方:
//  1. 演出したいエリアに空のGameObjectを作り、Box/Sphere ColliderをIs Trigger=ONで追加
//     （範囲＝そのColliderのSize）
//  2. このスクリプトをそのGameObjectにアタッチ
//  3. Inspectorの Target Particles に対象のParticleSystemをドラッグ（複数まとめて登録可）
//  4. 各ParticleSystem側の Play On Awake はOFFにしておく（起動時は非再生スタートにするため）
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ParticleRangeTrigger : UdonSharpBehaviour
{
    [Tooltip("誰かがこのColliderに入っている間だけ再生するParticleSystem（複数可）")]
    public ParticleSystem[] targetParticles;

    private int playersInside = 0;
    private int[] insideIds = new int[128];
    private Collider area;
    private float nextCheck;

    void Start()
    {
        area = GetComponent<Collider>();
        StopAll();
    }

    void OnDisable()
    {
        playersInside = 0;
        StopAll();
    }

    // Exitイベントが届かないまま居なくなった人（退出・ワープ）を0.5秒ごとに取り除く。
    void Update()
    {
        if (playersInside == 0 || Time.time < nextCheck) return;
        nextCheck = Time.time + 0.5f;
        for (int i = playersInside - 1; i >= 0; i--)
        {
            VRCPlayerApi player = VRCPlayerApi.GetPlayerById(insideIds[i]);
            if (!Utilities.IsValid(player) || IsFar(player)) RemoveAt(i);
        }
    }

    public override void OnPlayerTriggerEnter(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || playersInside >= insideIds.Length || IndexOf(player.playerId) >= 0) return;
        insideIds[playersInside] = player.playerId;
        playersInside++;
        if (playersInside == 1) PlayAll();
    }

    public override void OnPlayerTriggerExit(VRCPlayerApi player)
    {
        if (player != null) RemoveAt(IndexOf(player.playerId));
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (player != null) RemoveAt(IndexOf(player.playerId));
    }

    private int IndexOf(int playerId)
    {
        for (int i = 0; i < playersInside; i++)
            if (insideIds[i] == playerId) return i;
        return -1;
    }

    private void RemoveAt(int index)
    {
        if (index < 0) return;
        playersInside--;
        insideIds[index] = insideIds[playersInside];
        if (playersInside == 0) StopAll();
    }

    // 頭も足も範囲から2m以上離れていれば「外」。胸の高さだけの薄い範囲でも誤って止めないための余裕。
    private bool IsFar(VRCPlayerApi player)
    {
        if (area == null) return false;
        Vector3 feet = player.GetPosition();
        Vector3 head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        return (area.ClosestPoint(feet) - feet).sqrMagnitude > 4f && (area.ClosestPoint(head) - head).sqrMagnitude > 4f;
    }

    void PlayAll()
    {
        if (targetParticles == null) return;
        for (int i = 0; i < targetParticles.Length; i++)
        {
            if (targetParticles[i] != null) targetParticles[i].Play();
        }
    }

    void StopAll()
    {
        if (targetParticles == null) return;
        for (int i = 0; i < targetParticles.Length; i++)
        {
            if (targetParticles[i] != null)
                targetParticles[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }
}
