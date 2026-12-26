using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

namespace MenoTools.SmartTeleport.Editor
{
    [CustomEditor(typeof(MenoSmartTeleport))]
    public class MenoSmartTeleportEditor : UnityEditor.Editor
    {
        private static readonly string[] TriggerModeLabels = { "Interact（クリック / トリガー押下で発動）", "Trigger（エリア進入で自動発動）" };
        private static readonly string[] FadeModeLabels = { "フェードなし（即時移動）", "軽量フェード（単一オーバーレイ暗転）" };

        private SerializedProperty propTriggerMode;
        private SerializedProperty propRouteLabel;
        private SerializedProperty propDestination;
        private SerializedProperty propAlignOrientation;
        private SerializedProperty propKeepUpright;
        private SerializedProperty propCooldownSeconds;
        private SerializedProperty propLockTimeoutSeconds;

        private SerializedProperty propFadeMode;
        private SerializedProperty propFadeOutSeconds;
        private SerializedProperty propHoldBlackSeconds;
        private SerializedProperty propHoldPreTeleportRatio;
        private SerializedProperty propFadeInSeconds;
        private SerializedProperty propImmobilizeDuringFade;
        private SerializedProperty propRequireExternalAccess;
        private SerializedProperty propFadeColor;
        private SerializedProperty propFadeOverlay;

        private SerializedProperty propStagedTargets;
        private SerializedProperty propStagedPrepareBefore;
        private SerializedProperty propStagedInitialDelay;
        private SerializedProperty propStagedStepInterval;
        private SerializedProperty propStagedRespectInactive;

        private SerializedProperty propEnableTelemetry;
        private SerializedProperty propPostMeasureDuration;
        private SerializedProperty propSpikeThresholdMs;
        private SerializedProperty propRecoveryThresholdMs;
        private SerializedProperty propRecoveryStableFrames;
        private SerializedProperty propEmitConsoleLog;

        private SerializedProperty propSessionRunner;

        private bool foldStaged = true;
        private bool foldTelemetry = true;
        private bool foldAdvanced;

        private void OnEnable()
        {
            propTriggerMode = serializedObject.FindProperty("triggerMode");
            propRouteLabel = serializedObject.FindProperty("routeLabel");
            propDestination = serializedObject.FindProperty("destination");
            propAlignOrientation = serializedObject.FindProperty("alignOrientation");
            propKeepUpright = serializedObject.FindProperty("keepUpright");
            propCooldownSeconds = serializedObject.FindProperty("cooldownSeconds");
            propLockTimeoutSeconds = serializedObject.FindProperty("lockTimeoutSeconds");

            propFadeMode = serializedObject.FindProperty("fadeMode");
            propFadeOutSeconds = serializedObject.FindProperty("fadeOutSeconds");
            propHoldBlackSeconds = serializedObject.FindProperty("holdBlackSeconds");
            propHoldPreTeleportRatio = serializedObject.FindProperty("holdPreTeleportRatio");
            propFadeInSeconds = serializedObject.FindProperty("fadeInSeconds");
            propImmobilizeDuringFade = serializedObject.FindProperty("immobilizeDuringFade");
            propRequireExternalAccess = serializedObject.FindProperty("requireExternalAccess");
            propFadeColor = serializedObject.FindProperty("fadeColor");
            propFadeOverlay = serializedObject.FindProperty("fadeOverlay");

            propStagedTargets = serializedObject.FindProperty("stagedTargets");
            propStagedPrepareBefore = serializedObject.FindProperty("stagedPrepareBeforeTeleport");
            propStagedInitialDelay = serializedObject.FindProperty("stagedInitialDelaySeconds");
            propStagedStepInterval = serializedObject.FindProperty("stagedStepIntervalSeconds");
            propStagedRespectInactive = serializedObject.FindProperty("stagedRespectInitialInactive");

            propEnableTelemetry = serializedObject.FindProperty("enableTelemetry");
            propPostMeasureDuration = serializedObject.FindProperty("postMeasureDurationSeconds");
            propSpikeThresholdMs = serializedObject.FindProperty("spikeThresholdMs");
            propRecoveryThresholdMs = serializedObject.FindProperty("recoveryThresholdMs");
            propRecoveryStableFrames = serializedObject.FindProperty("recoveryStableFrames");
            propEmitConsoleLog = serializedObject.FindProperty("emitConsoleLog");

            propSessionRunner = serializedObject.FindProperty("sessionRunner");
        }

        public override void OnInspectorGUI()
        {
            if (UdonSharpGUI.DrawDefaultUdonSharpBehaviourHeader(target))
            {
                return;
            }

            var comp = (MenoSmartTeleport)target;
            serializedObject.Update();

            EditorGUILayout.Space(4);
            EditorGUILayout.HelpBox(
                "Meno Smart Teleport （完全ローカル完結・待機時Updateゼロ）\n" +
                "移動先 Transform を指定するだけで動作します。補助設備の段階起動は任意設定です。",
                MessageType.Info);

            // ---- 基本設定 ----
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("基本設定", EditorStyles.boldLabel);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                propTriggerMode.intValue = EditorGUILayout.Popup(
                    new GUIContent("発動方式", "Interact（クリック）または Trigger（エリア進入）を選択します。"),
                    Mathf.Clamp(propTriggerMode.intValue, 0, 1),
                    TriggerModeLabels);

                EditorGUILayout.PropertyField(propRouteLabel, new GUIContent("ルート識別名", "ログ比較用の名前（例: Entrance_To_Hall）"));
                EditorGUILayout.PropertyField(propDestination, new GUIContent("移動先 Transform", "移動先の位置と向きを示す Transform（必須）"));
                EditorGUILayout.PropertyField(propAlignOrientation, new GUIContent("移動先の向きに合わせる", "ON の場合、移動先 Transform の向きへプレイヤーを回転します。"));
                using (new EditorGUI.DisabledScope(!propAlignOrientation.boolValue))
                {
                    EditorGUILayout.PropertyField(propKeepUpright, new GUIContent("水平を維持（Yawのみ）", "移動先 Transform にわずかな傾きがあっても水平姿勢を保ちます。"));
                }
                EditorGUILayout.PropertyField(propCooldownSeconds, new GUIContent("連続発動防止クールダウン (秒)", "完了後、この秒数の間は再発動を防止します。"));
                EditorGUILayout.PropertyField(propLockTimeoutSeconds, new GUIContent("異常時自動復帰タイムアウト (秒)", "万一処理が停滞しても暗転・ロックを強制解除する安全上限秒数です。"));
                EditorGUILayout.PropertyField(propRequireExternalAccess, new GUIContent("外部認証ゲートを必須にする", "ON にすると、外部 Adapter からの許可通知がある間のみ実行を許可し、途中解除時は即中断します。"));
            }

            // 構成診断メッセージ
            DrawDiagnostics(comp);

            // ---- フェード設定 ----
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("フェード設定", EditorStyles.boldLabel);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                propFadeMode.intValue = EditorGUILayout.Popup(
                    new GUIContent("フェード方式", "フェードなし（即時移動）または軽量フェードを選択します。"),
                    Mathf.Clamp(propFadeMode.intValue, 0, 1),
                    FadeModeLabels);

                if (propFadeMode.intValue == MenoSmartTeleport.FADE_LIGHTWEIGHT)
                {
                    EditorGUILayout.PropertyField(propFadeOutSeconds, new GUIContent("暗転時間 (秒)", "フェードアウトにかける秒数"));
                    EditorGUILayout.PropertyField(propHoldBlackSeconds, new GUIContent("暗転保持時間 (秒)", "暗転を保持する秒数"));
                    EditorGUILayout.Slider(propHoldPreTeleportRatio, 0f, 1f, new GUIContent("保持内の移動タイミング比率", "0.0=暗転直後に移動 / 0.5=暗転保持の中間で移動（旧FadeTeleport互換）"));
                    EditorGUILayout.PropertyField(propFadeInSeconds, new GUIContent("明転時間 (秒)", "フェードインにかける秒数"));
                    EditorGUILayout.PropertyField(propImmobilizeDuringFade, new GUIContent("フェード中の移動ロック", "ON で暗転〜明転中のみ移動を固定します（異常・中断時は自動解除）。"));
                    EditorGUILayout.PropertyField(propFadeColor, new GUIContent("フェード色", "通常は黒推奨"));
                    EditorGUILayout.PropertyField(propFadeOverlay, new GUIContent("フェードオーバーレイ", "MenoSmartTeleportFadeOverlay 参照（未設定時はフェードなしへ安全フォールバック）"));
                }
                else
                {
                    EditorGUILayout.LabelField("フェードなし：暗転処理を行わず即時テレポートします。", EditorStyles.miniLabel);
                }
            }

            // ---- 補助設備の段階起動（任意） ----
            EditorGUILayout.Space(4);
            foldStaged = EditorGUILayout.Foldout(foldStaged, "補助設備の段階起動（任意・未設定でも動作）", true, EditorStyles.foldoutHeader);
            if (foldStaged)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.PropertyField(propStagedTargets, new GUIContent("段階起動する補助設備 (任意)", "登録した対象のみを移動前に一時準備し、移動後に1つずつ段階起動します。"), true);
                    EditorGUILayout.PropertyField(propStagedPrepareBefore, new GUIContent("移動前に一時OFF準備を行う", "ON にすると、移動前に登録対象を一時OFFにし移動後へ分散起動します。"));
                    EditorGUILayout.PropertyField(propStagedInitialDelay, new GUIContent("起動開始までの待機 (秒)", "移動完了から最初の対象を再起動するまでの待機秒数"));
                    EditorGUILayout.PropertyField(propStagedStepInterval, new GUIContent("段階起動の間隔 (秒)", "各対象を1つずつ起動する間隔秒数"));
                    EditorGUILayout.PropertyField(propStagedRespectInactive, new GUIContent("元々OFFの設備はOFF維持", "移動前に非アクティブだった設備を勝手にONにしない安全設定"));
                }
            }

            // ---- フレーム計測・ログ設定 ----
            EditorGUILayout.Space(4);
            foldTelemetry = EditorGUILayout.Foldout(foldTelemetry, "フレーム計測・比較ログ設定", true, EditorStyles.foldoutHeader);
            if (foldTelemetry)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.PropertyField(propEnableTelemetry, new GUIContent("フレーム計測を有効化", "移動前後のフレーム時間・最大スパイク・復帰時間を計測します。"));
                    using (new EditorGUI.DisabledScope(!propEnableTelemetry.boolValue))
                    {
                        EditorGUILayout.PropertyField(propPostMeasureDuration, new GUIContent("移動後の計測時間 (秒)", "テレポート後にフレーム計測を行う窓の長さ"));
                        EditorGUILayout.PropertyField(propSpikeThresholdMs, new GUIContent("スパイク判定閾値 (ms)", "WorldPerformanceLogger 詳細モード(33ms)と揃えると直接比較できます。"));
                        EditorGUILayout.PropertyField(propRecoveryThresholdMs, new GUIContent("復帰判定閾値 (ms)", "この値以下が連続すると復帰完了とみなします（例: 22.2ms = 約45fps）。"));
                        EditorGUILayout.PropertyField(propRecoveryStableFrames, new GUIContent("復帰判定の連続フレーム数", "復帰閾値以下が何フレーム連続したら復帰とみなすか"));
                        EditorGUILayout.PropertyField(propEmitConsoleLog, new GUIContent("output_log へログ出力", "[MENO_ST] 形式で1行計測サマリを出力します。"));
                    }
                }
            }

            // ---- 高度な参照 ----
            EditorGUILayout.Space(4);
            foldAdvanced = EditorGUILayout.Foldout(foldAdvanced, "内部ランナー・詳細参照", true, EditorStyles.foldoutHeader);
            if (foldAdvanced)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.PropertyField(propSessionRunner, new GUIContent("内部ランナー (Runner)", "実行中のみ enabled=true になり終了時に自動停止する専用ランナー"));
                }
            }

            // 値の安全クランプ
            propCooldownSeconds.floatValue = Mathf.Max(0f, propCooldownSeconds.floatValue);
            propLockTimeoutSeconds.floatValue = Mathf.Max(1.0f, propLockTimeoutSeconds.floatValue);
            propFadeOutSeconds.floatValue = Mathf.Max(0f, propFadeOutSeconds.floatValue);
            propHoldBlackSeconds.floatValue = Mathf.Max(0f, propHoldBlackSeconds.floatValue);
            propFadeInSeconds.floatValue = Mathf.Max(0f, propFadeInSeconds.floatValue);
            propStagedInitialDelay.floatValue = Mathf.Max(0f, propStagedInitialDelay.floatValue);
            propStagedStepInterval.floatValue = Mathf.Max(0.01f, propStagedStepInterval.floatValue);
            propPostMeasureDuration.floatValue = Mathf.Max(0.1f, propPostMeasureDuration.floatValue);
            propSpikeThresholdMs.floatValue = Mathf.Max(10f, propSpikeThresholdMs.floatValue);
            propRecoveryThresholdMs.floatValue = Mathf.Max(5f, propRecoveryThresholdMs.floatValue);
            propRecoveryStableFrames.intValue = Mathf.Max(1, propRecoveryStableFrames.intValue);

            if (serializedObject.ApplyModifiedProperties())
            {
                UdonSharpEditorUtility.CopyProxyToUdon(comp);
                EditorUtility.SetDirty(comp);
            }
        }

        private void DrawDiagnostics(MenoSmartTeleport comp)
        {
            if (propDestination.objectReferenceValue == null)
            {
                EditorGUILayout.HelpBox("移動先 Transform (destination) が未設定です。このままでも暗転残留はしませんが、テレポートするには移動先を設定してください。", MessageType.Warning);
                if (GUILayout.Button("子オブジェクトに『Destination』を自動作成して設定"))
                {
                    var destGo = new GameObject("Destination");
                    Undo.RegisterCreatedObjectUndo(destGo, "Create SmartTeleport Destination");
                    destGo.transform.SetParent(comp.transform, false);
                    destGo.transform.localPosition = new Vector3(0f, 0f, 2f);
                    propDestination.objectReferenceValue = destGo.transform;
                    serializedObject.ApplyModifiedProperties();
                    UdonSharpEditorUtility.CopyProxyToUdon(comp);
                    EditorUtility.SetDirty(comp);
                }
            }

            if (propTriggerMode.intValue == MenoSmartTeleport.TRIGGER_TRIGGER)
            {
                var col = comp.GetComponent<Collider>();
                if (col == null || !col.isTrigger)
                {
                    EditorGUILayout.HelpBox("Trigger型ですが、同一オブジェクトに IsTrigger=ON の Collider がありません。", MessageType.Warning);
                    if (GUILayout.Button("BoxCollider を IsTrigger=ON で設定"))
                    {
                        if (col == null) col = Undo.AddComponent<BoxCollider>(comp.gameObject);
                        Undo.RecordObject(col, "Enable IsTrigger");
                        col.isTrigger = true;
                        EditorUtility.SetDirty(col);
                    }
                }
            }
            else
            {
                var col = comp.GetComponent<Collider>();
                if (col == null)
                {
                    EditorGUILayout.HelpBox("Interact型ですが、クリック判定用の Collider が同一オブジェクトにありません。", MessageType.Warning);
                }
            }

            if (propFadeMode.intValue == MenoSmartTeleport.FADE_LIGHTWEIGHT && propFadeOverlay.objectReferenceValue == null)
            {
                EditorGUILayout.HelpBox("軽量フェードが選択されていますが、フェードオーバーレイが未設定です（未設定時は安全にフェードなしへフォールバックします）。", MessageType.Info);
            }

            if (propSessionRunner.objectReferenceValue == null)
            {
                EditorGUILayout.HelpBox("内部ランナー (sessionRunner) が未設定です。即時移動は可能ですが、軽量フェード・段階起動・フレーム詳細計測を行うには Prefab 構成かランナー配線を使用してください。", MessageType.Info);
            }
        }
    }
}
