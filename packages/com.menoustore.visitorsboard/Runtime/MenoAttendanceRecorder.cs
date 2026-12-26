using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Concurrent-attendance recorder, separate from MenoVisitorsBoard so its first-join /
// last-leave history stays untouched. The owner measures the real player count a few
// seconds after joins/leaves and appends a point only when the count changes.
// Point = offsetSeconds(20 bit) << 11 | people(8 bit) << 3 | flags(3 bit).
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class MenoAttendanceRecorder : UdonSharpBehaviour
{
    public const int FLAG_START = 1;
    public const int FLAG_OWNER_CHANGE = 2;
    private const long UNIX_EPOCH_TICKS = 621355968000000000L;

    [Tooltip("記録点の上限（人数が変わったときだけ1点。到達後は記録停止）")]
    [Range(60, 1200)] public int maxPoints = 600;
    [Tooltip("入退室から人数を実測するまでの待ち（秒）。この間の出入りは1点にまとまる")]
    [Range(0.5f, 10f)] public float sampleDelaySeconds = 2f;

    [UdonSynced] private long sStartUnix;
    [UdonSynced] private int sStartServerMs;
    [UdonSynced] private int[] sPoints = new int[0];
    [UdonSynced] private int sJoins;
    [UdonSynced] private int sLeaves;
    [UdonSynced] private int sOwnerChanges;
    [UdonSynced] private bool sFull;

    private int version;
    private bool sampleQueued;
    private int pendingFlags;

    private void Start()
    {
        SendCustomEventDelayedSeconds(nameof(_Seed), 3f);
    }

    // Only the owner seeds, and only after the network settles so existing synced
    // history is never overwritten by a fresh start.
    public void _Seed()
    {
        if (!Networking.IsOwner(gameObject) || sStartUnix != 0) return;
        if (!Networking.IsNetworkSettled)
        {
            SendCustomEventDelayedSeconds(nameof(_Seed), 2f);
            return;
        }
        sStartUnix = (DateTime.UtcNow.Ticks - UNIX_EPOCH_TICKS) / 10000000L;
        sStartServerMs = Networking.GetServerTimeInMilliseconds();
        Append(FLAG_START, true);
    }

    public int _OffsetNow()
    {
        int ms = Networking.GetServerTimeInMilliseconds() - sStartServerMs;
        return ms < 0 ? 0 : ms / 1000;
    }

    private bool Append(int flags, bool force)
    {
        int people = Mathf.Clamp(VRCPlayerApi.GetPlayerCount(), 0, 255);
        int n = sPoints.Length;
        if (!force && n > 0 && ((sPoints[n - 1] >> 3) & 255) == people) return false;
        if (n >= maxPoints)
        {
            if (!sFull)
            {
                sFull = true;
                Sync();
            }
            return true;
        }
        int[] next = new int[n + 1];
        Array.Copy(sPoints, next, n);
        next[n] = (Mathf.Min(_OffsetNow(), 0xFFFFF) << 11) | (people << 3) | (flags & 7);
        sPoints = next;
        Sync();
        return true;
    }

    private void Sync()
    {
        version++;
        RequestSerialization();
    }

    private void QueueSample()
    {
        if (sampleQueued) return;
        sampleQueued = true;
        SendCustomEventDelayedSeconds(nameof(_Sample), sampleDelaySeconds);
    }

    public void _Sample()
    {
        sampleQueued = false;
        if (!Networking.IsOwner(gameObject) || sStartUnix == 0) return;
        int flags = pendingFlags;
        pendingFlags = 0;
        if (!Append(flags, flags != 0)) Sync();
    }

    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        if (!Networking.IsOwner(gameObject) || sStartUnix == 0) return;
        sJoins++;
        QueueSample();
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (!Networking.IsOwner(gameObject) || sStartUnix == 0) return;
        sLeaves++;
        QueueSample();
    }

    // Joins/leaves during the hand-over may be missed; the new owner re-measures the
    // count and flags the point so the UI can say so.
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        if (!Networking.IsOwner(gameObject)) return;
        if (sStartUnix == 0)
        {
            SendCustomEventDelayedSeconds(nameof(_Seed), 2f);
            return;
        }
        sOwnerChanges++;
        pendingFlags |= FLAG_OWNER_CHANGE;
        QueueSample();
    }

    public override void OnDeserialization()
    {
        version++;
    }

    public int _Version() { return version; }
    public bool _IsStarted() { return sStartUnix != 0; }
    public long _StartUnix() { return sStartUnix; }
    public int _PointCount() { return sPoints.Length; }
    public int _PointOffset(int i) { return sPoints[i] >> 11; }
    public int _PointPeople(int i) { return (sPoints[i] >> 3) & 255; }
    public int _PointFlags(int i) { return sPoints[i] & 7; }
    public int _Joins() { return sJoins; }
    public int _Leaves() { return sLeaves; }
    public int _OwnerChanges() { return sOwnerChanges; }
    public bool _IsFull() { return sFull; }
}
