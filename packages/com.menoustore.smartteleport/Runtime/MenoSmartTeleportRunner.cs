using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace MenoTools.SmartTeleport
{
    /// <summary>
    /// テレポート実行中のみ有効化されるフレーム進行・計測ランナー（完全ローカル）。
    /// 待機時は enabled = false で完全停止し、常時 Update 負荷を発生させない。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MenoSmartTeleportRunner : UdonSharpBehaviour
    {
        private const int PHASE_IDLE = 0;
        private const int PHASE_FADEOUT = 1;
        private const int PHASE_HOLD_PRE = 2;
        private const int PHASE_HOLD_POST = 3;
        private const int PHASE_FADEIN = 4;
        private const int PHASE_POST_MEASURE = 5;

        private const int HIST_BINS = 256;

        private MenoSmartTeleport owner;
        private MenoSmartTeleportFadeOverlay overlay;
        private bool useFade;
        private int phase;

        private float phaseStartClock;
        private float teleportExecClock;
        private float fadeFinishedClock;
        private float holdPreDuration;
        private float holdPostDuration;
        private float watchdogDeadlineClock;
        private float postMeasureEndClock;

        private bool stagedPending;
        private int stagedNextIndex;
        private float stagedNextClock;

        private float preTriggerMs;
        private double preSumMs;
        private int preFrames;
        private float preMaxMs;

        private int[] postHist;
        private int postMinBin;
        private int postMaxBin;
        private double postSumMs;
        private int postFrames;
        private float postMaxMs;
        private int postSpikes;

        private int stableStreak;
        private bool recovered;
        private float recoveryMs;

        private void Start()
        {
            if (phase == PHASE_IDLE)
            {
                enabled = false;
            }
        }

        private void OnDisable()
        {
            // 実行中にオブジェクトやコンポーネントが外部から無効化された場合も暗転・ロックを残さない
            if (phase != PHASE_IDLE && owner != null)
            {
                AbortAndRecover("RUNNER_DISABLED");
            }
        }

        private void Update()
        {
            if (phase == PHASE_IDLE || owner == null)
            {
                enabled = false;
                return;
            }
            StepFrame(owner._GetClock(), Time.unscaledDeltaTime);
        }

        private void EnsureHistogram()
        {
            if (postHist == null || postHist.Length != HIST_BINS)
            {
                postHist = new int[HIST_BINS];
            }
            for (int i = 0; i < HIST_BINS; i++)
            {
                postHist[i] = 0;
            }
            postMinBin = HIST_BINS - 1;
            postMaxBin = 0;
        }

        public bool _BeginSession(
            MenoSmartTeleport requester,
            MenoSmartTeleportFadeOverlay fadeOverlay,
            bool wantFade,
            float nowClock,
            float triggerFrameMs)
        {
            if (requester == null) return false;
            if (phase != PHASE_IDLE && owner != null && owner != requester)
            {
                return false;
            }

            owner = requester;
            overlay = fadeOverlay;
            useFade = wantFade && overlay != null;

            EnsureHistogram();

            preTriggerMs = Mathf.Clamp(triggerFrameMs, 0f, 5000f);
            preSumMs = 0.0;
            preFrames = 0;
            preMaxMs = preTriggerMs;

            postSumMs = 0.0;
            postFrames = 0;
            postMaxMs = 0f;
            postSpikes = 0;
            stableStreak = 0;
            recovered = false;
            recoveryMs = -1f;

            stagedPending = false;
            stagedNextIndex = 0;
            stagedNextClock = nowClock;
            fadeFinishedClock = nowClock;

            float fadeOutDur = useFade ? Mathf.Max(0f, owner.fadeOutSeconds) : 0f;
            float holdDur = useFade ? Mathf.Max(0f, owner.holdBlackSeconds) : 0f;
            float preRatio = Mathf.Clamp01(owner.holdPreTeleportRatio);
            holdPreDuration = holdDur * preRatio;
            holdPostDuration = holdDur - holdPreDuration;
            float fadeInDur = useFade ? Mathf.Max(0f, owner.fadeInSeconds) : 0f;

            float measureDur = owner.enableTelemetry ? Mathf.Max(0f, owner.postMeasureDurationSeconds) : 0f;
            int targetCount = owner.stagedTargets != null ? owner.stagedTargets.Length : 0;
            float stagedDur = targetCount > 0
                ? Mathf.Max(0f, owner.stagedInitialDelaySeconds) + targetCount * Mathf.Max(0.01f, owner.stagedStepIntervalSeconds)
                : 0f;
            float expectedTotal = fadeOutDur + holdDur + Mathf.Max(fadeInDur, Mathf.Max(measureDur, stagedDur));
            float safeTimeout = Mathf.Max(Mathf.Max(1.0f, owner.lockTimeoutSeconds), expectedTotal + 2.0f);
            watchdogDeadlineClock = nowClock + safeTimeout;

            bool hasAnyFadeDuration = useFade && (fadeOutDur > 0.0001f || holdDur > 0.0001f || fadeInDur > 0.0001f);
            if (hasAnyFadeDuration && owner.immobilizeDuringFade)
            {
                owner._SetPlayerImmobilized(true);
            }

            if (useFade && fadeOutDur > 0.0001f)
            {
                phase = PHASE_FADEOUT;
                phaseStartClock = nowClock;
                ApplyFade(0.01f);
                enabled = true;
                return true;
            }

            if (useFade && holdPreDuration > 0.0001f)
            {
                phase = PHASE_HOLD_PRE;
                phaseStartClock = nowClock;
                ApplyFade(1f);
                enabled = true;
                return true;
            }

            // 暗転時間・移動前保持ともに0秒：即時テレポート実行
            if (useFade)
            {
                ApplyFade(1f);
            }

            if (!ExecuteTeleportAndEnterPost(nowClock))
            {
                return true;
            }

            if (phase == PHASE_POST_MEASURE && !stagedPending && !owner.enableTelemetry)
            {
                CompleteSession(nowClock);
                return true;
            }

            enabled = true;
            return true;
        }

        private bool ExecuteTeleportAndEnterPost(float nowClock)
        {
            if (!owner._ExecutePreparedTeleport())
            {
                AbortAndRecover(owner._GetLastFailureReason());
                return false;
            }

            teleportExecClock = nowClock;
            float measureDur = owner.enableTelemetry ? Mathf.Max(0f, owner.postMeasureDurationSeconds) : 0f;
            postMeasureEndClock = nowClock + measureDur;
            InitStagedSchedule(nowClock);

            if (useFade && holdPostDuration > 0.0001f)
            {
                phase = PHASE_HOLD_POST;
                phaseStartClock = nowClock;
                return true;
            }

            if (useFade && owner.fadeInSeconds > 0.0001f)
            {
                phase = PHASE_FADEIN;
                phaseStartClock = nowClock;
                return true;
            }

            ReleaseFadeAndImmobilize(nowClock);
            phase = PHASE_POST_MEASURE;
            phaseStartClock = nowClock;
            return true;
        }

        private void ReleaseFadeAndImmobilize(float nowClock)
        {
            fadeFinishedClock = nowClock;
            if (overlay != null)
            {
                overlay._Release(owner);
            }
            if (owner != null)
            {
                owner._SetPlayerImmobilized(false);
            }
        }

        private void InitStagedSchedule(float nowClock)
        {
            if (owner != null && owner._GetPreparedStagedCount() > 0)
            {
                stagedPending = true;
                stagedNextIndex = 0;
                stagedNextClock = nowClock + Mathf.Max(0f, owner.stagedInitialDelaySeconds);
            }
            else
            {
                stagedPending = false;
                stagedNextIndex = 0;
            }
        }

        public void _AbortExternal(string reason)
        {
            if (phase != PHASE_IDLE)
            {
                AbortAndRecover(string.IsNullOrEmpty(reason) ? "EXTERNAL_ABORT" : reason);
            }
        }

        private void StepFrame(float nowClock, float dtSec)
        {
            if (phase == PHASE_IDLE || owner == null)
            {
                enabled = false;
                return;
            }

            if (!owner._IsExternalAccessAllowed())
            {
                AbortAndRecover("ACCESS_REVOKED");
                return;
            }

            if (nowClock >= watchdogDeadlineClock)
            {
                AbortAndRecover("WATCHDOG_TIMEOUT");
                return;
            }

            float frameMs = Mathf.Clamp(dtSec * 1000f, 0f, 5000f);

            if (phase == PHASE_FADEOUT)
            {
                preFrames++;
                preSumMs += frameMs;
                if (frameMs > preMaxMs) preMaxMs = frameMs;

                float dur = Mathf.Max(0f, owner.fadeOutSeconds);
                float elapsed = nowClock - phaseStartClock;
                if (dur <= 0.0001f || elapsed >= dur)
                {
                    if (useFade) ApplyFade(1f);

                    if (useFade && holdPreDuration > 0.0001f)
                    {
                        phase = PHASE_HOLD_PRE;
                        phaseStartClock = nowClock;
                        return;
                    }

                    ExecuteTeleportAndEnterPost(nowClock);
                }
                else if (useFade)
                {
                    ApplyFade(Mathf.Clamp01(elapsed / dur));
                }
                return;
            }

            if (phase == PHASE_HOLD_PRE)
            {
                preFrames++;
                preSumMs += frameMs;
                if (frameMs > preMaxMs) preMaxMs = frameMs;

                if (useFade) ApplyFade(1f);
                if (nowClock - phaseStartClock >= holdPreDuration)
                {
                    ExecuteTeleportAndEnterPost(nowClock);
                }
                return;
            }

            // 以降は移動後フェーズ：フレーム計測と段階起動を進行
            RecordPostSample(frameMs, nowClock - teleportExecClock);
            StepStagedActivation(nowClock);

            if (phase == PHASE_HOLD_POST)
            {
                if (useFade) ApplyFade(1f);
                if (nowClock - phaseStartClock >= holdPostDuration)
                {
                    if (useFade && owner.fadeInSeconds > 0.0001f)
                    {
                        phase = PHASE_FADEIN;
                        phaseStartClock = nowClock;
                    }
                    else
                    {
                        ReleaseFadeAndImmobilize(nowClock);
                        phase = PHASE_POST_MEASURE;
                        phaseStartClock = nowClock;
                    }
                }
                return;
            }

            if (phase == PHASE_FADEIN)
            {
                float dur = Mathf.Max(0f, owner.fadeInSeconds);
                float elapsed = nowClock - phaseStartClock;
                if (dur <= 0.0001f || elapsed >= dur)
                {
                    ReleaseFadeAndImmobilize(nowClock);
                    phase = PHASE_POST_MEASURE;
                    phaseStartClock = nowClock;
                }
                else if (useFade)
                {
                    ApplyFade(1f - Mathf.Clamp01(elapsed / dur));
                }
                return;
            }

            if (phase == PHASE_POST_MEASURE)
            {
                bool telemetryDone = !owner.enableTelemetry || nowClock >= postMeasureEndClock;
                if (!stagedPending && telemetryDone)
                {
                    CompleteSession(nowClock);
                }
            }
        }

        private void RecordPostSample(float frameMs, float sinceTeleportSec)
        {
            postFrames++;
            postSumMs += frameMs;
            if (frameMs > postMaxMs) postMaxMs = frameMs;

            int bin = (int)frameMs;
            if (bin < 0) bin = 0;
            if (bin >= HIST_BINS) bin = HIST_BINS - 1;
            postHist[bin]++;
            if (bin < postMinBin) postMinBin = bin;
            if (bin > postMaxBin) postMaxBin = bin;

            float spikeThr = Mathf.Max(10f, owner.spikeThresholdMs);
            if (frameMs >= spikeThr)
            {
                postSpikes++;
            }

            if (!recovered)
            {
                float recThr = Mathf.Max(5f, owner.recoveryThresholdMs);
                int stableNeed = Mathf.Max(1, owner.recoveryStableFrames);
                if (frameMs <= recThr)
                {
                    stableStreak++;
                    if (stableStreak >= stableNeed)
                    {
                        recovered = true;
                        recoveryMs = Mathf.Max(0f, sinceTeleportSec * 1000f);
                    }
                }
                else
                {
                    stableStreak = 0;
                }
            }
        }

        private void StepStagedActivation(float nowClock)
        {
            if (!stagedPending || owner == null) return;
            if (nowClock < stagedNextClock) return;

            bool hasMore = owner._ActivateNextStagedTarget(stagedNextIndex);
            stagedNextIndex++;
            if (hasMore)
            {
                stagedNextClock = nowClock + Mathf.Max(0.01f, owner.stagedStepIntervalSeconds);
            }
            else
            {
                stagedPending = false;
            }
        }

        private void ApplyFade(float alpha)
        {
            if (overlay == null || owner == null) return;
            Vector3 headPos = Vector3.zero;
            bool hasHead = false;
            VRCPlayerApi local = Networking.LocalPlayer;
            if (Utilities.IsValid(local))
            {
                headPos = local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
                hasHead = true;
            }
            overlay._SetFade(owner.fadeColor, alpha, headPos, hasHead);
        }

        private float ComputePostP95Ms()
        {
            if (postFrames <= 0 || postHist == null) return 0f;
            int targetRank = Mathf.CeilToInt(postFrames * 0.95f);
            if (targetRank < 1) targetRank = 1;
            if (targetRank > postFrames) targetRank = postFrames;

            int acc = 0;
            int start = postMinBin >= 0 ? postMinBin : 0;
            int end = postMaxBin < HIST_BINS ? postMaxBin : (HIST_BINS - 1);
            for (int b = start; b <= end; b++)
            {
                int c = postHist[b];
                if (c <= 0) continue;
                acc += c;
                if (acc >= targetRank)
                {
                    if (b >= HIST_BINS - 1) return postMaxMs;
                    float est = b + 0.5f;
                    return est > postMaxMs ? postMaxMs : est;
                }
            }
            return postMaxMs;
        }

        private void CompleteSession(float nowClock)
        {
            MenoSmartTeleport finishedOwner = owner;
            MenoSmartTeleportFadeOverlay usedOverlay = overlay;
            float fadeEnd = fadeFinishedClock;

            phase = PHASE_IDLE;
            stagedPending = false;
            owner = null;
            overlay = null;
            enabled = false;

            if (usedOverlay != null && finishedOwner != null)
            {
                usedOverlay._Release(finishedOwner);
            }

            if (finishedOwner != null)
            {
                finishedOwner._SetPlayerImmobilized(false);
                finishedOwner._RestoreAllPreparedStagedTargets();
                float preAvg = preFrames > 0 ? (float)(preSumMs / preFrames) : preTriggerMs;
                float postAvg = postFrames > 0 ? (float)(postSumMs / postFrames) : 0f;
                float postP95 = ComputePostP95Ms();
                finishedOwner._OnSessionCompleted(
                    nowClock,
                    fadeEnd,
                    preTriggerMs,
                    preAvg,
                    preMaxMs,
                    postFrames,
                    postAvg,
                    postP95,
                    postMaxMs,
                    postSpikes,
                    recovered ? recoveryMs : -1f);
            }
        }

        private void AbortAndRecover(string reason)
        {
            MenoSmartTeleport failedOwner = owner;
            MenoSmartTeleportFadeOverlay usedOverlay = overlay;

            phase = PHASE_IDLE;
            stagedPending = false;
            owner = null;
            overlay = null;
            enabled = false;

            if (usedOverlay != null)
            {
                if (failedOwner != null) usedOverlay._Release(failedOwner);
                else usedOverlay._ForceClear();
            }

            if (failedOwner != null)
            {
                failedOwner._SetPlayerImmobilized(false);
                failedOwner._RestoreAllPreparedStagedTargets();
                failedOwner._OnSessionAborted(failedOwner._GetClock(), reason);
            }
        }

        public bool _IsActive()
        {
            return phase != PHASE_IDLE;
        }
    }
}
