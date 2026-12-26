using System;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// Local viewer: draws concurrent attendance as a step line (no interpolation, so no
// invented values) into one runtime texture. Redraws only when the
// synced data changes, or every 30 s while someone is nearby to extend the time axis.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MenoAttendanceGraphUI : UdonSharpBehaviour
{
    private const long UNIX_EPOCH_TICKS = 621355968000000000L;

    public MenoAttendanceRecorder recorder;
    public RawImage graph;
    public Text summaryText;
    public Text axisText;
    [Tooltip("縦軸の目盛り（下から）。Graph の子、左下アンカー")]
    public Text[] yLabels;
    [Tooltip("横軸の時刻（左から5つ）。Graph の子、左下アンカー")]
    public Text[] xLabels;

    [Range(120, 1024)] public int textureWidth = 1000;
    [Range(60, 512)] public int textureHeight = 300;
    [Tooltip("この距離より遠いと再描画しない（m）")]
    public float activeViewDistance = 12f;

    public Color32 backgroundColor = new Color32(18, 20, 26, 255);
    public Color32 gridColor = new Color32(52, 56, 66, 255);
    public Color32 lineColor = new Color32(120, 220, 200, 255);
    public Color32 ownerChangeColor = new Color32(240, 150, 60, 255);

    private Texture2D tex;
    private Color32[] pixels;
    private Color32[] blank;
    private int drawnRecorder = -1;
    private float drawnAt = -100f;

    private void Start()
    {
        tex = new Texture2D(textureWidth, textureHeight, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        pixels = new Color32[textureWidth * textureHeight];
        blank = new Color32[pixels.Length];
        for (int i = 0; i < blank.Length; i++) blank[i] = backgroundColor;
        graph.texture = tex;
        SendCustomEventDelayedSeconds(nameof(_Tick), 1f);
    }

    public void _Tick()
    {
        SendCustomEventDelayedSeconds(nameof(_Tick), 1f);
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        if ((player.GetPosition() - transform.position).sqrMagnitude > activeViewDistance * activeViewDistance) return;
        if (recorder._Version() != drawnRecorder || Time.time - drawnAt > 30f)
            _Redraw();
    }

    public void _Redraw()
    {
        drawnRecorder = recorder._Version();
        drawnAt = Time.time;
        Array.Copy(blank, pixels, pixels.Length);
        HideLabels(yLabels, 0);
        HideLabels(xLabels, 0);

        int n = recorder._PointCount();
        if (!recorder._IsStarted() || n == 0)
        {
            summaryText.text = "記録開始前です（Owner の入室後数秒で開始）";
            axisText.text = "";
            Apply();
            return;
        }

        int now = recorder._OffsetNow();
        int end = Mathf.Max(60, now);
        int peak = 0;
        int peakAt = 0;
        for (int i = 0; i < n; i++)
        {
            int p = recorder._PointPeople(i);
            if (p > peak) { peak = p; peakAt = recorder._PointOffset(i); }
            end = Mathf.Max(end, recorder._PointOffset(i));
        }
        end += Mathf.Max(10, end / 30);
        // Whole-number grid: 1/2/5/10/20/50 people per step, at most yLabels.Length - 1 steps.
        int steps = Mathf.Max(2, yLabels.Length - 1);
        int step = 1;
        while (Mathf.CeilToInt((peak + 1) / (float)step) > steps)
            step = step == 1 ? 2 : step == 2 ? 5 : step * 2;
        int yMax = step * Mathf.Max(2, Mathf.CeilToInt((peak + 1) / (float)step));

        Rect area = graph.rectTransform.rect;
        for (int k = 0; k * step <= yMax && k < yLabels.Length; k++)
        {
            int gy = Y(k * step, yMax);
            if (k > 0) HLine(0, textureWidth - 1, gy, gridColor, 1);
            Place(yLabels[k], (k * step).ToString(), 0f, gy * area.height / (textureHeight - 1));
        }
        int prevY = -1;
        for (int i = 0; i < n; i++)
        {
            int x0 = X(recorder._PointOffset(i), end);
            int x1 = i + 1 < n ? X(recorder._PointOffset(i + 1), end) : X(now, end);
            int y = Y(recorder._PointPeople(i), yMax);
            if (prevY >= 0) VLine(x0, Mathf.Min(prevY, y), Mathf.Max(prevY, y), lineColor, 3);
            HLine(x0, x1, y, lineColor, 3);
            if ((recorder._PointFlags(i) & MenoAttendanceRecorder.FLAG_OWNER_CHANGE) != 0)
                VLine(x0, 0, textureHeight / 8, ownerChangeColor, 3);
            prevY = y;
        }
        Apply();

        long start = recorder._StartUnix();
        int xl = xLabels.Length;
        for (int k = 0; k < xl; k++)
        {
            float f = xl == 1 ? 0f : k / (float)(xl - 1);
            Place(xLabels[k], Clock(start, Mathf.RoundToInt(end * f)), f * area.width, 0f);
        }
        string text = "現在 " + VRCPlayerApi.GetPlayerCount() + "人 ／ 記録上の最大 " + peak + "人（" + Clock(start, peakAt) + "）\n"
            + "初期 " + recorder._PointPeople(0) + "人（記録開始 " + Clock(start, 0) + "） ／ 累計Join " + recorder._Joins()
            + "（再入場含む） ／ Leave " + recorder._Leaves();
        if (recorder._OwnerChanges() > 0)
            text += "\n※Owner交代 " + recorder._OwnerChanges() + "回：交代前後の入退室は累計から漏れた可能性あり（人数は交代後に実測）";
        if (recorder._IsFull()) text += "\n※記録点が上限に達したため、以降の推移は記録していません";
        summaryText.text = text;
        axisText.text = "実線＝その時の人数（段差＝入退室した瞬間）　時刻はJST";
    }

    private void Place(Text label, string value, float x, float y)
    {
        if (!Utilities.IsValid(label)) return;
        label.text = value;
        label.rectTransform.anchoredPosition = new Vector2(x, y);
        label.enabled = true;
    }

    private void HideLabels(Text[] labels, int from)
    {
        for (int i = from; i < labels.Length; i++)
            if (Utilities.IsValid(labels[i])) labels[i].enabled = false;
    }

    private void Apply()
    {
        tex.SetPixels32(pixels);
        tex.Apply(false);
    }

    private int X(int offset, int end)
    {
        return Mathf.Clamp(offset * (textureWidth - 1) / Mathf.Max(1, end), 0, textureWidth - 1);
    }

    private int Y(int people, int yMax)
    {
        return Mathf.Clamp(people * (textureHeight - 1) / yMax, 0, textureHeight - 1);
    }

    private void HLine(int x0, int x1, int y, Color32 c, int thick)
    {
        for (int t = 0; t < thick; t++)
        {
            int row = Mathf.Min(y + t, textureHeight - 1) * textureWidth;
            for (int x = x0; x <= x1; x++) pixels[row + x] = c;
        }
    }

    private void VLine(int x, int y0, int y1, Color32 c, int thick)
    {
        for (int t = 0; t < thick; t++)
        {
            int col = Mathf.Min(x + t, textureWidth - 1);
            for (int y = y0; y <= y1; y++) pixels[y * textureWidth + col] = c;
        }
    }

    private string Clock(long startUnix, int offset)
    {
        DateTime jst = new DateTime(UNIX_EPOCH_TICKS + (startUnix + offset + 32400L) * 10000000L, DateTimeKind.Utc);
        return jst.ToString("HH:mm");
    }
}
