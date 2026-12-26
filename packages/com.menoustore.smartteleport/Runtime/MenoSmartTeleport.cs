using System.Text;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace MenoTools.SmartTeleport
{
    /// <summary>
    /// Meno Smart Teleport V0.1（完全ローカル完結・常時Updateなし・独立動作）。
    /// - Interact型 / Trigger型テレポート対応
    /// - Transform による移動先位置・向き指定
    /// - フェードなし / 軽量フェード切替、時間調整
    /// - 連続発動防止（実行中ロック + クールダウン + 自動フェイルセーフ解除）
    /// - 任意の補助設備の移動前準備と移動後段階起動（未設定でも正常動作・元々OFFの設備は不干渉）
    /// - 移動前後のフレーム時間・最大スパイク・復帰時間計測（WorldPerformanceLogger比較可能ログ）
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MenoSmartTeleport : UdonSharpBehaviour
    {
        public const int TRIGGER_INTERACT = 0;
        public const int TRIGGER_TRIGGER = 1;

        public const int FADE_NONE = 0;
        public const int FADE_LIGHTWEIGHT = 1;

        [Header("基本設定")]
        [Tooltip("発動方式（0: Interactクリック型 / 1: Trigger進入型）")]
        public int triggerMode = TRIGGER_INTERACT;

        [Tooltip("計測ログに出力されるルート識別名（例: Entrance_To_Hall）")]
        public string routeLabel = "SmartTeleport";

        [Tooltip("移動先の位置と向きを示す Transform（必須）")]
        public Transform destination;

        [Tooltip("移動時に移動先 Transform の向きへ合わせる")]
        public bool alignOrientation = true;

        [Tooltip("向きを合わせる際に水平（Yawのみ）を維持して傾きを防ぐ")]
        public bool keepUpright = true;

        [Tooltip("テレポート完了後に再発動を禁止する秒数（連続発動防止）")]
        public float cooldownSeconds = 1.0f;

        [Tooltip("異常時に強制復帰する最大ロック秒数（暗転・ロック残留防止）")]
        public float lockTimeoutSeconds = 4.0f;

        [Header("フェード設定")]
        [Tooltip("フェード方式（0: フェードなし / 1: 軽量フェード）")]
        public int fadeMode = FADE_LIGHTWEIGHT;

        [Tooltip("暗転（フェードアウト）にかける秒数")]
        public float fadeOutSeconds = 0.18f;

        [Tooltip("暗転を保持する秒数")]
        public float holdBlackSeconds = 0.06f;

        [Tooltip("暗転保持中のどの時点で移動を実行するか（0.0=暗転直後 / 0.5=暗転保持の中間）")]
        public float holdPreTeleportRatio = 0.0f;

        [Tooltip("明転（フェードイン）にかける秒数")]
        public float fadeInSeconds = 0.22f;

        [Tooltip("フェード中（暗転〜明転完了）にプレイヤー移動をロックする（舞台演出維持用・中断時は必ず解除）")]
        public bool immobilizeDuringFade = false;

        [Tooltip("外部認証ゲート（Adapter等からの _SetExternalAccessAllowed）による許可を必須にする")]
        public bool requireExternalAccess = false;

        [Tooltip("フェードの色（通常は黒）")]
        public Color fadeColor = Color.black;

        [Tooltip("軽量フェード用オーバーレイ（未設定時は安全にフェードなしへフォールバック）")]
        public MenoSmartTeleportFadeOverlay fadeOverlay;

        [Header("補助設備の段階起動（任意・未設定可）")]
        [Tooltip("移動前に一時準備し、移動後に段階起動する任意の補助設備（既存ギミックを無断登録しないこと）")]
        public GameObject[] stagedTargets = new GameObject[0];

        [Tooltip("移動前に登録済みの補助設備を一時OFFにして移動直後のスパイクを抑える")]
        public bool stagedPrepareBeforeTeleport = true;

        [Tooltip("移動完了から最初の補助設備を再起動するまでの待機秒数")]
        public float stagedInitialDelaySeconds = 0.15f;

        [Tooltip("補助設備を1つずつ段階起動する間隔秒数")]
        public float stagedStepIntervalSeconds = 0.12f;

        [Tooltip("移動前に元々OFFだった補助設備は移動後もOFFのまま維持する（安全設計）")]
        public bool stagedRespectInitialInactive = true;

        [Header("フレーム計測・ログ設定")]
        [Tooltip("移動前後のフレーム時間・最大スパイク・復帰時間を計測する")]
        public bool enableTelemetry = true;

        [Tooltip("移動後のフレーム計測を行う秒数")]
        public float postMeasureDurationSeconds = 2.0f;

        [Tooltip("スパイク判定閾値(ms)。WorldPerformanceLogger詳細モード基準(33ms)と統一推奨")]
        public float spikeThresholdMs = 33.0f;

        [Tooltip("安定復帰とみなすフレーム時間閾値(ms)（例: 22.2ms = 約45fps）")]
        public float recoveryThresholdMs = 22.2f;

        [Tooltip("復帰完了と判定するために連続で閾値以下となる必要フレーム数")]
        public int recoveryStableFrames = 5;

        [Tooltip("計測結果を Debug.Log（output_log）へ出力する")]
        public bool emitConsoleLog = true;

        [Header("内部ランナー（自動配線・待機時は完全停止）")]
        [Tooltip("実行中のみ有効化されるフレーム進行ランナー（未設定でも安全に即時移動可）")]
        public MenoSmartTeleportRunner sessionRunner;

        // 実行時状態（同期なし・完全ローカル）
        private bool isBusy;
        private float busySinceClock = -999f;
        private float cooldownUntilClock = -999f;
        private bool externalAccessStateSet;
        private bool externalAccessAllowed = true;
        private bool playerImmobilized;

        // 段階起動用の事前確保バッファ（実行ごとの配列再確保を避ける）
        private GameObject[] preparedTargets;
        private int preparedCount;
        private int activatedCount;

        // 移動前後の座標キャッシュ
        private Vector3 lastFromPos;
        private Vector3 lastToPos;
        private float lastDistanceMeters;

        // 計測結果キャッシュ
        private string lastStatus = "IDLE";
        private string lastFailureReason = "";
        private string lastLogLine = "";
        private float lastPreMs;
        private float lastPreAvgMs;
        private float lastPreMaxMs;
        private int lastPostFrames;
        private float lastPostAvgMs;
        private float lastPostP95Ms;
        private float lastPostMaxMs;
        private int lastSpikeCount;
        private float lastRecoveryMs = -1f;
        private int totalCompletedCount;
        private int totalRejectedCount;
        private int totalFailedCount;

        private StringBuilder logBuilder;

        // Editor SelfCheck 用フック（Inspector非表示・通常実行時は未使用）
        private bool testUseMockClock;
        private float testMockClock;
        private bool testSimulatePlayerValid;
        private Vector3 testSimulatedFromPos;
        private bool testForceTeleportFail;
        private int testTeleportCallCount;
        private Vector3 testLastTeleportPos;
        private Quaternion testLastTeleportRot;

        private void Start()
        {
            ApplyInteractionMode();
            if (requireExternalAccess && !externalAccessStateSet)
            {
                externalAccessAllowed = false;
            }
            if (sessionRunner != null && !isBusy)
            {
                sessionRunner.enabled = false;
            }
        }

        private void OnDisable()
        {
            // 非アクティブ化時に移動ロックが取り残されないよう安全解除
            if (playerImmobilized && (sessionRunner == null || !sessionRunner._IsActive()))
            {
                _SetPlayerImmobilized(false);
            }
        }

        /// <summary>
        /// 外部認証 Adapter 等から利用可否を通知する汎用フック（プロジェクト固有の認証クラスへ非依存）。
        /// 移動途中に false が通知された場合は即座に暗転・移動ロックを安全中断する。
        /// </summary>
        public void _SetExternalAccessAllowed(bool allowed)
        {
            externalAccessStateSet = true;
            externalAccessAllowed = allowed;
            if (requireExternalAccess && !allowed && isBusy)
            {
                _AbortActiveSession("ACCESS_REVOKED");
            }
        }

        public bool _IsExternalAccessAllowed()
        {
            return !requireExternalAccess || externalAccessAllowed;
        }

        public void _AbortActiveSession(string reason)
        {
            string r = string.IsNullOrEmpty(reason) ? "EXTERNAL_ABORT" : reason;
            if (sessionRunner != null && sessionRunner._IsActive())
            {
                sessionRunner._AbortExternal(r);
                return;
            }
            if (isBusy)
            {
                _OnSessionAborted(_GetClock(), r);
            }
            else
            {
                _SetPlayerImmobilized(false);
                if (fadeOverlay != null) fadeOverlay._Release(this);
            }
        }

        public void _SetPlayerImmobilized(bool locked)
        {
            if (locked && !immobilizeDuringFade) return;
            if (playerImmobilized == locked) return;
            playerImmobilized = locked;
            if (testSimulatePlayerValid) return;
            VRCPlayerApi local = Networking.LocalPlayer;
            if (Utilities.IsValid(local))
            {
                local.Immobilize(locked);
            }
        }

        public bool _IsPlayerImmobilized()
        {
            return playerImmobilized;
        }

        private void ApplyInteractionMode()
        {
            DisableInteractive = (triggerMode == TRIGGER_TRIGGER);
        }

        public override void Interact()
        {
            if (triggerMode != TRIGGER_INTERACT) return;
            _TriggerTeleport();
        }

        public override void OnPlayerTriggerEnter(VRCPlayerApi player)
        {
            if (triggerMode != TRIGGER_TRIGGER) return;
            if (player == null || !player.isLocal) return;
            _TriggerTeleport();
        }

        /// <summary>
        /// ローカル専用テレポート起動入口（UIボタンや他ローカルスクリプトから呼び出し可能）。
        /// </summary>
        public void _TriggerTeleport()
        {
            float now = _GetClock();

            // 外部認証ゲートチェック（未認証時は暗転・ロックを一切開始せず拒否）
            if (requireExternalAccess && !externalAccessAllowed)
            {
                totalRejectedCount++;
                lastStatus = "REJECTED_ACCESS_DENIED";
                return;
            }

            // フェイルセーフ：万一ランナー異常などでロックが取り残された場合は自動解除
            if (isBusy)
            {
                float maxLock = Mathf.Max(1.0f, lockTimeoutSeconds) + 2.0f;
                bool runnerStopped = sessionRunner != null && !sessionRunner._IsActive();
                if (runnerStopped || (now - busySinceClock >= maxLock))
                {
                    ForceRecoverLocalState(now, "STALE_LOCK_RECOVERED");
                }
                else
                {
                    totalRejectedCount++;
                    lastStatus = "REJECTED_BUSY";
                    return;
                }
            }

            if (now < cooldownUntilClock)
            {
                totalRejectedCount++;
                lastStatus = "REJECTED_COOLDOWN";
                return;
            }

            // 移動先設定チェック（設定不足時も暗転やロックを残さない）
            if (destination == null)
            {
                totalFailedCount++;
                lastStatus = "FAIL";
                lastFailureReason = "MISSING_DESTINATION";
                EmitResultLog("FAIL", "MISSING_DESTINATION", now, 0f, 0f, 0f, 0, 0f, 0f, 0f, 0, -1f, 0);
                return;
            }

            bool wantFade = (fadeMode == FADE_LIGHTWEIGHT) && (fadeOverlay != null);
            if (wantFade)
            {
                if (!fadeOverlay._TryAcquire(this))
                {
                    totalRejectedCount++;
                    lastStatus = "REJECTED_OVERLAY_BUSY";
                    return;
                }
            }

            isBusy = true;
            busySinceClock = now;
            lastFailureReason = "";
            lastStatus = "RUNNING";

            float triggerFrameMs = Time.unscaledDeltaTime * 1000f;

            if (sessionRunner != null)
            {
                bool started = sessionRunner._BeginSession(this, wantFade ? fadeOverlay : null, wantFade, now, triggerFrameMs);
                if (!started)
                {
                    if (wantFade && fadeOverlay != null) fadeOverlay._Release(this);
                    isBusy = false;
                    totalRejectedCount++;
                    lastStatus = "REJECTED_RUNNER_BUSY";
                }
                return;
            }

            // ランナー未設定時の安全フォールバック（即時実行＋即時復元＋暗転残留なし）
            if (wantFade && fadeOverlay != null)
            {
                fadeOverlay._Release(this);
            }

            if (!_ExecutePreparedTeleport())
            {
                _RestoreAllPreparedStagedTargets();
                _OnSessionAborted(now, lastFailureReason);
                return;
            }

            _RestoreAllPreparedStagedTargets();
            _SetPlayerImmobilized(false);
            _OnSessionCompleted(now, now, triggerFrameMs, triggerFrameMs, triggerFrameMs, 0, 0f, 0f, 0f, 0, -1f);
        }

        public bool _ExecutePreparedTeleport()
        {
            if (requireExternalAccess && !externalAccessAllowed)
            {
                lastFailureReason = "ACCESS_REVOKED";
                return false;
            }

            if (destination == null)
            {
                lastFailureReason = "MISSING_DESTINATION";
                return false;
            }

            if (testForceTeleportFail)
            {
                lastFailureReason = "SIMULATED_TELEPORT_FAILURE";
                return false;
            }

            PrepareStagedTargets();

            Vector3 targetPos = destination.position;
            Quaternion targetRot = keepUpright
                ? Quaternion.Euler(0f, destination.eulerAngles.y, 0f)
                : destination.rotation;
            VRC_SceneDescriptor.SpawnOrientation orient = alignOrientation
                ? VRC_SceneDescriptor.SpawnOrientation.AlignPlayerWithSpawnPoint
                : VRC_SceneDescriptor.SpawnOrientation.Default;

            if (testSimulatePlayerValid)
            {
                lastFromPos = testSimulatedFromPos;
                lastToPos = targetPos;
                lastDistanceMeters = Vector3.Distance(lastFromPos, lastToPos);
                testTeleportCallCount++;
                testLastTeleportPos = targetPos;
                testLastTeleportRot = targetRot;
                return true;
            }

            VRCPlayerApi local = Networking.LocalPlayer;
            if (!Utilities.IsValid(local))
            {
                lastFailureReason = "INVALID_LOCAL_PLAYER";
                return false;
            }

            lastFromPos = local.GetPosition();
            lastToPos = targetPos;
            lastDistanceMeters = Vector3.Distance(lastFromPos, lastToPos);

            local.TeleportTo(targetPos, targetRot, orient, false);
            return true;
        }

        private void PrepareStagedTargets()
        {
            preparedCount = 0;
            activatedCount = 0;
            if (!stagedPrepareBeforeTeleport || stagedTargets == null || stagedTargets.Length == 0)
            {
                return;
            }

            int len = stagedTargets.Length;
            if (preparedTargets == null || preparedTargets.Length < len)
            {
                preparedTargets = new GameObject[len];
            }

            for (int i = 0; i < len; i++)
            {
                GameObject go = stagedTargets[i];
                if (go == null) continue;
                // 安全設計：元々OFFの設備は無断でONにしない
                if (stagedRespectInitialInactive && !go.activeSelf) continue;

                bool duplicate = false;
                for (int j = 0; j < preparedCount; j++)
                {
                    if (preparedTargets[j] == go)
                    {
                        duplicate = true;
                        break;
                    }
                }
                if (duplicate) continue;

                preparedTargets[preparedCount] = go;
                preparedCount++;
                if (go.activeSelf)
                {
                    go.SetActive(false);
                }
            }
        }

        public int _GetPreparedStagedCount()
        {
            return preparedCount;
        }

        public bool _ActivateNextStagedTarget(int index)
        {
            if (preparedTargets == null || index < 0 || index >= preparedCount)
            {
                return false;
            }
            GameObject go = preparedTargets[index];
            if (go != null && !go.activeSelf)
            {
                go.SetActive(true);
            }
            activatedCount = index + 1;
            return (index + 1) < preparedCount;
        }

        public void _RestoreAllPreparedStagedTargets()
        {
            if (preparedTargets == null || preparedCount <= 0) return;
            for (int i = 0; i < preparedCount; i++)
            {
                GameObject go = preparedTargets[i];
                if (go != null && !go.activeSelf)
                {
                    go.SetActive(true);
                }
                preparedTargets[i] = null;
            }
            activatedCount = preparedCount;
            preparedCount = 0;
        }

        public void _OnSessionCompleted(
            float nowClock,
            float fadeFinishedClock,
            float preMs,
            float preAvgMs,
            float preMaxMs,
            int postFrames,
            float postAvgMs,
            float postP95Ms,
            float postMaxMs,
            int spikes,
            float recoveryMs)
        {
            int stagedActivated = activatedCount;
            _SetPlayerImmobilized(false);
            isBusy = false;
            cooldownUntilClock = fadeFinishedClock + Mathf.Max(0f, cooldownSeconds);
            totalCompletedCount++;
            lastStatus = "OK";
            lastFailureReason = "";

            lastPreMs = preMs;
            lastPreAvgMs = preAvgMs;
            lastPreMaxMs = preMaxMs;
            lastPostFrames = postFrames;
            lastPostAvgMs = postAvgMs;
            lastPostP95Ms = postP95Ms;
            lastPostMaxMs = postMaxMs;
            lastSpikeCount = spikes;
            lastRecoveryMs = recoveryMs;

            if (enableTelemetry)
            {
                EmitResultLog(
                    "OK",
                    "NONE",
                    nowClock,
                    preMs,
                    preAvgMs,
                    preMaxMs,
                    postFrames,
                    postAvgMs,
                    postP95Ms,
                    postMaxMs,
                    spikes,
                    recoveryMs,
                    stagedActivated);
            }
        }

        public void _OnSessionAborted(float nowClock, string reason)
        {
            _SetPlayerImmobilized(false);
            if (fadeOverlay != null) fadeOverlay._Release(this);
            _RestoreAllPreparedStagedTargets();

            isBusy = false;
            // 失敗時はプレイヤーを長時間閉じ込めないよう短い再試行待機に留める
            cooldownUntilClock = nowClock + Mathf.Min(0.25f, Mathf.Max(0f, cooldownSeconds));
            totalFailedCount++;
            lastStatus = "FAIL";
            lastFailureReason = string.IsNullOrEmpty(reason) ? "UNKNOWN" : reason;

            EmitResultLog("FAIL", lastFailureReason, nowClock, 0f, 0f, 0f, 0, 0f, 0f, 0f, 0, -1f, 0);
        }

        private void ForceRecoverLocalState(float nowClock, string reason)
        {
            _SetPlayerImmobilized(false);
            if (fadeOverlay != null) fadeOverlay._Release(this);
            _RestoreAllPreparedStagedTargets();
            isBusy = false;
            cooldownUntilClock = nowClock;
            lastStatus = "RECOVERED";
            lastFailureReason = reason;
        }

        private void EmitResultLog(
            string status,
            string reason,
            float nowClock,
            float preMs,
            float preAvgMs,
            float preMaxMs,
            int postFrames,
            float postAvgMs,
            float postP95Ms,
            float postMaxMs,
            int spikes,
            float recoveryMs,
            int stagedCount)
        {
            if (logBuilder == null) logBuilder = new StringBuilder(320);
            logBuilder.Length = 0;

            string trigName = triggerMode == TRIGGER_TRIGGER ? "Trigger" : "Interact";
            string modeName = (fadeMode == FADE_LIGHTWEIGHT && fadeOverlay != null)
                ? (stagedCount > 0 ? "FADE_STAGED" : "FADE")
                : (stagedCount > 0 ? "INSTANT_STAGED" : "INSTANT");

            logBuilder.Append("[MENO_ST] type=TELEPORT_RESULT");
            logBuilder.Append(" status=").Append(status);
            if (status != "OK")
            {
                logBuilder.Append(" reason=").Append(SanitizeToken(reason));
            }
            logBuilder.Append(" route=").Append(SanitizeToken(routeLabel));
            logBuilder.Append(" trigger=").Append(trigName);
            logBuilder.Append(" mode=").Append(modeName);
            logBuilder.Append(" staged=").Append(stagedCount);
            logBuilder.Append(" elapsed=").Append(nowClock.ToString("F2"));
            logBuilder.Append(" preMs=").Append(preMs.ToString("F2"));
            logBuilder.Append(" preAvgMs=").Append(preAvgMs.ToString("F2"));
            logBuilder.Append(" preMaxMs=").Append(preMaxMs.ToString("F2"));
            logBuilder.Append(" postFrames=").Append(postFrames);
            logBuilder.Append(" postAvgMs=").Append(postAvgMs.ToString("F2"));
            logBuilder.Append(" postP95Ms=").Append(postP95Ms.ToString("F2"));
            logBuilder.Append(" postMaxMs=").Append(postMaxMs.ToString("F2"));
            logBuilder.Append(" spikes=").Append(spikes);
            logBuilder.Append(" spikeThrMs=").Append(Mathf.Max(10f, spikeThresholdMs).ToString("F1"));
            logBuilder.Append(" recoveryMs=").Append(recoveryMs.ToString("F2"));
            logBuilder.Append(" recThrMs=").Append(Mathf.Max(5f, recoveryThresholdMs).ToString("F1"));
            logBuilder.Append(" fadeOutSec=").Append((fadeMode == FADE_LIGHTWEIGHT ? fadeOutSeconds : 0f).ToString("F2"));
            logBuilder.Append(" holdSec=").Append((fadeMode == FADE_LIGHTWEIGHT ? holdBlackSeconds : 0f).ToString("F2"));
            logBuilder.Append(" fadeInSec=").Append((fadeMode == FADE_LIGHTWEIGHT ? fadeInSeconds : 0f).ToString("F2"));
            logBuilder.Append(" distM=").Append(lastDistanceMeters.ToString("F2"));
            logBuilder.Append(" from="); AppendVec3(logBuilder, lastFromPos);
            logBuilder.Append(" to="); AppendVec3(logBuilder, lastToPos);

            lastLogLine = logBuilder.ToString();
            if (emitConsoleLog)
            {
                Debug.Log(lastLogLine);
            }
        }

        private string SanitizeToken(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "none";
            return raw.Replace(" ", "_").Replace("\r", "").Replace("\n", "");
        }

        private void AppendVec3(StringBuilder sb, Vector3 v)
        {
            sb.Append(v.x.ToString("F2")).Append(',')
              .Append(v.y.ToString("F2")).Append(',')
              .Append(v.z.ToString("F2"));
        }

        public float _GetClock()
        {
            return testUseMockClock ? testMockClock : Time.unscaledTime;
        }

        // 診断・SelfCheck用ゲッター
        public bool _IsBusy() { return isBusy; }
        public float _GetCooldownRemaining() { return Mathf.Max(0f, cooldownUntilClock - _GetClock()); }
        public string _GetLastStatus() { return lastStatus; }
        public string _GetLastFailureReason() { return lastFailureReason; }
        public string _GetLastLogLine() { return lastLogLine; }
        public float _GetLastPreMs() { return lastPreMs; }
        public float _GetLastPreAvgMs() { return lastPreAvgMs; }
        public float _GetLastPreMaxMs() { return lastPreMaxMs; }
        public int _GetLastPostFrames() { return lastPostFrames; }
        public float _GetLastPostAvgMs() { return lastPostAvgMs; }
        public float _GetLastPostP95Ms() { return lastPostP95Ms; }
        public float _GetLastPostMaxMs() { return lastPostMaxMs; }
        public int _GetLastSpikeCount() { return lastSpikeCount; }
        public float _GetLastRecoveryMs() { return lastRecoveryMs; }
        public int _GetTotalCompletedCount() { return totalCompletedCount; }
        public int _GetTotalRejectedCount() { return totalRejectedCount; }
        public int _GetTotalFailedCount() { return totalFailedCount; }
    }
}
