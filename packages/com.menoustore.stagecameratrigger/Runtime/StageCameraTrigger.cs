using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// 監視用カメラの省エネスクリプト。
// トリガーColliderにプレイヤーが「誰か1人でも」入っている間だけ
// 対象Cameraを有効化し、RenderTextureへの描画コストを避ける。
//
// 使い方:
//  1. 舞台カメラのRenderTextureを表示するモニター（Screen等）付近に
//     空のGameObjectを作り、Box/Sphere ColliderをIs Trigger=ONで追加
//  2. このスクリプトをそのGameObjectにアタッチ
//  3. Inspectorの Target Camera に対象の舞台カメラをドラッグ
//  4. Camera側の m_Enabled は最初からOFFにしておく（起動時は非表示）
//  5. 同じRenderTextureを使う他のTriggerを rtPeers に登録（localOnly時のみ有効）
//     同じCameraのPeer: どれか1つにローカルプレイヤーがいればON
//     別CameraのPeer: こちらがONになるとき相手のCameraを止める（同じRTへの同時描画を防ぐ）
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class StageCameraTrigger : UdonSharpBehaviour
{
    [Tooltip("誰かがこのColliderに入っている間だけ有効化するカメラ")]
    public Camera targetCamera;

    [Tooltip("照明オペレーター用。ローカルプレイヤーだけに反応する")]
    public bool localOnly;
    public Renderer previewRenderer;

    [Tooltip("同じRenderTextureを使う他のTrigger（localOnly時のみ）")]
    public StageCameraTrigger[] rtPeers;

    private int playersInside = 0;
    private int[] insideIds = new int[128];
    private VRCPlayerApi[] playerBuffer = new VRCPlayerApi[128];
    private bool triggerActive = true;
    private bool peerSuppressed;
    private float disableAt = -1;
    // localOnly only: Master gate (Operator Utility) and whether the local player is inside.
    private bool previewAllowed = true;
    private bool localInside;
    private BoxCollider box;
    private float nextCheck;

    void Start()
    {
        box = GetComponent<BoxCollider>();
        if (targetCamera != null)
        {
            targetCamera.enabled = false;
        }
        if (localOnly && previewRenderer != null) previewRenderer.enabled = false;
    }

    void Update()
    {
        if(!triggerActive)return;
        if(Time.time>=nextCheck){
            nextCheck=Time.time+.5f;
            if(localOnly){
                var local=Networking.LocalPlayer;
                if(!Utilities.IsValid(local)||FarFromBox(local.GetPosition())&&FarFromBox(local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position)){
                    localInside=false;peerSuppressed=false;disableAt=-1;Refresh();
                }else if(!localInside&&!peerSuppressed&&box!=null&&InsideBox(local)){
                    localInside=true;disableAt=-1;Refresh();
                }
            }else ReconcilePlayers();
        }
        if (disableAt < 0 || Time.time < disableAt) return;
        disableAt = -1;
        Refresh();
    }

    // ponytail: feet or head within box+1m counts as inside; only BoxCollider triggers are validated.
    private bool FarFromBox(Vector3 worldPosition)
    {
        if(box==null)return false;
        if(!box.enabled||!box.gameObject.activeInHierarchy)return true;
        return (box.ClosestPoint(worldPosition)-worldPosition).sqrMagnitude>1f;
    }

    // localOnly: this trigger currently asks for its camera (inside, not in the 0.3s exit grace, master gate on).
    public bool _WantsCamera()
    {
        return triggerActive && localOnly && previewAllowed && (localInside || disableAt >= 0);
    }

    // Called by a peer that is about to render into the same RenderTexture with another camera.
    public void _StopForPeer()
    {
        peerSuppressed=true;
        localInside = false;
        disableAt = -1;
        SetLocalPreview(false);
    }

    private void Refresh()
    {
        bool want = triggerActive && previewAllowed && (localInside || disableAt >= 0);
        if (rtPeers != null)
            for (int i = 0; i < rtPeers.Length; i++)
            {
                StageCameraTrigger peer = rtPeers[i];
                if (peer != null && peer != this && peer.targetCamera == targetCamera && peer._WantsCamera()) want = true;
            }
        if (want && rtPeers != null)
            for (int i = 0; i < rtPeers.Length; i++)
            {
                StageCameraTrigger peer = rtPeers[i];
                if (peer != null && peer != this && peer.targetCamera != targetCamera) peer._StopForPeer();
            }
        SetLocalPreview(want);
    }

    private void SetLocalPreview(bool enabled)
    {
        if (targetCamera != null) targetCamera.enabled = enabled;
        if (previewRenderer != null) previewRenderer.enabled = enabled;
    }

    // Master toggle for the localOnly preview. OFF forces Camera/Renderer off at once; ON resumes only if still inside.
    public void SetLocalPreviewEnabled(bool allowed)
    {
        if (!localOnly) return;
        previewAllowed = allowed;
        disableAt = -1;
        Refresh();
    }

    public override void OnPlayerTriggerEnter(VRCPlayerApi player)
    {
        if (localOnly)
        {
            if (!triggerActive || player == null || !player.isLocal) return;
            peerSuppressed=false;
            localInside = true;
            disableAt = -1;
            nextCheck = Time.time + .5f;
            Refresh();
            return;
        }
        if(!triggerActive || !AddInside(player))return;
        if (targetCamera != null && !targetCamera.enabled)
        {
            targetCamera.enabled = true;
        }
    }

    public override void OnPlayerTriggerExit(VRCPlayerApi player)
    {
        if (localOnly)
        {
            if (player == null || !player.isLocal) return;
            localInside = false;
            // Re-entry cancels this deadline, including rapid exit/enter/exit sequences.
            disableAt = Time.time + .3f;
            return;
        }
        if(!RemoveInside(player))return;
        if (playersInside <= 0)
        {
            playersInside = 0;
            if (targetCamera != null)
            {
                targetCamera.enabled = false;
            }
        }
    }
    private bool AddInside(VRCPlayerApi player)
    {
        if(player==null)return false;int id=player.playerId;
        for(int i=0;i<playersInside;i++)if(insideIds[i]==id)return false;
        if(playersInside>=insideIds.Length)return false;insideIds[playersInside++]=id;return true;
    }
    private bool RemoveInside(VRCPlayerApi player)
    {
        if(player==null)return false;for(int i=0;i<playersInside;i++)if(insideIds[i]==player.playerId){
            playersInside--;insideIds[i]=insideIds[playersInside];return true;
        }return false;
    }
    private bool InsideBox(VRCPlayerApi player)
    {
        if(box==null||!box.enabled||!box.gameObject.activeInHierarchy)return false;var feet=player.GetPosition();var head=player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        return (box.ClosestPoint(feet)-feet).sqrMagnitude<0.000001f||(box.ClosestPoint(head)-head).sqrMagnitude<0.000001f;
    }
    private void ReconcilePlayers()
    {
        if(box==null)return;
        for(int i=0;i<playerBuffer.Length;i++)playerBuffer[i]=null;
        VRCPlayerApi.GetPlayers(playerBuffer);
        // すでに中にいる人は、頭も足も範囲から離れた時だけ外す（胸の高さだけの薄い範囲でも止めない）。
        for(int i=playersInside-1;i>=0;i--){
            var known=VRCPlayerApi.GetPlayerById(insideIds[i]);
            if(!Utilities.IsValid(known)||FarFromBox(known.GetPosition())&&FarFromBox(known.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position))insideIds[i]=insideIds[--playersInside];
        }
        for(int i=0;i<playerBuffer.Length;i++)if(Utilities.IsValid(playerBuffer[i])&&InsideBox(playerBuffer[i]))AddInside(playerBuffer[i]);
        if(targetCamera!=null)targetCamera.enabled=playersInside>0;
    }
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if(localOnly){if(player!=null&&player.isLocal){localInside=false;disableAt=-1;Refresh();}return;}
        if(RemoveInside(player)&&playersInside==0&&targetCamera!=null)targetCamera.enabled=false;
    }
    private void OnEnable()
    {
        triggerActive=true;peerSuppressed=false;playersInside=0;localInside=false;disableAt=-1;nextCheck=Time.time+.5f;box=GetComponent<BoxCollider>();
    }
    private void OnDisable()
    {
        triggerActive=false;playersInside=0;localInside=false;disableAt=-1;
        if(localOnly)Refresh();else if(targetCamera!=null)targetCamera.enabled=false;
        if(previewRenderer!=null)previewRenderer.enabled=false;
    }

}
