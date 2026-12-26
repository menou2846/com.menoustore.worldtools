using System;
using System.Text;
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

/// <summary>
/// Meno Visitors Board V1 - Universal Modern UI Viewer (LOCAL ONLY / Phase 5 Timestamps & Dual Mode)
///
/// 設計方針:
/// - Runtime (MenoVisitorsBoardRuntime) と完全分離し、同期変数を一切持たない。
/// - 1つの共通 Runtime を複数の UI（Compact / Standard / Event 等）から同時参照可能（各UIで独立ページ送り・モード切替・同期要求ゼロ）。
/// - 名前一覧モード（Compact 1x10 / Standard 2x20 / Event 4x25=100人維持）と、
///   入退室時刻付き履歴モード（Compact 1x10 / Standard 1x20 / Event 2x25=50人）をローカル切替（追加TMPゼロ・1列1TMP維持）。
/// - 時刻は Runtime の整数データ（UTC Unix秒＋オフセット秒）から表示時のみ文字列変換し、JST / UTC / ローカル時間と日付またぎに対応。
/// - 経過時間の表示更新は近距離・表示中のみ instanceTimeText のみ差分更新（一覧列の再描画を行わない）。
/// - ユーザー名に含まれるリッチテキストタグや改行・タブによるレイアウト崩れ・注入を安全に無害化。
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MenoVisitorsBoardUI : UdonSharpBehaviour
{
    public const int THEME_DARK = 0;
    public const int THEME_LIGHT = 1;
    public const int THEME_CUSTOM = 2;

    public const int LANG_JA = 0;
    public const int LANG_EN = 1;

    public const int MODE_NAMES = 0;
    public const int MODE_HISTORY = 1;

    public const int TZ_JST = 0;
    public const int TZ_UTC = 1;
    public const int TZ_LOCAL = 2;

    private const long UNIX_EPOCH_TICKS = 621355968000000000L;

    [Header("Runtime参照（複数UIで1つのRuntimeを共有可能）")]
    public MenoVisitorsBoardRuntime runtime;

    [Header("レイアウト・表示モード設定（記録上限とは独立）")]
    [Tooltip("1列あたりの表示行数（Compact=10 / Standard=20 / Event=25）")]
    [Range(5, 50)] public int rowsPerColumn = 20;

    [Tooltip("異常長名に対する安全上限文字数（通常15文字・外部ID付きは省略せず実列幅で表示）")]
    [Range(16, 64)] public int maxDisplayNameChars = 40;

    [HideInInspector]
    public bool showEntryNumbers = false;

    [Tooltip("0 = 名前一覧モード / 1 = 入退室時刻付き履歴モード（ローカル切替）")]
    [Range(0, 1)] public int displayMode = MODE_NAMES;

    [Header("時刻表示設定")]
    [Tooltip("各来場者の入退室時刻表示および履歴モードを有効化する")]
    public bool showTimestamps = true;

    [Tooltip("0 = JST (UTC+9) / 1 = UTC / 2 = ローカル時間")]
    [Range(0, 2)] public int timeZoneMode = TZ_JST;

    [Header("配色・言語設定")]
    [Tooltip("0 = Dark（チャコール） / 1 = Light（ホワイト＆グレー） / 2 = Custom")]
    [Range(0, 2)] public int colorTheme = THEME_DARK;

    [Tooltip("0 = 日本語 / 1 = English")]
    [Range(0, 1)] public int language = LANG_JA;

    [Header("カスタム配色（colorTheme = 2 のとき適用）")]
    public Color customBackgroundColor = new Color(0.086f, 0.090f, 0.102f, 0.97f);
    public Color customBarColor = new Color(0.114f, 0.122f, 0.141f, 1f);
    public Color customListSurfaceColor = new Color(0.102f, 0.110f, 0.125f, 1f);
    public Color customStatCardColor = new Color(0.141f, 0.153f, 0.180f, 1f);
    public Color customCardColor = new Color(0.102f, 0.110f, 0.125f, 0f);
    public Color customDividerColor = new Color(0.169f, 0.180f, 0.212f, 1f);
    public Color customOnlineAccentColor = new Color(0.302f, 0.831f, 0.675f, 1f);
    public Color customTitleColor = new Color(0.957f, 0.961f, 0.969f, 1f);
    public Color customSummaryColor = new Color(0.690f, 0.714f, 0.761f, 1f);
    public Color customStatusColor = new Color(0.616f, 0.643f, 0.698f, 1f);
    public Color customLimitColor = new Color(0.961f, 0.651f, 0.137f, 1f);
    public Color customPresentColor = new Color(0.953f, 0.961f, 0.973f, 1f);
    public Color customLeftColor = new Color(0.620f, 0.651f, 0.706f, 1f);
    public Color customButtonBgColor = new Color(0.165f, 0.180f, 0.216f, 1f);
    public Color customButtonDisabledBgColor = new Color(0.106f, 0.114f, 0.133f, 1f);
    public Color customButtonTextColor = new Color(0.945f, 0.953f, 0.965f, 1f);
    public Color customButtonDisabledTextColor = new Color(0.282f, 0.306f, 0.361f, 1f);

    [Header("表示・距離ゲート設定")]
    [Tooltip("このGameObjectが非表示の間はUI更新・経過時間更新を完全停止します（未指定時は自身を使用）")]
    public GameObject visibilityRoot;

    [Tooltip("UI更新を有効化する距離（m）。この距離外では文字列生成・TMP更新を行いません")]
    [Min(1f)] public float activeViewDistance = 15f;

    [Tooltip("距離判定のヒステリシス幅（m）。境界付近のバタつきを防止")]
    [Min(0.5f)] public float distanceHysteresis = 2f;

    [Tooltip("距離・表示・経過時間チェック間隔（秒）")]
    [Min(0.1f)] public float checkIntervalSeconds = 0.5f;

    [Header("ヘッダー数値カード・時刻参照")]
    public TMP_Text titleText;
    public TMP_Text capAuxText;
    public TMP_Text instanceTimeText;
    public TMP_Text onlineValueText;
    public TMP_Text onlineLabelText;
    public TMP_Text totalValueText;
    public TMP_Text totalLabelText;
    public TMP_Text leftValueText;
    public TMP_Text leftLabelText;
    public TMP_Text summaryText;
    public TMP_Text statusText;

    [Header("一覧テキスト・レイアウト参照（1列につき1つのTMPを使用）")]
    public TMP_Text[] columnTexts = new TMP_Text[0];
    public RectTransform[] columnSlots = new RectTransform[0];
    public TMP_Text pageText;

    [Header("操作ボタン参照（ローカル操作のみ）")]
    public Button modeToggleButton;
    public TMP_Text modeToggleLabel;
    public Button firstPageButton;
    public Button prevPageButton;
    public Button nextPageButton;
    public Button lastPageButton;
    public TMP_Text firstButtonLabel;
    public TMP_Text prevButtonLabel;
    public TMP_Text nextButtonLabel;
    public TMP_Text lastButtonLabel;

    [Header("テーマ適用先Image参照（任意）")]
    public Image backgroundImage;
    public Image headerImage;
    public Image footerImage;
    public Image listSurfaceImage;
    public Image dividerImage;
    public Image footerDividerImage;
    public Image onlineAccentImage;
    public Image[] statCardImages = new Image[0];
    public Image[] columnDividerImages = new Image[0];
    public Image[] columnCardImages = new Image[0];

#if MENOU_VISITORS_SYNCCORE
    [Header("Meno Sync Core（任意・未指定時は従来どおり同じフレームで全列描画）")]
    [Tooltip("指定時は一覧列（最大4列）の再描画を P3（最新値のみ）で1列ずつ後続フレームへ分散します")]
    public Menou.SyncCore.MenoSyncScheduler scheduler;

#endif

    // ---- P3 Column Distribution (display only; data/sync paths are untouched) ----
    private const int MAX_QUEUED_COLUMNS = 4;
    private const float COLUMN_RESCUE_SECONDS = 1f;
    private int[] columnTokens;
    private bool[] columnPending;
    private int columnPendingCount;
    private float columnQueuedAt;
    private int diagColumnQueued;
    private int diagColumnInline;

    // ---- Pre-allocated Buffers ----
    private StringBuilder sb;
    private bool initialized;
    private float baseColumnFontSize;
    private float baseColumnLineSpacing;

    // ---- Active Resolved Colors & Cached RichText Tags ----
    private Color activeStatusColor;
    private Color activeLimitColor;
    private Color activeTitleColor;
    private Color activeMintColor;
    private Color activeBtnBg;
    private Color activeBtnDisabledBg;
    private Color activeBtnText;
    private Color activeBtnDisabledText;
    private string presentOpenTag = "<color=#F3F5F8>";
    private string leftOpenTag = "<color=#9EA6B4>";
    private string auxOpenTag = "<color=#9DA4B2>";
    private string mintOpenTag = "<color=#4DD4AC>";

    // ---- Gate & Diff State ----
    private bool isNear;
    private float nextCheckTime;
    private int currentPage;
    private int renderedDataVersion = int.MinValue;
    private int renderedPage = int.MinValue;
    private int renderedTheme = int.MinValue;
    private int renderedLang = int.MinValue;
    private int renderedMode = int.MinValue;
    private int layoutAppliedMode = int.MinValue;
    private int renderedTimeZone = int.MinValue;
    private bool renderedShowTimestamps;
    private int renderedElapsedSeconds = int.MinValue;
    private long renderedStartUnix = long.MinValue;

    // ---- Diagnostics Counter (Read-Only) ----
    private int diagUiRenderCount;
    private int diagElapsedUpdateCount;

    private void Start()
    {
        EnsureInit();
        RegisterColumnTokens();
        _ApplyTheme();
        CheckGateAndRefresh(true);
    }

    private void EnsureInit()
    {
        if (initialized) return;
        initialized = true;
        sb = new StringBuilder(3072);
        if (columnTexts != null && columnTexts.Length > 0 && columnTexts[0] != null)
        {
            baseColumnFontSize = columnTexts[0].fontSize;
            baseColumnLineSpacing = columnTexts[0].lineSpacing;
        }
        else
        {
            baseColumnFontSize = 20.5f;
            baseColumnLineSpacing = 0f;
        }
    }

    private void Update()
    {
        if (Time.time < nextCheckTime) return;
        nextCheckTime = Time.time + Mathf.Max(0.1f, checkIntervalSeconds);
        CheckGateAndRefresh(false);
    }

    private bool IsVisible()
    {
        GameObject root = visibilityRoot != null ? visibilityRoot : gameObject;
        return root != null && root.activeInHierarchy;
    }

    private bool UpdateNearState()
    {
        VRCPlayerApi lp = Networking.LocalPlayer;
        if (!Utilities.IsValid(lp)) return false;
        Transform anchor = visibilityRoot != null ? visibilityRoot.transform : transform;
        float distSqr = (lp.GetPosition() - anchor.position).sqrMagnitude;
        float enter = Mathf.Max(1f, activeViewDistance);
        float leave = enter + Mathf.Max(0.5f, distanceHysteresis);
        isNear = isNear ? distSqr <= leave * leave : distSqr <= enter * enter;
        return isNear;
    }

    public void _ApplyTheme()
    {
        EnsureInit();
        Color bg, bar, listSurf, statCard, card, div, mintAccent, titleCol, sumCol, statCol, limCol, presCol, leftCol, btnBg, btnDisBg, btnTxt, btnDisTxt;

        if (colorTheme == THEME_LIGHT)
        {
            bg = new Color(0.953f, 0.957f, 0.965f, 0.98f);         // #F3F4F6
            bar = new Color(1.000f, 1.000f, 1.000f, 1f);           // #FFFFFF
            listSurf = new Color(1.000f, 1.000f, 1.000f, 1f);      // #FFFFFF
            statCard = new Color(0.961f, 0.965f, 0.973f, 1f);      // #F5F6F8
            card = new Color(1.000f, 1.000f, 1.000f, 0f);
            div = new Color(0.886f, 0.898f, 0.922f, 1f);           // #E2E5EB
            mintAccent = new Color(0.059f, 0.616f, 0.478f, 1f);    // #0F9D7A
            titleCol = new Color(0.094f, 0.102f, 0.122f, 1f);      // #181A1F
            sumCol = new Color(0.322f, 0.345f, 0.400f, 1f);        // #525866
            statCol = new Color(0.392f, 0.420f, 0.471f, 1f);       // #646B78
            limCol = new Color(0.761f, 0.255f, 0.047f, 1f);        // #C2410C
            presCol = new Color(0.086f, 0.094f, 0.114f, 1f);       // #16181D
            leftCol = new Color(0.424f, 0.451f, 0.510f, 1f);       // #6C7382
            btnBg = new Color(0.914f, 0.925f, 0.937f, 1f);         // #E9ECEF
            btnDisBg = new Color(0.957f, 0.961f, 0.969f, 1f);      // #F4F5F7
            btnTxt = new Color(0.094f, 0.102f, 0.122f, 1f);        // #181A1F
            btnDisTxt = new Color(0.722f, 0.749f, 0.788f, 1f);     // #B8BFC9
        }
        else if (colorTheme == THEME_CUSTOM)
        {
            bg = customBackgroundColor;
            bar = customBarColor;
            listSurf = customListSurfaceColor;
            statCard = customStatCardColor;
            card = customCardColor;
            div = customDividerColor;
            mintAccent = customOnlineAccentColor;
            titleCol = customTitleColor;
            sumCol = customSummaryColor;
            statCol = customStatusColor;
            limCol = customLimitColor;
            presCol = customPresentColor;
            leftCol = customLeftColor;
            btnBg = customButtonBgColor;
            btnDisBg = customButtonDisabledBgColor;
            btnTxt = customButtonTextColor;
            btnDisTxt = customButtonDisabledTextColor;
        }
        else
        {
            bg = new Color(0.086f, 0.090f, 0.102f, 0.97f);         // #16171A
            bar = new Color(0.114f, 0.122f, 0.141f, 1f);           // #1D1F24
            listSurf = new Color(0.102f, 0.110f, 0.125f, 1f);      // #1A1C20
            statCard = new Color(0.145f, 0.157f, 0.184f, 1f);      // #25282F
            card = new Color(0.102f, 0.110f, 0.125f, 0f);
            div = new Color(0.173f, 0.184f, 0.216f, 1f);           // #2C2F37
            mintAccent = new Color(0.302f, 0.831f, 0.675f, 1f);    // #4DD4AC
            titleCol = new Color(0.957f, 0.961f, 0.969f, 1f);      // #F4F5F7
            sumCol = new Color(0.690f, 0.714f, 0.761f, 1f);        // #B0B6C2
            statCol = new Color(0.616f, 0.643f, 0.698f, 1f);       // #9DA4B2
            limCol = new Color(0.961f, 0.651f, 0.137f, 1f);        // #F5A623
            presCol = new Color(0.953f, 0.961f, 0.973f, 1f);       // #F3F5F8
            leftCol = new Color(0.620f, 0.651f, 0.706f, 1f);       // #9EA6B4
            btnBg = new Color(0.165f, 0.180f, 0.216f, 1f);         // #2A2E37
            btnDisBg = new Color(0.106f, 0.114f, 0.133f, 1f);      // #1B1D22
            btnTxt = new Color(0.945f, 0.953f, 0.965f, 1f);        // #F1F3F6
            btnDisTxt = new Color(0.282f, 0.306f, 0.361f, 1f);     // #484E5C
        }

        activeTitleColor = titleCol;
        activeStatusColor = statCol;
        activeLimitColor = limCol;
        activeMintColor = mintAccent;
        activeBtnBg = btnBg;
        activeBtnDisabledBg = btnDisBg;
        activeBtnText = btnTxt;
        activeBtnDisabledText = btnDisTxt;
        presentOpenTag = BuildColorOpenTag(presCol);
        leftOpenTag = BuildColorOpenTag(leftCol);
        auxOpenTag = BuildColorOpenTag(statCol);
        mintOpenTag = BuildColorOpenTag(mintAccent);

        if (backgroundImage != null) backgroundImage.color = bg;
        if (headerImage != null) headerImage.color = bar;
        if (footerImage != null) footerImage.color = bar;
        if (listSurfaceImage != null) listSurfaceImage.color = listSurf;
        if (dividerImage != null) dividerImage.color = div;
        if (footerDividerImage != null) footerDividerImage.color = div;
        if (onlineAccentImage != null) onlineAccentImage.color = mintAccent;
        if (statCardImages != null)
        {
            for (int i = 0; i < statCardImages.Length; i++)
                if (statCardImages[i] != null) statCardImages[i].color = statCard;
        }
        if (columnDividerImages != null)
        {
            for (int i = 0; i < columnDividerImages.Length; i++)
                if (columnDividerImages[i] != null) columnDividerImages[i].color = div;
        }
        if (columnCardImages != null)
        {
            for (int i = 0; i < columnCardImages.Length; i++)
                if (columnCardImages[i] != null) columnCardImages[i].color = card;
        }

        if (titleText != null) titleText.color = titleCol;
        if (capAuxText != null) capAuxText.color = statCol;
        if (instanceTimeText != null) instanceTimeText.color = sumCol;
        if (onlineValueText != null) onlineValueText.color = mintAccent;
        if (onlineLabelText != null) onlineLabelText.color = statCol;
        if (totalValueText != null) totalValueText.color = titleCol;
        if (totalLabelText != null) totalLabelText.color = statCol;
        if (leftValueText != null) leftValueText.color = sumCol;
        if (leftLabelText != null) leftLabelText.color = statCol;
        if (summaryText != null) summaryText.color = sumCol;
        if (pageText != null) pageText.color = titleCol;
        if (columnTexts != null)
        {
            for (int i = 0; i < columnTexts.Length; i++)
                if (columnTexts[i] != null) columnTexts[i].color = presCol;
        }
        renderedTheme = colorTheme;
    }

    public void CheckGateAndRefresh(bool force)
    {
        EnsureInit();
        if (runtime == null) return;
        // 待機救済: キューに残った列が一定時間描画されない場合はここで直接描画する
        if (columnPendingCount > 0 && Time.time - columnQueuedAt > COLUMN_RESCUE_SECONDS) FlushPendingColumns();
        if (!IsVisible()) { isNear = false; return; }
        bool nearNow = UpdateNearState();
        if (!nearNow) return;

        if (renderedTheme != colorTheme) _ApplyTheme();

        int effMode = GetEffectiveDisplayMode();
        int ver = runtime._GetDataVersion();
        bool needFullRender = force
            || ver != renderedDataVersion
            || currentPage != renderedPage
            || renderedLang != language
            || renderedMode != effMode
            || renderedTimeZone != timeZoneMode
            || renderedShowTimestamps != showTimestamps;

        if (needFullRender)
        {
            Render();
            return;
        }

        // データ不変時は近距離・表示中のみ経過時間テキストのみ軽量差分更新（一覧列の再描画ゼロ）
        UpdateInstanceTimeTextOnly();
    }

    private int GetBaseColumnCount()
    {
        return columnTexts != null && columnTexts.Length > 0 ? columnTexts.Length : 1;
    }

    private int GetEffectiveDisplayMode()
    {
        return (showTimestamps && displayMode == MODE_HISTORY) ? MODE_HISTORY : MODE_NAMES;
    }

    private int GetActiveColumnCount()
    {
        int baseCols = GetBaseColumnCount();
        if (GetEffectiveDisplayMode() == MODE_HISTORY)
        {
            if (baseCols >= 4) return 2; // Event 履歴モード: 2ワイド列×25人=50人/ページ
            if (baseCols >= 2) return 1; // Standard 履歴モード: 1ワイド列×20人=20人/ページ
            return 1;                    // Compact 履歴モード: 1列×10人=10人/ページ
        }
        return baseCols;
    }

    private int GetTotalDisplayEntries()
    {
        if (runtime == null) return 0;
        if (runtime._IsSynced()) return runtime._GetHistoryCount();
        return runtime._GetPresentCount();
    }

    private int GetItemsPerPage()
    {
        return GetActiveColumnCount() * Mathf.Clamp(rowsPerColumn, 5, 50);
    }

    private int GetTotalPages()
    {
        int total = GetTotalDisplayEntries();
        int perPage = GetItemsPerPage();
        return Mathf.Max(1, (total + perPage - 1) / perPage);
    }

    /// <summary>
    /// 名前一覧モードと履歴モードで既存の列スロット幅・区切り線・文字サイズを動的に切り替える（追加TMPゼロ）。
    /// </summary>
    private void ApplyColumnLayoutForMode(int baseCols, int activeCols, bool historyMode)
    {
        if (columnSlots != null && columnSlots.Length == baseCols)
        {
            float invActive = 1f / activeCols;
            for (int c = 0; c < baseCols; c++)
            {
                RectTransform slot = columnSlots[c];
                if (slot == null) continue;
                bool active = c < activeCols;
                if (slot.gameObject.activeSelf != active) slot.gameObject.SetActive(active);
                if (active)
                {
                    slot.anchorMin = new Vector2(c * invActive, 0f);
                    slot.anchorMax = new Vector2((c + 1) * invActive, 1f);
                    slot.offsetMin = Vector2.zero;
                    slot.offsetMax = Vector2.zero;
                }
            }
        }

        if (columnDividerImages != null && columnDividerImages.Length > 0)
        {
            for (int d = 0; d < columnDividerImages.Length; d++)
            {
                Image div = columnDividerImages[d];
                if (div == null) continue;
                bool showDiv;
                if (!historyMode)
                {
                    showDiv = true;
                }
                else
                {
                    // Event(4列->2列): 中央区切り線(d==1)のみ表示。Standard(2列->1列): 非表示。
                    showDiv = (baseCols == 4 && d == 1);
                }
                if (div.gameObject.activeSelf != showDiv) div.gameObject.SetActive(showDiv);
            }
        }

        // 履歴モード時の読みやすいフォントサイズ・行間調整（名前一覧モード時は基準値を厳密維持）
        if (columnTexts != null)
        {
            float targetSize = baseColumnFontSize;
            float targetLineSpacing = baseColumnLineSpacing;
            if (historyMode)
            {
                if (baseCols == 1)
                {
                    targetSize = Mathf.Max(20f, baseColumnFontSize - 4.0f);        // Compact: 26 -> 22.0pt
                    targetLineSpacing = 9f;
                }
                else
                {
                    targetSize = baseColumnFontSize;                               // Standard(22pt) / Event(20.5pt) ともに基準サイズ・行間を維持
                    targetLineSpacing = baseColumnLineSpacing;
                }
            }
            for (int c = 0; c < columnTexts.Length; c++)
            {
                if (columnTexts[c] != null)
                {
                    if (Mathf.Abs(columnTexts[c].fontSize - targetSize) > 0.05f)
                        columnTexts[c].fontSize = targetSize;
                    if (Mathf.Abs(columnTexts[c].lineSpacing - targetLineSpacing) > 0.05f)
                        columnTexts[c].lineSpacing = targetLineSpacing;
                }
            }
        }
    }

    private DateTime UnixToDisplayDateTime(long unixSec)
    {
        DateTime utc = new DateTime(UNIX_EPOCH_TICKS + unixSec * 10000000L, DateTimeKind.Utc);
        if (timeZoneMode == TZ_UTC) return utc;
        if (timeZoneMode == TZ_LOCAL) return utc.ToLocalTime();
        // TZ_JST (UTC+9)
        return utc.AddHours(9.0);
    }

    private string GetTimeZoneTag()
    {
        if (timeZoneMode == TZ_UTC) return "UTC";
        if (timeZoneMode == TZ_LOCAL) return "Local";
        return "JST";
    }

    private void AppendTwoDigits(StringBuilder dst, int val)
    {
        if (val < 10) dst.Append('0');
        dst.Append(val);
    }

    private void AppendHourMinute(StringBuilder dst, DateTime dt)
    {
        AppendTwoDigits(dst, dt.Hour);
        dst.Append(':');
        AppendTwoDigits(dst, dt.Minute);
    }

    private void AppendVisitorTime(StringBuilder dst, long startUnix, int offsetSec)
    {
        if (startUnix <= 0L || offsetSec < 0)
        {
            dst.Append("--:--");
            return;
        }
        // 内部タイムスタンプは日付込みのUnix秒で保持し、表示のみ24時間表記 HH:mm に統一
        DateTime dt = UnixToDisplayDateTime(startUnix + (long)offsetSec);
        AppendHourMinute(dst, dt);
    }

    private void UpdateInstanceTimeTextOnly()
    {
        if (instanceTimeText == null || runtime == null) return;
        long startUnix = runtime._GetInstanceStartUnix();
        int elapsed = runtime._GetInstanceElapsedSeconds();
        if (startUnix == renderedStartUnix && elapsed == renderedElapsedSeconds
            && renderedLang == language && renderedTimeZone == timeZoneMode)
            return;

        renderedStartUnix = startUnix;
        renderedElapsedSeconds = elapsed;
        diagElapsedUpdateCount++;

        bool en = language == LANG_EN;
        sb.Length = 0;
        if (startUnix > 0L)
        {
            DateTime startDt = UnixToDisplayDateTime(startUnix);
            sb.Append(en ? "Started " : "開始 ");
            AppendHourMinute(sb, startDt);
            sb.Append(" (").Append(GetTimeZoneTag()).Append(')');
        }
        else
        {
            sb.Append(en ? "Started --:--" : "開始 --:--");
        }

        sb.Append(en ? "  |  Elapsed " : "  ｜  経過 ");
        if (elapsed >= 0)
        {
            int hrs = elapsed / 3600;
            int rem = elapsed - hrs * 3600;
            int mins = rem / 60;
            int secs = rem - mins * 60;
            AppendTwoDigits(sb, hrs);
            sb.Append(':');
            AppendTwoDigits(sb, mins);
            sb.Append(':');
            AppendTwoDigits(sb, secs);
        }
        else
        {
            sb.Append("--:--:--");
        }
        SetTextIfChanged(instanceTimeText, sb.ToString());
    }

    private void Render()
    {
        EnsureInit();
        if (runtime == null) return;
        if (renderedTheme != colorTheme) _ApplyTheme();

        bool en = language == LANG_EN;
        int effMode = GetEffectiveDisplayMode();
        bool historyMode = effMode == MODE_HISTORY;
        int baseCols = GetBaseColumnCount();
        int activeCols = GetActiveColumnCount();
        int rows = Mathf.Clamp(rowsPerColumn, 5, 50);
        int perPage = activeCols * rows;
        int maxNameLen = Mathf.Clamp(maxDisplayNameChars, 16, 64);

        if (layoutAppliedMode != effMode)
        {
            ApplyColumnLayoutForMode(baseCols, activeCols, historyMode);
            layoutAppliedMode = effMode;
        }

        bool synced = runtime._IsSynced();
        bool limitReached = runtime._IsLimitReached();
        int presentCount = runtime._GetPresentCount();
        int leftCount = runtime._GetLeftCount();
        int totalRecorded = synced ? runtime._GetTotalRecorded() : presentCount;
        int maxCap = runtime._GetMaxHistoryEntries();
        int totalEntries = GetTotalDisplayEntries();
        int totalPages = Mathf.Max(1, (totalEntries + perPage - 1) / perPage);

        // 新規来場者追加時に現在ページを勝手に移動しない（範囲外時のみ安全クランプ）
        if (currentPage < 0) currentPage = 0;
        if (currentPage >= totalPages) currentPage = totalPages - 1;

        renderedDataVersion = runtime._GetDataVersion();
        renderedPage = currentPage;
        renderedLang = language;
        renderedMode = effMode;
        renderedTimeZone = timeZoneMode;
        renderedShowTimestamps = showTimestamps;
        diagUiRenderCount++;

        // Title & Auxiliary Cap Info
        if (titleText != null)
            SetTextIfChanged(titleText, en ? "VISITORS BOARD" : "来場者ボード");

        if (capAuxText != null)
        {
            sb.Length = 0;
            if (en) sb.Append("Cap ").Append(maxCap);
            else sb.Append("上限 ").Append(maxCap).Append("名");
            SetTextIfChanged(capAuxText, sb.ToString());
        }

        // Instance Start DateTime & Elapsed Time
        renderedStartUnix = long.MinValue;
        renderedElapsedSeconds = int.MinValue;
        UpdateInstanceTimeTextOnly();

        // Mode Toggle Button (Local Only, hidden when showTimestamps == false)
        if (modeToggleButton != null)
        {
            if (modeToggleButton.gameObject.activeSelf != showTimestamps)
                modeToggleButton.gameObject.SetActive(showTimestamps);
            if (showTimestamps)
            {
                string modeBtnTxt = historyMode
                    ? (en ? "Names" : "名前一覧")
                    : (en ? "History" : "時刻履歴");
                ApplyButtonState(modeToggleButton, modeToggleLabel, true, modeBtnTxt);
            }
        }

        // 3 KPI Metric Cards (Online [Mint] / Total / Left)
        if (onlineValueText != null)
        {
            sb.Length = 0;
            sb.Append(presentCount);
            SetTextIfChanged(onlineValueText, sb.ToString());
        }
        if (onlineLabelText != null)
            SetTextIfChanged(onlineLabelText, en ? "ONLINE" : "現在在室");

        if (totalValueText != null)
        {
            sb.Length = 0;
            sb.Append(totalRecorded);
            if (limitReached) sb.Append('+');
            SetTextIfChanged(totalValueText, sb.ToString());
            totalValueText.color = limitReached ? activeLimitColor : activeTitleColor;
        }
        if (totalLabelText != null)
        {
            sb.Length = 0;
            if (en) sb.Append("TOTAL  / ").Append(maxCap);
            else sb.Append("累計来場  / ").Append(maxCap);
            SetTextIfChanged(totalLabelText, sb.ToString());
        }

        if (leftValueText != null)
        {
            sb.Length = 0;
            sb.Append(leftCount);
            SetTextIfChanged(leftValueText, sb.ToString());
        }
        if (leftLabelText != null)
            SetTextIfChanged(leftLabelText, en ? "LEFT" : "退室済み");

        // Optional legacy summary line
        if (summaryText != null)
        {
            sb.Length = 0;
            if (en)
            {
                sb.Append("Online ").Append(presentCount)
                  .Append("  |  Total ").Append(totalRecorded);
                if (limitReached) sb.Append('+');
                sb.Append("  |  Left ").Append(leftCount)
                  .Append("  (Cap ").Append(maxCap).Append(')');
            }
            else
            {
                sb.Append("在室 ").Append(presentCount).Append("名")
                  .Append("  ／  累計 ").Append(totalRecorded);
                if (limitReached) sb.Append('+');
                sb.Append("名  ／  退室済 ").Append(leftCount).Append("名")
                  .Append("（上限 ").Append(maxCap).Append("）");
            }
            SetTextIfChanged(summaryText, sb.ToString());
        }

        // Status / Limit notice line
        if (statusText != null)
        {
            sb.Length = 0;
            if (!synced)
            {
                sb.Append(en
                    ? "Syncing history... (local online players)"
                    : "履歴同期中...（現在在室者のみローカル表示）");
                statusText.color = activeStatusColor;
            }
            else if (limitReached)
            {
                if (en)
                    sb.Append("Record limit reached (").Append(maxCap).Append('/').Append(maxCap).Append(") - new entries paused");
                else
                    sb.Append("記録上限に到達しました（").Append(maxCap).Append('/').Append(maxCap).Append("・以降の新規記録を安全停止中）");
                statusText.color = activeLimitColor;
            }
            else if (historyMode)
            {
                if (en)
                    sb.Append("History (Join - Leave / ").Append(GetTimeZoneTag()).Append(")  |  Bright: Online / Gray: Left");
                else
                    sb.Append("入退室履歴（初回入室 - 最終退室 / ").Append(GetTimeZoneTag()).Append("） ｜ 明: 在室中 ／ 灰: 退室済み");
                statusText.color = activeStatusColor;
            }
            else
            {
                if (en)
                    sb.Append("First-arrival order  |  Bright: Online / Gray: Left");
                else
                    sb.Append("初回来場順  ｜  明: 在室中 ／ 灰: 退室済み");
                statusText.color = activeStatusColor;
            }
            SetTextIfChanged(statusText, sb.ToString());
        }

        // Columns: 一覧列は P3（最新値のみ）で1列ずつ後続フレームへ分散。未接続・登録失敗・満杯・Core無効時は従来どおりここで描画
        if (columnTexts != null)
        {
            for (int c = 0; c < columnTexts.Length; c++)
            {
                if (QueueColumn(c)) continue;
                diagColumnInline++;
                DrawColumn(c);
            }
        }

        // Footer pagination bar
        bool multiPage = totalPages > 1;
        bool canBack = multiPage && currentPage > 0;
        bool canNext = multiPage && currentPage < totalPages - 1;

        if (pageText != null)
        {
            sb.Length = 0;
            if (!multiPage)
            {
                sb.Append("1 / 1  <size=68%>").Append(auxOpenTag)
                  .Append(en ? "(All shown)" : "（全件表示・操作不要）")
                  .Append("</color></size>");
            }
            else
            {
                sb.Append(currentPage + 1).Append(" / ").Append(totalPages);
            }
            SetTextIfChanged(pageText, sb.ToString());
        }

        ApplyButtonState(firstPageButton, firstButtonLabel, canBack, "|<");
        ApplyButtonState(prevPageButton, prevButtonLabel, canBack, "<");
        ApplyButtonState(nextPageButton, nextButtonLabel, canNext, ">");
        ApplyButtonState(lastPageButton, lastButtonLabel, canNext, ">|");
    }

    // Columns (1 TMP per column, rich text color + noparse injection protection, NO leading entry numbers)
    // 描画時点の状態から1列を組み立てる（Render 直描画と P3 遅延描画で共通・冪等）
    private void DrawColumn(int c)
    {
        if (columnTexts == null || c < 0 || c >= columnTexts.Length || runtime == null) return;
        bool en = language == LANG_EN;
        bool historyMode = GetEffectiveDisplayMode() == MODE_HISTORY;
        int activeCols = GetActiveColumnCount();
        int rows = Mathf.Clamp(rowsPerColumn, 5, 50);
        int perPage = activeCols * rows;
        int maxNameLen = Mathf.Clamp(maxDisplayNameChars, 16, 64);
        bool synced = runtime._IsSynced();
        int totalEntries = GetTotalDisplayEntries();
        long startUnix = runtime._GetInstanceStartUnix();
        int pageStart = currentPage * perPage;

        // 履歴モード時: 時刻表示は 24時間表記 HH:mm 固定のため、全行・全列で均整のとれた固定幅（px）を算出
        int namePosPx = 0;
        if (historyMode)
        {
            float activeFontSize = (columnTexts != null && columnTexts.Length > 0 && columnTexts[0] != null)
                ? columnTexts[0].fontSize : baseColumnFontSize;
            float emMult = en ? 7.8f : 7.5f; // <size=88%> の "HH:mm - 在室中" / "HH:mm - Online" + 適度な余白
            namePosPx = Mathf.RoundToInt(activeFontSize * emMult);
        }

        TMP_Text colTmp = columnTexts[c];
        if (colTmp == null) return;
        if (c >= activeCols)
        {
            SetTextIfChanged(colTmp, "");
            return;
        }

        int colStart = pageStart + c * rows;
        int colEnd = Mathf.Min(totalEntries, colStart + rows);

        sb.Length = 0;
        // 来場者が登録されていない行・列（0人時・少人数時・最終ページの余剰行）はプレースホルダーを出さず完全に空白にする
        if (totalEntries > 0 && colStart < colEnd)
        {
            for (int idx = colStart; idx < colEnd; idx++)
            {
                if (idx > colStart) sb.Append('\n');
                string rawName = synced ? runtime._GetHistoryName(idx) : runtime._GetPresentName(idx);
                bool isPres = synced ? runtime._IsHistoryPresent(idx) : true;

                if (historyMode)
                {
                    // 左側: 24時間表記 HH:mm の入退室時刻（88%サイズ・在室中はミント色・退室済はグレー）
                    int joinOff = synced ? runtime._GetHistoryFirstJoinOffset(idx) : MenoVisitorsBoardRuntime.TIME_UNKNOWN;
                    int leaveOff = synced ? runtime._GetHistoryLastLeaveOffset(idx) : MenoVisitorsBoardRuntime.TIME_UNKNOWN;

                    sb.Append("<size=88%>").Append(auxOpenTag);
                    AppendVisitorTime(sb, startUnix, joinOff);
                    sb.Append(" - </color>");
                    if (isPres)
                    {
                        sb.Append(mintOpenTag).Append(en ? "Online" : "在室中").Append("</color>");
                    }
                    else
                    {
                        sb.Append(leftOpenTag);
                        AppendVisitorTime(sb, startUnix, leaveOff);
                        sb.Append("</color>");
                    }
                    sb.Append("</size><pos=").Append(namePosPx).Append('>');

                    // 右側: 開始位置を統一した来場者名（連番なし・実列幅を最大限活用）
                    sb.Append(isPres ? presentOpenTag : leftOpenTag);
                    AppendSafeDisplayName(sb, rawName, maxNameLen);
                    sb.Append("</color>");
                }
                else
                {
                    // 名前一覧モード: 連番なし・時刻なし・名前のみ表示
                    sb.Append(isPres ? presentOpenTag : leftOpenTag);
                    AppendSafeDisplayName(sb, rawName, maxNameLen);
                    sb.Append("</color>");
                }
            }
        }
        SetTextIfChanged(colTmp, sb.ToString());
    }

    private void RegisterColumnTokens()
    {
        int n = columnTexts != null ? columnTexts.Length : 0;
        columnTokens = new int[n];
        columnPending = new bool[n];
#if MENOU_VISITORS_SYNCCORE
        if (!Utilities.IsValid(scheduler)) return;
        for (int c = 0; c < n && c < MAX_QUEUED_COLUMNS; c++)
            columnTokens[c] = scheduler._Register(this, ColumnEventName(c), 3);
#endif
    }

    private string ColumnEventName(int c)
    {
        if (c == 0) return nameof(_MenoDrawColumn0);
        if (c == 1) return nameof(_MenoDrawColumn1);
        if (c == 2) return nameof(_MenoDrawColumn2);
        return nameof(_MenoDrawColumn3);
    }

    // 投入できた場合のみ true。false の列は呼出し元が同じフレームで描画する
    private bool QueueColumn(int c)
    {
#if MENOU_VISITORS_SYNCCORE
        if (columnTokens == null || c >= columnTokens.Length || columnTokens[c] == 0) return false;
        if (!Utilities.IsValid(scheduler) || !scheduler.enabled || !scheduler.gameObject.activeInHierarchy) return false;
        if (!scheduler._Enqueue(columnTokens[c], c)) return false;
        if (!columnPending[c])
        {
            columnPending[c] = true;
            if (columnPendingCount == 0) columnQueuedAt = Time.time;
            columnPendingCount++;
        }
        diagColumnQueued++;
        return true;
#else
        return false;
#endif
    }

    private void DrawQueuedColumn(int c)
    {
        // 救済描画済み・未投入の列は描かない（二重実行防止）
        if (columnPending == null || c >= columnPending.Length || !columnPending[c]) return;
        columnPending[c] = false;
        columnPendingCount--;
        // 非表示中は描かず、再表示時に全体を描き直させる
        if (!IsVisible()) { renderedDataVersion = int.MinValue; return; }
        DrawColumn(c);
    }

    private void FlushPendingColumns()
    {
        if (columnPending == null) return;
        for (int c = 0; c < columnPending.Length; c++) DrawQueuedColumn(c);
    }

    public void _MenoDrawColumn0() { DrawQueuedColumn(0); }
    public void _MenoDrawColumn1() { DrawQueuedColumn(1); }
    public void _MenoDrawColumn2() { DrawQueuedColumn(2); }
    public void _MenoDrawColumn3() { DrawQueuedColumn(3); }

    private void ApplyButtonState(Button btn, TMP_Text label, bool interactable, string text)
    {
        if (btn != null)
        {
            if (btn.interactable != interactable) btn.interactable = interactable;
            Graphic g = btn.targetGraphic;
            Color targetBg = interactable ? activeBtnBg : activeBtnDisabledBg;
            if (g != null && g.color != targetBg) g.color = targetBg;
        }
        if (label != null)
        {
            SetTextIfChanged(label, text);
            Color targetTxt = interactable ? activeBtnText : activeBtnDisabledText;
            if (label.color != targetTxt) label.color = targetTxt;
        }
    }

    private void AppendSafeDisplayName(StringBuilder dst, string raw, int maxChars)
    {
        dst.Append("<noparse>");
        if (!string.IsNullOrEmpty(raw))
        {
            int len = raw.Length;
            bool truncated = len > maxChars;
            int limit = truncated ? Mathf.Max(1, maxChars - 3) : len;

            for (int i = 0; i < limit; i++)
            {
                char ch = raw[i];
                if (ch == '\n' || ch == '\r' || ch == '\t')
                {
                    dst.Append(' ');
                    continue;
                }
                if (ch < ' ') continue;

                if (ch == '<' && i + 1 < limit && raw[i + 1] == '/')
                {
                    dst.Append("</ ");
                    i++;
                    continue;
                }
                dst.Append(ch);
            }
            if (truncated) dst.Append("...");
        }
        dst.Append("</noparse>");
    }

    private string BuildColorOpenTag(Color c)
    {
        const string hex = "0123456789ABCDEF";
        int r = Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255);
        int g = Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255);
        int b = Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255);
        sb.Length = 0;
        sb.Append("<color=#")
          .Append(hex[r >> 4]).Append(hex[r & 15])
          .Append(hex[g >> 4]).Append(hex[g & 15])
          .Append(hex[b >> 4]).Append(hex[b & 15])
          .Append('>');
        return sb.ToString();
    }

    private void SetTextIfChanged(TMP_Text target, string value)
    {
        if (target != null && target.text != value) target.text = value;
    }

    // ---- Local UI Button Handlers (underscore prefix = local only, zero sync) ----

    public void _FirstPage()
    {
        if (currentPage == 0) return;
        currentPage = 0;
        if (IsVisible()) Render();
    }

    public void _PrevPage()
    {
        if (currentPage <= 0) return;
        currentPage--;
        if (IsVisible()) Render();
    }

    public void _NextPage()
    {
        int totalPages = GetTotalPages();
        if (currentPage >= totalPages - 1) return;
        currentPage++;
        if (IsVisible()) Render();
    }

    public void _LastPage()
    {
        int totalPages = GetTotalPages();
        int target = totalPages - 1;
        if (currentPage == target) return;
        currentPage = target;
        if (IsVisible()) Render();
    }

    public void _ToggleDisplayMode()
    {
        if (!showTimestamps) return;
        displayMode = displayMode == MODE_NAMES ? MODE_HISTORY : MODE_NAMES;
        currentPage = 0;
        if (IsVisible()) Render();
    }

    public void _CycleTimeZone()
    {
        timeZoneMode = (timeZoneMode + 1) % 3;
        if (IsVisible()) Render();
    }

    public void _ToggleTheme()
    {
        colorTheme = colorTheme == THEME_DARK ? THEME_LIGHT : THEME_DARK;
        _ApplyTheme();
        if (IsVisible()) Render();
    }

    public void _ToggleLanguage()
    {
        language = language == LANG_JA ? LANG_EN : LANG_JA;
        if (IsVisible()) Render();
    }

    public void _ForceRefresh()
    {
        CheckGateAndRefresh(true);
    }

    // ---- Read-Only Diagnostics / Test Accessors ----
    public int _GetCurrentPage() { return currentPage; }
    public int _GetTotalPages() { return GetTotalPages(); }
    public int _GetItemsPerPage() { return GetItemsPerPage(); }
    public int _GetEffectiveDisplayMode() { return GetEffectiveDisplayMode(); }
    public int _GetDiagUiRenderCount() { return diagUiRenderCount; }
    public int _GetDiagElapsedUpdateCount() { return diagElapsedUpdateCount; }
    public int _GetDiagColumnQueued() { return diagColumnQueued; }
    public int _GetDiagColumnInline() { return diagColumnInline; }
}
