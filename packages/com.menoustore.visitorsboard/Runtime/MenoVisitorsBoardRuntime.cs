using System;
using System.Text;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

/// <summary>
/// Meno Visitors Board V1 - Runtime Engine (Manual Sync, Zero-Update / Phase 5 Timestamps)
///
/// 設計方針:
/// - 同期対象は「ユニーク来場者履歴（改行区切り文字列）」「リビジョン」「記録数」「上限到達フラグ」に加え、
///   Phase 5 で「インスタンス開始時刻（UTC Unix秒・サーバー基準秒）」「初回入室オフセット(int秒配列)」「最終退室オフセット(int秒配列)」を整数データで保持。
/// - インスタンス経過時間は同期せず、共通サーバー時刻基準（Networking.GetServerTimeInSeconds）から各クライアントがローカル算出。
/// - 現在在室者一覧・退室済み判定は各クライアントでローカルの VRCPlayerApi.GetPlayers から算出。
/// - 連続入室・連続退室はいずれも既存の debounce + maxWait 集約スケジューラを再利用し、入退室ごとの即時同期連発を防止。
/// - 再入室時は初回入室時刻を絶対に上書きせず保持し、再入室のみによる不要な同期送信を行わない。
/// - 未確定の入退室時刻は TIME_UNKNOWN (-1) として保持し、推測値で埋めない。
/// - 全クライアントが事前確保配列 localObserved* へ観測履歴とサーバー時刻を保持し、
///   Owner 離脱・交代時でも未送信来場者の名前・入退室時刻を新 Owner が復元・補完同期する。
/// - Update() を持たない完全イベント駆動（待機中CPUコスト0）、配列は Start 時に事前確保して再利用（Start後再確保0）。
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class MenoVisitorsBoardRuntime : UdonSharpBehaviour
{
    public const int TIME_UNKNOWN = -1;
    private const long UNIX_EPOCH_TICKS = 621355968000000000L;
    private const double SERVER_TIME_WRAP_SECONDS = 4294967.296;
    private const double SERVER_TIME_HALF_WRAP = 2147483.648;

    [Header("履歴・バッファ設定")]
    [Tooltip("記録するユニーク来場者数の上限（既定: 200、範囲: 16〜200。表示人数とは独立）")]
    [Range(16, 200)] public int maxHistoryEntries = 200;

    [Tooltip("VRCPlayerApi.GetPlayers 用の事前確保バッファサイズ（ワールド最大収容人数以上を推奨）")]
    [Range(16, 160)] public int playerBufferCapacity = 96;

    [Header("同期集約設定（秒）")]
    [Tooltip("新規入退室後に同期をまとめる待機時間（連続入退室を集約）")]
    [Min(0.1f)] public float syncDebounceSeconds = 1.5f;

    [Tooltip("連続入退室が続いても必ず同期を発火する最大待ち時間")]
    [Min(0.5f)] public float syncMaxWaitSeconds = 5.0f;

    [Tooltip("連続した RequestSerialization 間の最小間隔")]
    [Min(0.2f)] public float minSyncIntervalSeconds = 1.0f;

    [Header("同期リトライ設定")]
    [Range(0, 5)] public int maxSerializeRetries = 3;
    [Min(0.5f)] public float serializeRetryDelaySeconds = 1.5f;

    // ---- Synced State (Manual / Minimal + Integer Timestamps) ----
    [UdonSynced] private int sRevision;
    [UdonSynced] private int sTotalRecorded;
    [UdonSynced] private bool sLimitReached;
    [UdonSynced] private string sHistoryPacked = "";
    [UdonSynced] private long sInstanceStartUnix;
    [UdonSynced] private double sInstanceStartServerTime = -1.0;
    [UdonSynced] private int[] sFirstJoinOffsets;
    [UdonSynced] private int[] sLastLeaveOffsets;

    // ---- Pre-allocated Buffers ----
    private bool buffersReady;
    private int historyCapacity;
    private VRCPlayerApi[] playerBuffer;
    private string[] acceptedNames;
    private bool[] acceptedPresent;
    private int[] acceptedFirstJoinOffsets;
    private int[] acceptedLastLeaveOffsets;
    private string[] presentNames;
    private string[] leftNames;
    private string[] localObservedNames;
    private double[] localObservedJoinServerTimes;
    private double[] localObservedLeaveServerTimes;
    private StringBuilder packBuilder;

    // ---- Authoritative Local Latch ----
    private bool historyInitialized;
    private int acceptedRevision;
    private int acceptedCount;
    private bool acceptedLimitReached;
    private string acceptedPacked = "";
    private bool packedStringDirty;
    private int parsedPackedLength;
    private long acceptedStartUnix;
    private double acceptedStartServerTime = -1.0;
    private bool hasUncommittedChanges;

    // ---- Local Observed History (All Clients, Zero Post-Start Alloc) ----
    private int localObservedCount;
    private bool localObservedOverflowed;

    // ---- Local Computed View State (Decoupled from Recording, Materialized On-Demand) ----
    private int presentCount;
    private int leftCount;
    private int dataVersion;
    private bool viewListsDirty;
    private int pendingExcludePlayerId = -1;
    private int pendingExcludeFrame = -1;

    // ---- Coalesced Sync Scheduler & Retry State ----
    private bool syncPending;
    private bool syncTimerScheduled;
    private float firstDirtyTime = -1f;
    private float desiredSyncTime;
    private float lastSyncSentTime = -999f;
    private bool retryPending;
    private bool retryTimerScheduled;
    private int retryCount;
    private float desiredRetryTime;
    private bool seedCheckScheduled;

    // ---- Diagnostics / Test Seams (Read-Only Telemetry) ----
    private int diagSyncRequestCount;
    private int diagArrayAllocationCount;
    private int diagDeserializationCount;
    private int diagOverflowAttemptCount;
    private int diagRejectedSnapshotCount;
    private int diagSerializeFailureCount;
    private int diagRetryAttemptCount;
    private int diagRetryExhaustedCount;
    private int diagLocalRecoveredCount;
    private int diagViewRebuildCount;
    private int diagPlayerScanCount;
    private int diagNameCompareCount;
    private int diagPackedBuildCount;
    private bool testClockEnabled;
    private float testClockSeconds;
    private long testUtcUnixBase = 1764079200L; // 2025-11-25 14:00:00 UTC (23:00:00 JST)
    private double testServerTimeBase = 1000.0;

    private float Now()
    {
        return testClockEnabled ? testClockSeconds : Time.time;
    }

    private long CurrentUtcUnixSeconds()
    {
        if (testClockEnabled)
            return testUtcUnixBase + (long)Mathf.FloorToInt(testClockSeconds);
        return (DateTime.UtcNow.Ticks - UNIX_EPOCH_TICKS) / 10000000L;
    }

    private double CurrentServerTimeSeconds()
    {
        if (testClockEnabled)
            return testServerTimeBase + (double)testClockSeconds;
        return Networking.GetServerTimeInSeconds();
    }

    private double ServerTimeDeltaSeconds(double startServerTime, double targetServerTime)
    {
        if (startServerTime < 0.0 || targetServerTime < 0.0) return -1.0;
        double delta = targetServerTime - startServerTime;
        if (delta < -SERVER_TIME_HALF_WRAP) delta += SERVER_TIME_WRAP_SECONDS;
        else if (delta > SERVER_TIME_HALF_WRAP) delta -= SERVER_TIME_WRAP_SECONDS;
        return delta;
    }

    private int ComputeOffsetFromServerTime(double observedServerTime)
    {
        if (acceptedStartUnix <= 0L || acceptedStartServerTime < 0.0 || observedServerTime < 0.0)
            return TIME_UNKNOWN;
        double delta = ServerTimeDeltaSeconds(acceptedStartServerTime, observedServerTime);
        if (delta < -0.5) return TIME_UNKNOWN;
        if (delta < 0.0) delta = 0.0;
        if (delta > 2147483000.0) return 2147483000;
        return (int)delta;
    }

    private int ComputeCurrentOffsetSeconds()
    {
        return ComputeOffsetFromServerTime(CurrentServerTimeSeconds());
    }

    private void Start()
    {
        EnsureBuffers();
        if (!historyInitialized && sRevision >= 1)
            AdoptSyncedSnapshot();
        RefreshPresentOnly(-1, true);
        MarkViewListsDirty(-1);
        TrySeedOrSyncOwnerCore(true);
    }

    private void EnsureBuffers()
    {
        if (buffersReady) return;
        buffersReady = true;
        historyCapacity = Mathf.Clamp(maxHistoryEntries, 16, 200);
        int playerCap = Mathf.Clamp(playerBufferCapacity, 16, 160);
        playerBuffer = new VRCPlayerApi[playerCap];
        acceptedNames = new string[historyCapacity];
        acceptedPresent = new bool[historyCapacity];
        acceptedFirstJoinOffsets = new int[historyCapacity];
        acceptedLastLeaveOffsets = new int[historyCapacity];
        presentNames = new string[playerCap];
        leftNames = new string[historyCapacity];
        localObservedNames = new string[historyCapacity];
        localObservedJoinServerTimes = new double[historyCapacity];
        localObservedLeaveServerTimes = new double[historyCapacity];
        sFirstJoinOffsets = new int[historyCapacity];
        sLastLeaveOffsets = new int[historyCapacity];
        for (int i = 0; i < historyCapacity; i++)
        {
            acceptedFirstJoinOffsets[i] = TIME_UNKNOWN;
            acceptedLastLeaveOffsets[i] = TIME_UNKNOWN;
            localObservedJoinServerTimes[i] = -1.0;
            localObservedLeaveServerTimes[i] = -1.0;
            sFirstJoinOffsets[i] = TIME_UNKNOWN;
            sLastLeaveOffsets[i] = TIME_UNKNOWN;
        }
        packBuilder = new StringBuilder(historyCapacity * 24);
        diagArrayAllocationCount += 12;
    }

    private void EnsurePlayerCapacity(int required)
    {
        if (required <= playerBuffer.Length) return;
        int newCap = required + 16;
        playerBuffer = new VRCPlayerApi[newCap];
        presentNames = new string[newCap];
        diagArrayAllocationCount += 2;
    }

    private bool IsLocalOwner()
    {
        return Utilities.IsValid(Networking.LocalPlayer) && Networking.IsOwner(gameObject);
    }

    private string SanitizeDisplayName(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        if (raw.IndexOf('\n') >= 0) raw = raw.Replace('\n', ' ');
        if (raw.IndexOf('\r') >= 0) raw = raw.Replace('\r', ' ');
        return raw;
    }

    private uint ComputeNameHash(string s)
    {
        uint h = 2166136261u;
        int len = s.Length;
        for (int i = 0; i < len; i++)
            h = (h ^ (uint)s[i]) * 16777619u;
        return h;
    }

    private int FindAcceptedIndex(string name)
    {
        int len = name.Length;
        for (int i = 0; i < acceptedCount; i++)
        {
            string entry = acceptedNames[i];
            if (entry != null && entry.Length == len)
            {
                diagNameCompareCount++;
                if (entry == name) return i;
            }
        }
        return -1;
    }

    private bool ContainsAcceptedName(string name)
    {
        return FindAcceptedIndex(name) >= 0;
    }

    private int FindPresentIndexWithHint(string name, int hint)
    {
        if (presentCount <= 0) return -1;
        int len = name.Length;
        int start = hint >= 0 && hint < presentCount ? hint : 0;
        for (int step = 0; step < presentCount; step++)
        {
            int idx = start + step;
            if (idx >= presentCount) idx -= presentCount;
            string pName = presentNames[idx];
            if (pName != null && pName.Length == len)
            {
                diagNameCompareCount++;
                if (pName == name) return idx;
            }
        }
        return -1;
    }

    private int FindLocalObservedIndex(string name)
    {
        int len = name.Length;
        for (int i = 0; i < localObservedCount; i++)
        {
            string obs = localObservedNames[i];
            if (obs != null && obs.Length == len)
            {
                diagNameCompareCount++;
                if (obs == name) return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// 全クライアント共通で観測した来場者名および実観測サーバー時刻を事前確保配列へ記録する（ヒープ確保ゼロ）。
    /// 未確定イベント（Start時の既存在室者発見など）は serverTime = -1.0 を渡し、推測で記録しない。
    /// </summary>
    private void RecordLocalObserved(string rawName, double joinServerTime, double leaveServerTime)
    {
        string clean = SanitizeDisplayName(rawName);
        if (string.IsNullOrEmpty(clean)) return;
        RecordLocalObservedClean(clean, joinServerTime, leaveServerTime);
    }

    private void RecordLocalObservedClean(string clean, double joinServerTime, double leaveServerTime)
    {
        int idx = FindLocalObservedIndex(clean);
        if (idx < 0)
        {
            if (localObservedCount >= historyCapacity)
            {
                localObservedOverflowed = true;
                return;
            }
            idx = localObservedCount;
            localObservedNames[idx] = clean;
            localObservedJoinServerTimes[idx] = -1.0;
            localObservedLeaveServerTimes[idx] = -1.0;
            localObservedCount++;
        }

        // 初回入室時刻は最初の実観測のみ記録し、再入室では上書きしない
        if (joinServerTime >= 0.0 && localObservedJoinServerTimes[idx] < 0.0)
            localObservedJoinServerTimes[idx] = joinServerTime;

        // 最終退室時刻は最新の退室観測で更新する
        if (leaveServerTime >= 0.0)
            localObservedLeaveServerTimes[idx] = leaveServerTime;
    }

    private void EnsureInstanceStartAnchored()
    {
        if (acceptedStartUnix > 0L && acceptedStartServerTime >= 0.0) return;
        acceptedStartUnix = CurrentUtcUnixSeconds();
        acceptedStartServerTime = CurrentServerTimeSeconds();
    }

    private void EnsureAcceptedPackedString()
    {
        if (!packedStringDirty) return;
        acceptedPacked = packBuilder.ToString();
        parsedPackedLength = acceptedPacked.Length;
        packedStringDirty = false;
        diagPackedBuildCount++;
    }

    /// <summary>
    /// 承認済み履歴へ新規来場者を追加する（重複時は追加せず初回入室時刻を保持）。
    /// joinOffsetSec は未確定なら TIME_UNKNOWN (-1) をそのまま格納し、推測しない。
    /// </summary>
    private bool RecordVisitorName(string rawName, int joinOffsetSec)
    {
        string clean = SanitizeDisplayName(rawName);
        if (string.IsNullOrEmpty(clean)) return false;
        return RecordVisitorNameClean(clean, joinOffsetSec);
    }

    private bool RecordVisitorNameClean(string clean, int joinOffsetSec)
    {
        int existingIdx = FindAcceptedIndex(clean);
        if (existingIdx >= 0)
        {
            // 既に登録済み：初回入室時刻が未確定(-1)で今回確定値が得られた場合のみ補完（既確定値は絶対保持）
            if (acceptedFirstJoinOffsets[existingIdx] == TIME_UNKNOWN && joinOffsetSec >= 0)
            {
                acceptedFirstJoinOffsets[existingIdx] = joinOffsetSec;
                hasUncommittedChanges = true;
                return true;
            }
            return false;
        }

        if (acceptedCount >= historyCapacity)
        {
            diagOverflowAttemptCount++;
            if (!acceptedLimitReached)
            {
                acceptedLimitReached = true;
                hasUncommittedChanges = true;
                return true;
            }
            return false;
        }

        acceptedNames[acceptedCount] = clean;
        acceptedFirstJoinOffsets[acceptedCount] = joinOffsetSec >= 0 ? joinOffsetSec : TIME_UNKNOWN;
        acceptedLastLeaveOffsets[acceptedCount] = TIME_UNKNOWN;
        acceptedCount++;
        if (packBuilder.Length > 0) packBuilder.Append('\n');
        packBuilder.Append(clean);
        parsedPackedLength = packBuilder.Length;
        packedStringDirty = true;
        hasUncommittedChanges = true;
        return true;
    }

    /// <summary>
    /// 承認済み来場者の最終退室時刻（オフセット秒）を更新する。
    /// </summary>
    private bool RecordVisitorLeaveOffset(string rawName, int leaveOffsetSec)
    {
        if (leaveOffsetSec < 0) return false;
        string clean = SanitizeDisplayName(rawName);
        if (string.IsNullOrEmpty(clean)) return false;
        return RecordVisitorLeaveOffsetClean(clean, leaveOffsetSec);
    }

    private bool RecordVisitorLeaveOffsetClean(string clean, int leaveOffsetSec)
    {
        if (leaveOffsetSec < 0) return false;
        int idx = FindAcceptedIndex(clean);
        if (idx < 0) return false;

        if (acceptedLastLeaveOffsets[idx] == TIME_UNKNOWN || leaveOffsetSec > acceptedLastLeaveOffsets[idx])
        {
            acceptedLastLeaveOffsets[idx] = leaveOffsetSec;
            hasUncommittedChanges = true;
            return true;
        }
        return false;
    }

    private bool RecordAllPresentPlayers(int defaultJoinOffset)
    {
        bool changed = false;
        for (int i = 0; i < presentCount; i++)
        {
            if (RecordVisitorNameClean(presentNames[i], defaultJoinOffset)) changed = true;
        }
        return changed;
    }

    /// <summary>
    /// ローカル観測履歴（未送信来場者の名前・入室時刻・退室時刻を含む）と現在在室者を accepted 配列へ統合する。
    /// 未確定の時刻は推測せず TIME_UNKNOWN (-1) のまま保持する。
    /// </summary>
    private bool MergeLocalObservedAndPresent(bool countAsRecovery, bool initialSeedAnchor)
    {
        bool changed = false;
        for (int i = 0; i < localObservedCount; i++)
        {
            string obsName = localObservedNames[i];
            int joinOff = ComputeOffsetFromServerTime(localObservedJoinServerTimes[i]);
            if (joinOff == TIME_UNKNOWN && initialSeedAnchor)
                joinOff = 0;

            int prevCount = acceptedCount;
            if (RecordVisitorNameClean(obsName, joinOff))
            {
                changed = true;
                if (countAsRecovery && acceptedCount > prevCount)
                    diagLocalRecoveredCount++;
            }

            int leaveOff = ComputeOffsetFromServerTime(localObservedLeaveServerTimes[i]);
            if (leaveOff >= 0 && RecordVisitorLeaveOffsetClean(obsName, leaveOff))
                changed = true;
        }

        int presentDefaultOffset = initialSeedAnchor ? 0 : TIME_UNKNOWN;
        if (RecordAllPresentPlayers(presentDefaultOffset)) changed = true;

        if (localObservedOverflowed && acceptedCount >= historyCapacity && !acceptedLimitReached)
        {
            acceptedLimitReached = true;
            hasUncommittedChanges = true;
            changed = true;
        }
        return changed;
    }

    private void MarkViewListsDirty(int excludingPlayerId)
    {
        viewListsDirty = true;
        if (excludingPlayerId >= 0)
        {
            pendingExcludePlayerId = excludingPlayerId;
            pendingExcludeFrame = Time.frameCount;
        }
        else if (pendingExcludeFrame != Time.frameCount)
        {
            pendingExcludePlayerId = -1;
            pendingExcludeFrame = -1;
        }
        dataVersion++;
    }

    private void EnsureViewListsFresh()
    {
        if (!viewListsDirty) return;
        int excludeId = pendingExcludeFrame == Time.frameCount ? pendingExcludePlayerId : -1;
        RebuildLocalLists(excludeId, false);
    }

    /// <summary>
    /// 現在在室者リスト（presentNames）のみ事前確保配列上で更新する（配列確保ゼロ・playerBuffer 即時クリア）。
    /// observePresent = true は Start / Owner Seed / Owner 交代時のみ使用し、通常の入退室での重複観測を排除する。
    /// </summary>
    private void RefreshPresentOnly(int excludingPlayerId, bool observePresent)
    {
        EnsureBuffers();
        int count = VRCPlayerApi.GetPlayerCount();
        if (count > 0) EnsurePlayerCapacity(count);

        for (int i = 0; i < count && i < playerBuffer.Length; i++) playerBuffer[i] = null;
        if (count > 0)
        {
            VRCPlayerApi.GetPlayers(playerBuffer);
            diagPlayerScanCount++;
        }

        int newPresent = 0;
        for (int i = 0; i < count && i < playerBuffer.Length; i++)
        {
            VRCPlayerApi p = playerBuffer[i];
            playerBuffer[i] = null;
            if (!Utilities.IsValid(p)) continue;
            if (excludingPlayerId >= 0 && p.playerId == excludingPlayerId) continue;
            string clean = SanitizeDisplayName(p.displayName);
            if (string.IsNullOrEmpty(clean)) continue;
            presentNames[newPresent] = clean;
            newPresent++;
            if (observePresent)
                RecordLocalObservedClean(clean, -1.0, -1.0);
        }
        for (int i = newPresent; i < presentCount && i < presentNames.Length; i++)
            presentNames[i] = null;
        presentCount = newPresent;
    }

    /// <summary>
    /// 現在在室者リストと退室済みリストを事前確保配列上で再構築する（配列確保ゼロ）。
    /// 512bit値型Bloomフィルタ＋移動ヒントカーソルにより退室済みエントリの不要な線形比較を大幅削減する。
    /// </summary>
    private void RebuildLocalLists(int excludingPlayerId, bool observePresent)
    {
        RefreshPresentOnly(excludingPlayerId, observePresent);
        viewListsDirty = false;
        diagViewRebuildCount++;

        int newLeft = 0;
        if (presentCount <= 0)
        {
            for (int i = 0; i < acceptedCount; i++)
            {
                string hName = acceptedNames[i];
                acceptedPresent[i] = false;
                if (!string.IsNullOrEmpty(hName))
                {
                    leftNames[newLeft] = hName;
                    newLeft++;
                }
            }
        }
        else
        {
            // 512-bit value-type Bloom pre-filter (8 local ulongs = 0 heap allocations, 0 false negatives)
            ulong b0 = 0UL, b1 = 0UL, b2 = 0UL, b3 = 0UL, b4 = 0UL, b5 = 0UL, b6 = 0UL, b7 = 0UL;
            for (int i = 0; i < presentCount; i++)
            {
                uint h = ComputeNameHash(presentNames[i]);
                int bit1 = (int)(h & 511u);
                int w1 = bit1 >> 6;
                ulong m1 = 1UL << (bit1 & 63);
                if (w1 == 0) b0 |= m1; else if (w1 == 1) b1 |= m1; else if (w1 == 2) b2 |= m1; else if (w1 == 3) b3 |= m1;
                else if (w1 == 4) b4 |= m1; else if (w1 == 5) b5 |= m1; else if (w1 == 6) b6 |= m1; else b7 |= m1;

                int bit2 = (int)((h >> 9) & 511u);
                int w2 = bit2 >> 6;
                ulong m2 = 1UL << (bit2 & 63);
                if (w2 == 0) b0 |= m2; else if (w2 == 1) b1 |= m2; else if (w2 == 2) b2 |= m2; else if (w2 == 3) b3 |= m2;
                else if (w2 == 4) b4 |= m2; else if (w2 == 5) b5 |= m2; else if (w2 == 6) b6 |= m2; else b7 |= m2;
            }

            int presentHint = 0;
            for (int i = 0; i < acceptedCount; i++)
            {
                string hName = acceptedNames[i];
                if (string.IsNullOrEmpty(hName))
                {
                    acceptedPresent[i] = false;
                    continue;
                }

                uint h = ComputeNameHash(hName);
                int bit1 = (int)(h & 511u);
                int w1 = bit1 >> 6;
                ulong word1 = w1 == 0 ? b0 : w1 == 1 ? b1 : w1 == 2 ? b2 : w1 == 3 ? b3 : w1 == 4 ? b4 : w1 == 5 ? b5 : w1 == 6 ? b6 : b7;
                bool mayExist = (word1 & (1UL << (bit1 & 63))) != 0UL;
                if (mayExist)
                {
                    int bit2 = (int)((h >> 9) & 511u);
                    int w2 = bit2 >> 6;
                    ulong word2 = w2 == 0 ? b0 : w2 == 1 ? b1 : w2 == 2 ? b2 : w2 == 3 ? b3 : w2 == 4 ? b4 : w2 == 5 ? b5 : w2 == 6 ? b6 : b7;
                    mayExist = (word2 & (1UL << (bit2 & 63))) != 0UL;
                }

                bool isPres = false;
                if (mayExist)
                {
                    int foundIdx = FindPresentIndexWithHint(hName, presentHint);
                    if (foundIdx >= 0)
                    {
                        isPres = true;
                        presentHint = foundIdx + 1;
                        if (presentHint >= presentCount) presentHint = 0;
                    }
                }

                acceptedPresent[i] = isPres;
                if (!isPres)
                {
                    leftNames[newLeft] = hName;
                    newLeft++;
                }
            }
        }

        for (int i = newLeft; i < leftCount && i < leftNames.Length; i++)
            leftNames[i] = null;
        leftCount = newLeft;
    }

    private void ScheduleSeedCheck()
    {
        if (!seedCheckScheduled && !testClockEnabled)
        {
            seedCheckScheduled = true;
            SendCustomEventDelayedSeconds(nameof(_CheckInitialOwnerSeed), 0.5f);
        }
    }

    private void ResetRetryState()
    {
        retryPending = false;
        retryTimerScheduled = false;
        retryCount = 0;
        desiredRetryTime = 0f;
    }

    private void CancelOwnerTimersOnLoss()
    {
        syncPending = false;
        syncTimerScheduled = false;
        firstDirtyTime = -1f;
        seedCheckScheduled = false;
        ResetRetryState();
    }

    private void TrySeedOrSyncOwner()
    {
        TrySeedOrSyncOwnerCore(false);
    }

    private void TrySeedOrSyncOwnerCore(bool presentAlreadyRefreshed)
    {
        EnsureBuffers();
        if (!IsLocalOwner()) return;
        if (!Networking.IsNetworkSettled)
        {
            ScheduleSeedCheck();
            return;
        }

        if (sRevision >= 1 && (!historyInitialized || sRevision > acceptedRevision))
            AdoptSyncedSnapshot();

        if (!presentAlreadyRefreshed)
            RefreshPresentOnly(-1, true);
        if (historyInitialized)
            RebuildPackBuilderFromAccepted();

        bool wasInitialized = historyInitialized;
        bool isFirstInstanceSeed = !wasInitialized && acceptedRevision < 1;

        if (isFirstInstanceSeed)
        {
            // プレイヤー未検出の空状態で既存同期履歴を空上書きしない
            if (presentCount == 0 && localObservedCount == 0)
            {
                ScheduleSeedCheck();
                return;
            }
            EnsureInstanceStartAnchored();
        }

        bool changed = MergeLocalObservedAndPresent(wasInitialized, isFirstInstanceSeed);

        if (!historyInitialized)
        {
            if (acceptedCount == 0)
            {
                ScheduleSeedCheck();
                return;
            }
            EnsureInstanceStartAnchored();
            historyInitialized = true;
            if (acceptedRevision < 1)
            {
                CommitAndSendNow();
                MarkViewListsDirty(-1);
                return;
            }
            changed = true;
        }

        WriteLatchToSyncedFields();
        if (changed || hasUncommittedChanges)
        {
            MarkViewListsDirty(-1);
            ScheduleCoalescedSync();
        }
    }

    public void _CheckInitialOwnerSeed()
    {
        seedCheckScheduled = false;
        TrySeedOrSyncOwner();
    }

    private void ScheduleCoalescedSync()
    {
        if (!IsLocalOwner()) return;
        float now = Now();

        if (retryCount >= maxSerializeRetries && !retryPending)
            retryCount = 0;

        syncPending = true;
        if (firstDirtyTime < 0f) firstDirtyTime = now;

        float debounceAt = now + Mathf.Max(0.1f, syncDebounceSeconds);
        float maxWaitAt = firstDirtyTime + Mathf.Max(0.5f, syncMaxWaitSeconds);
        float minIntervalAt = lastSyncSentTime + Mathf.Max(0.2f, minSyncIntervalSeconds);
        desiredSyncTime = Mathf.Max(minIntervalAt, Mathf.Min(debounceAt, maxWaitAt));

        if (retryPending)
        {
            if (desiredRetryTime > desiredSyncTime) desiredSyncTime = desiredRetryTime;
            retryPending = false;
            desiredRetryTime = 0f;
        }

        if (!syncTimerScheduled && !testClockEnabled)
        {
            syncTimerScheduled = true;
            float delay = Mathf.Max(0.05f, desiredSyncTime - now);
            SendCustomEventDelayedSeconds(nameof(_FlushPendingSync), delay);
        }
    }

    public void _FlushPendingSync()
    {
        syncTimerScheduled = false;
        if (!syncPending || !IsLocalOwner()) return;
        float now = Now();
        if (now + 0.01f < desiredSyncTime)
        {
            if (!testClockEnabled)
            {
                syncTimerScheduled = true;
                SendCustomEventDelayedSeconds(nameof(_FlushPendingSync), Mathf.Max(0.05f, desiredSyncTime - now));
            }
            return;
        }
        CommitAndSendNow();
    }

    private void CommitAndSendNow()
    {
        if (!IsLocalOwner()) return;
        syncPending = false;
        retryPending = false;
        desiredRetryTime = 0f;
        firstDirtyTime = -1f;
        lastSyncSentTime = Now();
        hasUncommittedChanges = false;

        if (acceptedRevision < int.MaxValue) acceptedRevision++;
        WriteLatchToSyncedFields();
        diagSyncRequestCount++;
        RequestSerialization();
    }

    private void WriteLatchToSyncedFields()
    {
        EnsureAcceptedPackedString();
        sRevision = acceptedRevision;
        sTotalRecorded = acceptedCount;
        sLimitReached = acceptedLimitReached;
        sHistoryPacked = acceptedPacked;
        sInstanceStartUnix = acceptedStartUnix;
        sInstanceStartServerTime = acceptedStartServerTime;

        if (sFirstJoinOffsets == null || sFirstJoinOffsets.Length != historyCapacity)
        {
            sFirstJoinOffsets = new int[historyCapacity];
            diagArrayAllocationCount++;
        }
        if (sLastLeaveOffsets == null || sLastLeaveOffsets.Length != historyCapacity)
        {
            sLastLeaveOffsets = new int[historyCapacity];
            diagArrayAllocationCount++;
        }
        for (int i = 0; i < historyCapacity; i++)
        {
            sFirstJoinOffsets[i] = i < acceptedCount ? acceptedFirstJoinOffsets[i] : TIME_UNKNOWN;
            sLastLeaveOffsets[i] = i < acceptedCount ? acceptedLastLeaveOffsets[i] : TIME_UNKNOWN;
        }
    }

    private void RebuildPackBuilderFromAccepted()
    {
        packBuilder.Length = 0;
        for (int i = 0; i < acceptedCount; i++)
        {
            if (i > 0) packBuilder.Append('\n');
            packBuilder.Append(acceptedNames[i]);
        }
        acceptedPacked = packBuilder.ToString();
        parsedPackedLength = acceptedPacked.Length;
        packedStringDirty = false;
        diagPackedBuildCount++;
    }

    private bool SegmentEquals(string src, int start, int len, string target)
    {
        if (target == null || target.Length != len) return false;
        for (int i = 0; i < len; i++)
        {
            if (src[start + i] != target[i]) return false;
        }
        return true;
    }

    private bool SegmentsEqual(string src, int startA, int lenA, int startB, int lenB)
    {
        if (lenA != lenB) return false;
        for (int i = 0; i < lenA; i++)
        {
            if (src[startA + i] != src[startB + i]) return false;
        }
        return true;
    }

    private bool ValidatePackedEntries(string incoming, int startPos, int existingCount, int expectedTotal)
    {
        if (incoming.IndexOf('\r') >= 0) return false;
        if (incoming.Length == 0) return expectedTotal == 0;
        if (incoming[0] == '\n' || incoming[incoming.Length - 1] == '\n') return false;

        int parsedCount = existingCount;
        if (startPos < incoming.Length)
        {
            int pos = startPos;
            while (pos < incoming.Length)
            {
                int nl = incoming.IndexOf('\n', pos);
                int end = nl >= 0 ? nl : incoming.Length;
                int len = end - pos;
                if (len <= 0) return false;

                for (int i = 0; i < existingCount; i++)
                {
                    if (SegmentEquals(incoming, pos, len, acceptedNames[i])) return false;
                }

                int scanPos = startPos;
                while (scanPos < pos)
                {
                    int scanNl = incoming.IndexOf('\n', scanPos);
                    int scanEnd = scanNl >= 0 ? scanNl : pos;
                    int scanLen = scanEnd - scanPos;
                    if (SegmentsEqual(incoming, pos, len, scanPos, scanLen)) return false;
                    if (scanNl < 0) break;
                    scanPos = scanNl + 1;
                }

                parsedCount++;
                if (parsedCount > expectedTotal && parsedCount > historyCapacity) return false;

                if (nl < 0) break;
                pos = nl + 1;
            }
        }

        if (expectedTotal <= historyCapacity)
            return parsedCount == expectedTotal;
        return parsedCount == historyCapacity || parsedCount == expectedTotal;
    }

    private bool ValidateTimestampArrays(int expectedEntries)
    {
        if (sInstanceStartUnix < 0L) return false;
        if (sFirstJoinOffsets != null && sFirstJoinOffsets.Length > 0)
        {
            int checkLen = Mathf.Min(expectedEntries, sFirstJoinOffsets.Length);
            for (int i = 0; i < checkLen; i++)
                if (sFirstJoinOffsets[i] < TIME_UNKNOWN) return false;
        }
        if (sLastLeaveOffsets != null && sLastLeaveOffsets.Length > 0)
        {
            int checkLen = Mathf.Min(expectedEntries, sLastLeaveOffsets.Length);
            for (int i = 0; i < checkLen; i++)
                if (sLastLeaveOffsets[i] < TIME_UNKNOWN) return false;
        }
        return true;
    }

    /// <summary>
    /// 受信した同期データを整合性検証のうえ事前確保配列へ原子的に反映する。
    /// 不正・古い・不整合パケットは accepted 状態に一切触れずに破棄する。
    /// </summary>
    private bool AdoptSyncedSnapshot()
    {
        EnsureBuffers();

        if (sRevision < 1 || sTotalRecorded < 1)
        {
            diagRejectedSnapshotCount++;
            return false;
        }
        if (historyInitialized && sRevision < acceptedRevision)
        {
            diagRejectedSnapshotCount++;
            return false;
        }
        if (string.IsNullOrEmpty(sHistoryPacked))
        {
            diagRejectedSnapshotCount++;
            return false;
        }
        if (sTotalRecorded > historyCapacity && !sLimitReached)
        {
            diagRejectedSnapshotCount++;
            return false;
        }

        string incoming = sHistoryPacked;
        if (historyInitialized && sRevision == acceptedRevision && sTotalRecorded < acceptedCount)
        {
            diagRejectedSnapshotCount++;
            return false;
        }

        if (historyInitialized) EnsureAcceptedPackedString();
        bool canIncremental = historyInitialized
            && parsedPackedLength > 0
            && incoming.Length >= parsedPackedLength
            && incoming.StartsWith(acceptedPacked)
            && (incoming.Length == parsedPackedLength || incoming[parsedPackedLength] == '\n');

        int validateStart = canIncremental
            ? (incoming.Length > parsedPackedLength ? parsedPackedLength + 1 : incoming.Length)
            : 0;
        int existingPrefixCount = canIncremental ? acceptedCount : 0;

        // Pass 1: 原子的検証（名前リスト＋時刻配列）
        if (!ValidatePackedEntries(incoming, validateStart, existingPrefixCount, sTotalRecorded))
        {
            diagRejectedSnapshotCount++;
            return false;
        }
        int cappedCount = Mathf.Min(sTotalRecorded, historyCapacity);
        if (!ValidateTimestampArrays(cappedCount))
        {
            diagRejectedSnapshotCount++;
            return false;
        }

        // Pass 2: 検証済みスナップショットの適用（Pass 1 で非空・既存/新規内の一意性を証明済みのため重複線形走査を省略）
        if (!canIncremental)
        {
            for (int i = 0; i < acceptedCount; i++)
            {
                acceptedNames[i] = null;
                acceptedFirstJoinOffsets[i] = TIME_UNKNOWN;
                acceptedLastLeaveOffsets[i] = TIME_UNKNOWN;
            }
            acceptedCount = 0;
            packBuilder.Length = 0;
            parsedPackedLength = 0;
        }

        int pos = canIncremental ? validateStart : 0;
        while (pos < incoming.Length && acceptedCount < historyCapacity)
        {
            int nl = incoming.IndexOf('\n', pos);
            int end = nl >= 0 ? nl : incoming.Length;
            int len = end - pos;
            if (len > 0)
            {
                string entry = incoming.Substring(pos, len);
                acceptedNames[acceptedCount] = entry;
                acceptedFirstJoinOffsets[acceptedCount] = TIME_UNKNOWN;
                acceptedLastLeaveOffsets[acceptedCount] = TIME_UNKNOWN;
                acceptedCount++;
                if (packBuilder.Length > 0) packBuilder.Append('\n');
                packBuilder.Append(entry);
            }
            if (nl < 0) break;
            pos = nl + 1;
        }

        // 時刻アンカーと各来場者の入退室オフセット（整数）を反映
        if (sInstanceStartUnix > 0L && acceptedStartUnix <= 0L)
            acceptedStartUnix = sInstanceStartUnix;
        if (sInstanceStartServerTime >= 0.0 && acceptedStartServerTime < 0.0)
            acceptedStartServerTime = sInstanceStartServerTime;

        for (int i = 0; i < acceptedCount; i++)
        {
            if (sFirstJoinOffsets != null && i < sFirstJoinOffsets.Length)
            {
                int inJoin = sFirstJoinOffsets[i];
                if (inJoin >= 0 && (acceptedFirstJoinOffsets[i] == TIME_UNKNOWN || !canIncremental))
                    acceptedFirstJoinOffsets[i] = inJoin;
            }
            if (sLastLeaveOffsets != null && i < sLastLeaveOffsets.Length)
            {
                int inLeave = sLastLeaveOffsets[i];
                if (inLeave >= 0 && (acceptedLastLeaveOffsets[i] == TIME_UNKNOWN || inLeave > acceptedLastLeaveOffsets[i] || !canIncremental))
                    acceptedLastLeaveOffsets[i] = inLeave;
            }
        }

        acceptedPacked = packBuilder.ToString();
        parsedPackedLength = acceptedPacked.Length;
        packedStringDirty = false;
        diagPackedBuildCount++;
        acceptedLimitReached = sLimitReached || (sTotalRecorded > historyCapacity);
        acceptedRevision = sRevision;
        historyInitialized = true;
        hasUncommittedChanges = false;
        return true;
    }

    // ---- VRChat Lifecycle Callbacks ----

    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        EnsureBuffers();
        double srvNow = CurrentServerTimeSeconds();
        bool valid = Utilities.IsValid(player);
        string cleanName = valid ? SanitizeDisplayName(player.displayName) : "";
        if (!string.IsNullOrEmpty(cleanName))
            RecordLocalObservedClean(cleanName, srvNow, -1.0);
        if (valid && pendingExcludeFrame == Time.frameCount && player.playerId == pendingExcludePlayerId)
            pendingExcludePlayerId = -1;

        if (!IsLocalOwner())
        {
            MarkViewListsDirty(-1);
            return;
        }

        if (!Networking.IsNetworkSettled || !historyInitialized)
        {
            MarkViewListsDirty(-1);
            TrySeedOrSyncOwner();
            return;
        }

        bool changed = false;
        if (!string.IsNullOrEmpty(cleanName))
        {
            int joinOff = ComputeOffsetFromServerTime(srvNow);
            changed = RecordVisitorNameClean(cleanName, joinOff);
        }

        MarkViewListsDirty(-1);
        if (changed)
            ScheduleCoalescedSync();
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        EnsureBuffers();
        double srvNow = CurrentServerTimeSeconds();
        bool valid = Utilities.IsValid(player);
        string cleanName = valid ? SanitizeDisplayName(player.displayName) : "";
        int leavingId = valid ? player.playerId : -1;
        if (!string.IsNullOrEmpty(cleanName))
            RecordLocalObservedClean(cleanName, -1.0, srvNow);

        MarkViewListsDirty(leavingId);

        // 最終退室時刻を既存の集約スケジューラで同期（退室ごとの即時同期連発を避ける）
        if (IsLocalOwner() && historyInitialized && !string.IsNullOrEmpty(cleanName))
        {
            int leaveOff = ComputeOffsetFromServerTime(srvNow);
            if (RecordVisitorLeaveOffsetClean(cleanName, leaveOff))
                ScheduleCoalescedSync();
        }
    }

    public override void OnDeserialization()
    {
        diagDeserializationCount++;
        if (AdoptSyncedSnapshot())
        {
            if (IsLocalOwner())
            {
                if (!Networking.IsNetworkSettled)
                {
                    ScheduleSeedCheck();
                }
                else
                {
                    RefreshPresentOnly(-1, true);
                    if (MergeLocalObservedAndPresent(true, false))
                        ScheduleCoalescedSync();
                }
            }
            MarkViewListsDirty(-1);
        }
    }

    public override void OnPreSerialization()
    {
        if (historyInitialized && IsLocalOwner())
            WriteLatchToSyncedFields();
    }

    public override void OnPostSerialization(SerializationResult result)
    {
        HandlePostSerialization(result.success);
    }

    public void _TestOnPostSerialization(bool success)
    {
        if (!testClockEnabled) return;
        HandlePostSerialization(success);
    }

    private void HandlePostSerialization(bool success)
    {
        EnsureBuffers();
        if (success)
        {
            retryCount = 0;
            retryPending = false;
            desiredRetryTime = 0f;
            if (!syncPending) hasUncommittedChanges = false;
            return;
        }

        diagSerializeFailureCount++;
        if (!IsLocalOwner()) return;

        hasUncommittedChanges = true;

        if (retryCount >= maxSerializeRetries)
        {
            retryPending = false;
            desiredRetryTime = 0f;
            diagRetryExhaustedCount++;
            return;
        }

        retryCount++;
        float now = Now();
        float baseDelay = Mathf.Max(0.5f, serializeRetryDelaySeconds);
        float backoffDelay = baseDelay * retryCount;
        float targetRetryTime = now + backoffDelay;

        if (syncPending)
        {
            retryPending = false;
            desiredRetryTime = 0f;
            if (targetRetryTime > desiredSyncTime) desiredSyncTime = targetRetryTime;
            if (!syncTimerScheduled && !testClockEnabled)
            {
                syncTimerScheduled = true;
                SendCustomEventDelayedSeconds(nameof(_FlushPendingSync), Mathf.Max(0.05f, desiredSyncTime - now));
            }
            return;
        }

        retryPending = true;
        desiredRetryTime = targetRetryTime;
        if (!retryTimerScheduled && !testClockEnabled)
        {
            retryTimerScheduled = true;
            SendCustomEventDelayedSeconds(nameof(_RetrySync), Mathf.Max(0.05f, backoffDelay));
        }
    }

    public void _RetrySync()
    {
        retryTimerScheduled = false;
        if (!retryPending || !historyInitialized || !IsLocalOwner()) return;

        float now = Now();
        if (now + 0.01f < desiredRetryTime)
        {
            if (!testClockEnabled)
            {
                retryTimerScheduled = true;
                SendCustomEventDelayedSeconds(nameof(_RetrySync), Mathf.Max(0.05f, desiredRetryTime - now));
            }
            return;
        }

        retryPending = false;
        desiredRetryTime = 0f;
        diagRetryAttemptCount++;

        if (syncPending)
        {
            CommitAndSendNow();
            return;
        }

        lastSyncSentTime = now;
        hasUncommittedChanges = false;
        WriteLatchToSyncedFields();
        diagSyncRequestCount++;
        RequestSerialization();
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        EnsureBuffers();
        if (!IsLocalOwner())
        {
            CancelOwnerTimersOnLoss();
            return;
        }

        ResetRetryState();

        if (!Networking.IsNetworkSettled)
        {
            MarkViewListsDirty(-1);
            ScheduleSeedCheck();
            return;
        }

        if (sRevision >= 1 && (!historyInitialized || sRevision > acceptedRevision))
            AdoptSyncedSnapshot();

        if (historyInitialized)
        {
            RebuildPackBuilderFromAccepted();
            RefreshPresentOnly(-1, true);
            bool recovered = MergeLocalObservedAndPresent(true, false);
            WriteLatchToSyncedFields();
            MarkViewListsDirty(-1);
            if (recovered || hasUncommittedChanges)
                ScheduleCoalescedSync();
            return;
        }

        TrySeedOrSyncOwner();
    }

    // ---- Read-Only Public API (UI / 外部連携向け・文字列確保なし) ----

    public int _GetDataVersion() { return dataVersion; }
    public bool _IsSynced() { return historyInitialized; }
    public bool _IsLimitReached() { return acceptedLimitReached; }
    public int _GetMaxHistoryEntries() { return buffersReady ? historyCapacity : Mathf.Clamp(maxHistoryEntries, 16, 200); }
    public int _GetTotalRecorded() { return acceptedCount; }
    public int _GetPresentCount() { EnsureViewListsFresh(); return presentCount; }
    public int _GetLeftCount() { EnsureViewListsFresh(); return leftCount; }
    public int _GetHistoryCount() { return acceptedCount; }
    public int _GetSyncRevision() { return acceptedRevision; }
    public bool _IsSyncPending() { return syncPending; }
    public bool _IsRetryPending() { return retryPending; }
    public int _GetRetryCount() { return retryCount; }
    public float _GetDesiredSyncTime() { return desiredSyncTime; }
    public float _GetDesiredRetryTime() { return desiredRetryTime; }
    public int _GetLocalObservedCount() { return localObservedCount; }

    // ---- Phase 5 Time APIs (Integer / Server-Time Referenced) ----
    public long _GetInstanceStartUnix() { return acceptedStartUnix; }

    public int _GetInstanceElapsedSeconds()
    {
        if (acceptedStartUnix <= 0L || acceptedStartServerTime < 0.0) return TIME_UNKNOWN;
        return ComputeCurrentOffsetSeconds();
    }

    public int _GetHistoryFirstJoinOffset(int index)
    {
        return acceptedFirstJoinOffsets != null && index >= 0 && index < acceptedCount ? acceptedFirstJoinOffsets[index] : TIME_UNKNOWN;
    }

    public int _GetHistoryLastLeaveOffset(int index)
    {
        return acceptedLastLeaveOffsets != null && index >= 0 && index < acceptedCount ? acceptedLastLeaveOffsets[index] : TIME_UNKNOWN;
    }

    public long _GetHistoryFirstJoinUnix(int index)
    {
        if (acceptedStartUnix <= 0L) return 0L;
        int off = _GetHistoryFirstJoinOffset(index);
        return off >= 0 ? acceptedStartUnix + (long)off : 0L;
    }

    public long _GetHistoryLastLeaveUnix(int index)
    {
        if (acceptedStartUnix <= 0L) return 0L;
        int off = _GetHistoryLastLeaveOffset(index);
        return off >= 0 ? acceptedStartUnix + (long)off : 0L;
    }

    public string _GetPresentName(int index)
    {
        EnsureViewListsFresh();
        return presentNames != null && index >= 0 && index < presentCount ? presentNames[index] : "";
    }

    public string _GetLeftName(int index)
    {
        EnsureViewListsFresh();
        return leftNames != null && index >= 0 && index < leftCount ? leftNames[index] : "";
    }

    public string _GetHistoryName(int index)
    {
        return acceptedNames != null && index >= 0 && index < acceptedCount ? acceptedNames[index] : "";
    }

    public bool _IsHistoryPresent(int index)
    {
        EnsureViewListsFresh();
        return acceptedPresent != null && index >= 0 && index < acceptedCount && acceptedPresent[index];
    }

    public string _GetLocalObservedName(int index)
    {
        return localObservedNames != null && index >= 0 && index < localObservedCount ? localObservedNames[index] : "";
    }

    /// <summary>
    /// 現在の同期変数の推定ペイロードサイズ（バイト概算: UTF-8文字列＋プリミティブ＋整数時刻配列）。
    /// </summary>
    public int _EstimateSyncedPayloadBytes()
    {
        int strBytes = string.IsNullOrEmpty(sHistoryPacked) ? 0 : Encoding.UTF8.GetByteCount(sHistoryPacked);
        int joinArrBytes = sFirstJoinOffsets != null ? (4 + sFirstJoinOffsets.Length * 4) : 4;
        int leaveArrBytes = sLastLeaveOffsets != null ? (4 + sLastLeaveOffsets.Length * 4) : 4;
        // Phase 3 baseline: sRevision(4) + sTotalRecorded(4) + sLimitReached(1) + string len(2) + strBytes
        // Phase 5 added: sInstanceStartUnix(8) + sInstanceStartServerTime(8) + joinArrBytes + leaveArrBytes
        return 11 + strBytes + 16 + joinArrBytes + leaveArrBytes;
    }

    // ---- Diagnostics / Isolated Verification Accessors ----
    public int _GetDiagSyncRequestCount() { return diagSyncRequestCount; }
    public int _GetDiagArrayAllocationCount() { return diagArrayAllocationCount; }
    public int _GetDiagDeserializationCount() { return diagDeserializationCount; }
    public int _GetDiagOverflowAttemptCount() { return diagOverflowAttemptCount; }
    public int _GetDiagRejectedSnapshotCount() { return diagRejectedSnapshotCount; }
    public int _GetDiagSerializeFailureCount() { return diagSerializeFailureCount; }
    public int _GetDiagRetryAttemptCount() { return diagRetryAttemptCount; }
    public int _GetDiagRetryExhaustedCount() { return diagRetryExhaustedCount; }
    public int _GetDiagLocalRecoveredCount() { return diagLocalRecoveredCount; }
    public int _GetDiagViewRebuildCount() { return diagViewRebuildCount; }
    public int _GetDiagPlayerScanCount() { return diagPlayerScanCount; }
    public int _GetDiagNameCompareCount() { return diagNameCompareCount; }
    public int _GetDiagPackedBuildCount() { return diagPackedBuildCount; }
}
