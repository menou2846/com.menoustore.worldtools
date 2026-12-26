// 声の届く範囲と大きさを、指定した範囲にいる人どうしだけ変える。他のマイクや音響ツールは不要。
//   Areas: 同じ Box の中にいる人どうしに Gain / Far / Near を使う。Box は複数置ける。別々の Box の人どうしには使わない。
//   Speaker Area → Listener Area: 話し手側の Box の声を、聞き手側の Box にいる人へ届ける（控室モニター。空なら無効）。
// 声の設定は聞く側の端末で変える。ON/OFF・大きさ・距離だけを同期し、途中から来た人にも同じ状態が届く。
// 範囲から出た時・OFF・無効化で、変える前の値へ戻す。
// 他のツールが同じ人の声を変えたら、その人が範囲を出るまで手を出さない。距離 0（ミュート）の人には最初から触らない。
// ワールドに 1 つだけ置く。2 つ以上置くと、変える前の値を互いに取り違える。
using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class MenoVoiceZone : UdonSharpBehaviour
{
    // ponytail: 固定長。VRChat の 1 インスタンスの上限(80人+)より大きい。上限が増えたらここを増やす
    private const int Max = 128;
    private const float FarMin = 1f;
    private const float FarMax = 200f;

    [Header("範囲（足元の位置で判定。回転・拡縮も反映）")]
    [Tooltip("同じBoxの中にいる人どうしの声を変える。部屋ごとに1つずつ、重ねずに置く")]
    public BoxCollider[] areas;

    [Header("声の設定")]
    [Tooltip("始まった時の状態")]
    public bool defaultEnabled = true;
    [Tooltip("声の大きさ(dB)。VRChatの標準は15")]
    [UdonSynced, Range(0f, 24f)] public float gain = 18f;
    [Tooltip("声が届く距離(m)。VRChatの標準は25。小さくすると内緒話用の部屋になる")]
    [UdonSynced, Range(FarMin, FarMax)] public float far = 50f;
    [Tooltip("この距離(m)までは声が小さくならない。VRChatの標準は0")]
    [Min(0f)] public float near = 0f;
    [Tooltip("パネルの − / ＋ 1回で変わる大きさ(dB)")]
    [Min(0.1f)] public float gainStep = 1f;
    [Tooltip("パネルの − / ＋ 1回で変わる距離(m)")]
    [Min(0.1f)] public float farStep = 5f;

    [Header("控室モニター（どちらかが空なら無効）")]
    [Tooltip("話し手側の範囲（舞台など）")]
    public BoxCollider speakerArea;
    [Tooltip("聞き手側の範囲（控室など）。ここにいる人にだけ、話し手側の声が届く")]
    public BoxCollider listenerArea;
    [Tooltip("聞き手側で聞く時に声が届く距離(m)。2つの範囲の一番遠い所より大きくする")]
    [Min(0f)] public float monitorFar = 125f;
    [Tooltip("聞き手側で聞く時に、声が小さくならない距離(m)")]
    [Min(0f)] public float monitorNear = 70f;

    [Header("表示（空でもよい）")]
    public TMP_Text statusText;
    public TMP_Text gainText;
    public TMP_Text farText;
    public TMP_Text detailText;
    public GameObject onIndicator;
    public GameObject offIndicator;

    [UdonSynced] private bool _on;
    [UdonSynced] private bool _initialized;
    // 持ち主の状態が届くまでは何もしない。途中から来た人が、手動OFFを初期値で上書きしないため
    private bool _received;

    private VRCPlayerApi[] _players = new VRCPlayerApi[Max];
    private bool[] _inArea;
    private int[] _ids = new int[Max];      // 0 = 空き
    private int[] _state = new int[Max];    // 0 = 触っていない, 1 = 変更中, -1 = 他のツールに譲っている
    private int[] _hint = new int[Max];     // GetPlayers の並びはほぼ変わらないので、前回の場所を先に見る
    private float[] _before = new float[Max * 4];   // gain, near, far, lowpass
    private float[] _written = new float[Max * 4];
    private bool _active;
    private float _nextCheck;

    private void Start()
    {
        _InitializeIfOwner(false);
        _Refresh();
    }

    private void Update()
    {
        if (Time.time < _nextCheck) return;
        _nextCheck = Time.time + 0.25f;
        _Apply();
    }

    private void _InitializeIfOwner(bool resend)
    {
        if (!Utilities.IsValid(Networking.LocalPlayer) || !Networking.IsOwner(gameObject)) return;
        bool first = !_initialized;
        if (first) { _on = defaultEnabled; _initialized = true; }
        _received = true;
        if (first || resend) RequestSerialization();
    }

    public override void Interact() { _Toggle(); }

    // パネルのボタンから呼ぶ。先頭の _ は、他の端末からネットワークイベントで呼ばれないようにするため
    public void _Toggle() { if (_TakeControl()) { _on = !_on; _Commit(); } }
    public void _GainUp() { _SetGain(gain + gainStep); }
    public void _GainDown() { _SetGain(gain - gainStep); }
    public void _FarUp() { _SetFar(far + farStep); }
    public void _FarDown() { _SetFar(far - farStep); }
    public bool _IsOn() { return _on && _received; }

    private void _SetGain(float value) { if (_TakeControl()) { gain = Mathf.Clamp(value, 0f, 24f); _Commit(); } }
    private void _SetFar(float value) { if (_TakeControl()) { far = Mathf.Clamp(value, FarMin, FarMax); _Commit(); } }

    private bool _TakeControl()
    {
        if (!Utilities.IsValid(Networking.LocalPlayer)) return false;
        if (!Networking.IsOwner(gameObject))
        {
            if (!_received) return false;
            Networking.SetOwner(Networking.LocalPlayer, gameObject);
            if (!Networking.IsOwner(gameObject)) return false;
        }
        _InitializeIfOwner(false);
        return true;
    }

    private void _Commit()
    {
        RequestSerialization();
        _Refresh();
    }

    public override void OnDeserialization()
    {
        if (_initialized) _received = true;
        _Refresh();
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        _InitializeIfOwner(true);
        _Refresh();
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player)) return;
        int slot = System.Array.IndexOf(_ids, player.playerId);
        if (slot >= 0) { _ids[slot] = 0; _state[slot] = 0; }
    }

    public void _Refresh()
    {
        _UpdatePanel();
        _Apply();
    }

    private bool _InBox(BoxCollider box, Vector3 worldPosition)
    {
        if (box == null || !box.enabled || !box.gameObject.activeInHierarchy) return false;
        Vector3 p = box.transform.InverseTransformPoint(worldPosition) - box.center;
        Vector3 half = box.size * 0.5f;
        return Mathf.Abs(p.x) <= half.x && Mathf.Abs(p.y) <= half.y && Mathf.Abs(p.z) <= half.z;
    }

    private void _Apply()
    {
        if (!enabled || !gameObject.activeInHierarchy) return;
        VRCPlayerApi listener = Networking.LocalPlayer;
        if (!Utilities.IsValid(listener)) return;

        int areaCount = areas == null ? 0 : areas.Length;
        if (_inArea == null || _inArea.Length != areaCount) _inArea = new bool[areaCount];
        bool inside = false;
        bool monitoring = false;
        if (_IsOn())
        {
            Vector3 here = listener.GetPosition();
            for (int a = 0; a < areaCount; a++) { _inArea[a] = _InBox(areas[a], here); if (_inArea[a]) inside = true; }
            monitoring = speakerArea != null && _InBox(listenerArea, here);
        }
        // 自分が範囲の外で、戻す物もなければ、全員を調べない
        if (!inside && !monitoring && !_active) return;

        int count = Mathf.Min(VRCPlayerApi.GetPlayerCount(), Max);
        VRCPlayerApi.GetPlayers(_players);
        _active = false;
        for (int i = 0; i < count; i++)
        {
            VRCPlayerApi p = _players[i];
            if (!Utilities.IsValid(p) || p.isLocal) continue;
            int slot = _Slot(i, p.playerId);
            if (slot < 0) continue;

            bool together = false;
            bool monitor = false;
            if (inside || monitoring)
            {
                Vector3 there = p.GetPosition();
                for (int a = 0; a < areaCount && !together; a++) together = _inArea[a] && _InBox(areas[a], there);
                monitor = !together && monitoring && _InBox(speakerArea, there);
            }
            if (together) _Write(p, slot, near, far);
            else if (monitor) _Write(p, slot, monitorNear, monitorFar);
            else
            {
                if (_state[slot] > 0) _Restore(p, slot * 4);
                _state[slot] = 0;
            }
            if (_state[slot] != 0) _active = true;
        }
    }

    private int _Slot(int index, int id)
    {
        int slot = _hint[index];
        if (_ids[slot] == id) return slot;
        slot = System.Array.IndexOf(_ids, id);
        if (slot < 0)
        {
            slot = System.Array.IndexOf(_ids, 0);
            if (slot < 0) return -1;
            _ids[slot] = id;
            _state[slot] = 0;
        }
        _hint[index] = slot;
        return slot;
    }

    private void _Write(VRCPlayerApi p, int slot, float targetNear, float targetFar)
    {
        if (_state[slot] < 0) return;
        int o = slot * 4;
        bool first = _state[slot] == 0;
        if (first)
        {
            if (p.GetVoiceDistanceFar() <= 0f) return;
            _before[o] = p.GetVoiceGain();
            _before[o + 1] = p.GetVoiceDistanceNear();
            _before[o + 2] = p.GetVoiceDistanceFar();
            _before[o + 3] = p.GetVoiceLowpass() ? 1f : 0f;
        }
        else if (!_StillOurs(p, o))
        {
            _Restore(p, o);
            _state[slot] = -1;
            return;
        }
        targetNear = Mathf.Min(targetNear, targetFar);
        if (first || _Differs(gain, _written[o])) { _written[o] = gain; p.SetVoiceGain(gain); }
        if (first || _Differs(targetNear, _written[o + 1])) { _written[o + 1] = targetNear; p.SetVoiceDistanceNear(targetNear); }
        if (first || _Differs(targetFar, _written[o + 2])) { _written[o + 2] = targetFar; p.SetVoiceDistanceFar(targetFar); }
        if (first) { _written[o + 3] = 0f; p.SetVoiceLowpass(false); }
        _state[slot] = 1;
    }

    private bool _Differs(float a, float b) { return Mathf.Abs(a - b) >= 0.001f; }

    private bool _StillOurs(VRCPlayerApi p, int o)
    {
        return !_Differs(p.GetVoiceGain(), _written[o])
            && !_Differs(p.GetVoiceDistanceNear(), _written[o + 1])
            && !_Differs(p.GetVoiceDistanceFar(), _written[o + 2])
            && p.GetVoiceLowpass() == (_written[o + 3] > 0f);
    }

    // 自分が最後に書いた値のままの項目だけ戻す。他のツールが変えた項目は残す
    private void _Restore(VRCPlayerApi p, int o)
    {
        if (!_Differs(p.GetVoiceGain(), _written[o])) p.SetVoiceGain(_before[o]);
        if (!_Differs(p.GetVoiceDistanceNear(), _written[o + 1])) p.SetVoiceDistanceNear(_before[o + 1]);
        if (!_Differs(p.GetVoiceDistanceFar(), _written[o + 2])) p.SetVoiceDistanceFar(_before[o + 2]);
        if (p.GetVoiceLowpass() == (_written[o + 3] > 0f)) p.SetVoiceLowpass(_before[o + 3] > 0f);
    }

    private void OnDisable()
    {
        for (int i = 0; i < Max; i++)
        {
            if (_state[i] > 0)
            {
                VRCPlayerApi p = VRCPlayerApi.GetPlayerById(_ids[i]);
                if (Utilities.IsValid(p)) _Restore(p, i * 4);
            }
            _state[i] = 0;
        }
        _active = false;
    }

    private void _UpdatePanel()
    {
        bool on = _IsOn();
        if (statusText != null) statusText.text = on ? "ON" : "OFF";
        if (onIndicator != null) onIndicator.SetActive(on);
        if (offIndicator != null) offIndicator.SetActive(!on);
        if (gainText != null) gainText.text = gain.ToString("0.#") + " dB";
        if (farText != null) farText.text = far.ToString("0.#") + " m";
        if (detailText != null)
            detailText.text = (on ? "拡声中：" : "OFF中 ／ ON時：") + "通常 15dB → " + gain.ToString("0.#") + "dB（" + (gain >= 15f ? "+" : "") + (gain - 15f).ToString("0.#") + "）・距離 25m → " + far.ToString("0.#") + "m";
    }

#if !COMPILER_UDONSHARP && UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (areas != null) foreach (BoxCollider b in areas) _Draw(b, Color.cyan, "VOICE AREA  " + far + "m");
        _Draw(speakerArea, Color.yellow, "SPEAKER");
        _Draw(listenerArea, Color.magenta, "LISTENER  " + monitorFar + "m");
    }

    private static void _Draw(BoxCollider b, Color color, string label)
    {
        if (b == null) return;
        Gizmos.color = color;
        Gizmos.matrix = b.transform.localToWorldMatrix;
        Gizmos.DrawWireCube(b.center, b.size);
        Gizmos.matrix = Matrix4x4.identity;
        UnityEditor.Handles.Label(b.transform.TransformPoint(b.center + Vector3.up * b.size.y * 0.5f), label);
    }
#endif
}
