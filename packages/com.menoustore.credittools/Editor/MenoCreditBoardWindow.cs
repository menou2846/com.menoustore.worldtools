using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace MenoStore.CreditBoard
{
    // Paste credit text as-is, preview it, and generate a plain World Space Canvas + TMP board.
    // Layout is one vertical stack (title, optional divider, body) sized from TMP preferred
    // values, so there is never a fixed empty area between title and body.
    // The board holds only standard Unity UI / TMP components; settings are read back from them.
    // 1 canvas unit = 1 mm (scale 0.001).
    public class MenoCreditBoardWindow : EditorWindow
    {
        const float Scale = 0.001f;
        const float DividerThickness = 2f;
        static readonly string[] Presets = { "シンプル（文字のみ・透明）", "ダーク", "クラシック（深赤＋金枠）", "小型プレート" };
        static readonly string[] Aligns = { "左揃え", "中央", "右揃え" };

        [System.Serializable]
        public class Settings
        {
            public string title = "";
            public bool showTitle;
            public string body = "";
            public TMP_FontAsset font;
            public float fontSize = 36f;
            public Color textColor = Color.white;
            public float titleSize = 44f;
            public Color titleColor = Color.white;
            public Color backColor = new Color(0f, 0f, 0f, 0f);
            public bool frame;
            public Color frameColor = new Color(0.83f, 0.68f, 0.32f, 1f);
            public float frameWidth = 6f;
            public bool divider;
            public Color dividerColor = new Color(1f, 1f, 1f, 0.35f);
            public int align = 1;
            public float lineSpacing;
            public float padding = 24f;
            public float gap = 12f;
            public bool autoSize = true;
            public float maxWidth = 900f;
            public float width = 800f, height = 400f;   // used only when autoSize is off
        }

        Settings s = new Settings();
        int preset;
        bool showDetail;
        Vector2 scroll;

        // Preview: a hidden, never-saved board and camera far below the world.
        // (PreviewRenderUtility does not render world-space UI in its preview scene.)
        static readonly Vector3 PreviewPos = new Vector3(0f, -10000f, 0f);
        Camera previewCam;
        GameObject previewBoard;
        RenderTexture previewTex;

        [MenuItem("Meno Tools/Credit/Credit Board")]
        public static void Open() => GetWindow<MenoCreditBoardWindow>("Credit Board");

        void OnEnable()
        {
            if (s.font == null) s.font = DefaultFont();
        }

        void OnDisable()
        {
            if (previewBoard != null) DestroyImmediate(previewBoard);
            if (previewCam != null) DestroyImmediate(previewCam.gameObject);
            if (previewTex != null) { previewTex.Release(); DestroyImmediate(previewTex); }
        }

        // A static font that already covers Japanese, else the TMP default. Referenced only, never edited.
        static TMP_FontAsset DefaultFont()
        {
            TMP_FontAsset best = null;
            foreach (string g in AssetDatabase.FindAssets("t:TMP_FontAsset"))
            {
                var f = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(g));
                if (f == null || f.atlasPopulationMode != AtlasPopulationMode.Static || !f.HasCharacter('あ', false, false)) continue;
                if (best == null || f.characterTable.Count > best.characterTable.Count) best = f;
            }
            if (best != null) return best;
            var bundled = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Packages/com.menoustore.credittools/Fonts/MenoZenKaku SDF.asset");
            return bundled != null ? bundled : TMP_Settings.defaultFontAsset;
        }

        // Style only: never touches the text, title on/off, or the size mode.
        public static void ApplyPreset(Settings s, int preset)
        {
            s.frame = false; s.divider = false; s.lineSpacing = 0f;
            switch (preset)
            {
                case 0:
                    s.backColor = new Color(0f, 0f, 0f, 0f); s.textColor = Color.white; s.titleColor = Color.white;
                    s.fontSize = 36f; s.titleSize = 44f; s.padding = 16f; s.gap = 10f; s.maxWidth = 900f;
                    break;
                case 1:
                    s.backColor = new Color(0.06f, 0.06f, 0.08f, 0.9f); s.textColor = new Color(0.93f, 0.93f, 0.95f); s.titleColor = new Color(0.72f, 0.78f, 0.88f);
                    s.fontSize = 36f; s.titleSize = 40f; s.padding = 40f; s.gap = 14f; s.maxWidth = 900f;
                    s.divider = true; s.dividerColor = new Color(1f, 1f, 1f, 0.22f);
                    break;
                case 2:
                    s.backColor = new Color(0.30f, 0.03f, 0.06f, 1f); s.textColor = new Color(0.98f, 0.93f, 0.82f); s.titleColor = new Color(0.90f, 0.76f, 0.42f);
                    s.fontSize = 36f; s.titleSize = 46f; s.padding = 44f; s.gap = 16f; s.maxWidth = 900f;
                    s.frame = true; s.frameColor = new Color(0.83f, 0.68f, 0.32f); s.frameWidth = 6f;
                    s.divider = true; s.dividerColor = new Color(0.83f, 0.68f, 0.32f, 0.7f);
                    break;
                case 3:
                    s.backColor = new Color(0.13f, 0.13f, 0.14f, 0.95f); s.textColor = Color.white; s.titleColor = new Color(0.80f, 0.80f, 0.80f);
                    s.fontSize = 24f; s.titleSize = 26f; s.padding = 18f; s.gap = 6f; s.maxWidth = 500f;
                    s.frame = true; s.frameColor = new Color(0.45f, 0.45f, 0.47f); s.frameWidth = 2f;
                    break;
            }
        }

        // ---------- UI ----------

        void OnGUI()
        {
            GameObject sel = Selection.activeGameObject;
            bool selIsBoard = IsBoard(sel);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (var sv = new EditorGUILayout.ScrollViewScope(scroll, GUILayout.Width(380)))
                {
                    scroll = sv.scrollPosition;
                    DrawSettings();
                }
                using (new EditorGUILayout.VerticalScope())
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Sceneに生成", GUILayout.Height(30))) Selection.activeGameObject = Create(s);
                        using (new EditorGUI.DisabledScope(!selIsBoard))
                        {
                            if (GUILayout.Button("選択中のBoardを読み込む", GUILayout.Height(30))) { s = Read(sel); preset = -1; }
                            if (GUILayout.Button("選択中のBoardを更新", GUILayout.Height(30))) Apply(sel, s, true);
                        }
                    }
                    EditorGUILayout.LabelField(selIsBoard ? "選択中：" + sel.name + "（更新しても位置・回転・スケールは変わりません）" : "生成済みのBoardを選ぶと、読み込み・更新ができます。", EditorStyles.miniLabel);
                    Rect r = GUILayoutUtility.GetRect(10, 10, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                    DrawPreview(r);
                    Vector2 size = BoardSize(s);
                    EditorGUILayout.LabelField("実寸", (size.x * Scale).ToString("0.###") + " m × " + (size.y * Scale).ToString("0.###") + " m（" + (s.autoSize ? "内容に合わせて自動" : "手動") + "、1単位＝1mm）");
                    foreach (string w in Warnings(s)) EditorGUILayout.HelpBox(w, MessageType.Warning);
                }
            }
        }

        void OnSelectionChange() => Repaint();

        void DrawSettings()
        {
            Header("入力");
            s.showTitle = EditorGUILayout.ToggleLeft("タイトルを表示", s.showTitle);
            using (new EditorGUI.DisabledScope(!s.showTitle)) s.title = EditorGUILayout.TextField("タイトル", s.title);
            EditorGUILayout.LabelField("本文（指定クレジットを原文のまま貼り付け）");
            s.body = EditorGUILayout.TextArea(s.body, GUILayout.MinHeight(110));

            Header("デザイン");
            EditorGUI.BeginChangeCheck();
            int p = EditorGUILayout.Popup("プリセット", Mathf.Max(preset, 0), Presets);
            if (EditorGUI.EndChangeCheck()) { preset = p; ApplyPreset(s, p); }
            s.backColor = EditorGUILayout.ColorField("背景色（αで透明）", s.backColor);
            s.frame = EditorGUILayout.ToggleLeft("枠", s.frame);
            if (s.frame)
            {
                s.frameColor = EditorGUILayout.ColorField("枠の色", s.frameColor);
                s.frameWidth = EditorGUILayout.Slider("枠の太さ", s.frameWidth, 1f, 30f);
            }

            Header("文字");
            s.font = (TMP_FontAsset)EditorGUILayout.ObjectField("フォント (TMP)", s.font, typeof(TMP_FontAsset), false);
            s.fontSize = EditorGUILayout.Slider("本文サイズ", s.fontSize, 8f, 200f);
            s.textColor = EditorGUILayout.ColorField("本文の色", s.textColor);
            if (s.showTitle)
            {
                s.titleSize = EditorGUILayout.Slider("タイトルサイズ", s.titleSize, 8f, 240f);
                s.titleColor = EditorGUILayout.ColorField("タイトルの色", s.titleColor);
            }
            s.align = GUILayout.Toolbar(s.align, Aligns);

            EditorGUILayout.Space(6);
            showDetail = EditorGUILayout.Foldout(showDetail, "詳細（サイズ・余白・間隔・区切り線）", true);
            if (!showDetail) return;
            s.autoSize = EditorGUILayout.ToggleLeft("内容に合わせて自動サイズ", s.autoSize);
            if (s.autoSize) s.maxWidth = EditorGUILayout.FloatField("最大幅 (mm)：これを超えると折り返し", Mathf.Max(100f, s.maxWidth));
            else
            {
                s.width = EditorGUILayout.FloatField("幅 (mm)", Mathf.Max(50f, s.width));
                s.height = EditorGUILayout.FloatField("高さ (mm)", Mathf.Max(30f, s.height));
            }
            s.padding = EditorGUILayout.Slider("余白（上下左右）", s.padding, 0f, 200f);
            s.lineSpacing = EditorGUILayout.Slider("行間（追加）", s.lineSpacing, -50f, 100f);
            if (s.showTitle)
            {
                s.gap = EditorGUILayout.Slider("タイトルと本文の間隔", s.gap, 0f, 100f);
                s.divider = EditorGUILayout.ToggleLeft("区切り線", s.divider);
                if (s.divider) s.dividerColor = EditorGUILayout.ColorField("区切り線の色", s.dividerColor);
            }
        }

        static void Header(string label)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
        }

        void DrawPreview(Rect r)
        {
            if (Event.current.type != EventType.Repaint || r.width < 10 || r.height < 10) return;
            if (previewCam == null)
            {
                var camGo = new GameObject("CreditBoardPreviewCamera") { hideFlags = HideFlags.HideAndDontSave };
                previewCam = camGo.AddComponent<Camera>();
                previewCam.enabled = false;
                previewCam.orthographic = true;
                previewCam.clearFlags = CameraClearFlags.SolidColor;
                previewCam.backgroundColor = new Color(0.32f, 0.32f, 0.34f);
                previewCam.nearClipPlane = 0.1f;
                previewCam.farClipPlane = 2f;
                camGo.transform.SetPositionAndRotation(PreviewPos + new Vector3(0f, 0f, -1f), Quaternion.identity);
            }
            if (previewBoard == null)
            {
                previewBoard = Build();
                foreach (Transform t in previewBoard.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.HideAndDontSave;
                previewBoard.transform.position = PreviewPos;
            }
            Apply(previewBoard, s, false);
            int w = Mathf.RoundToInt(r.width), h = Mathf.RoundToInt(r.height);
            if (previewTex == null || previewTex.width != w || previewTex.height != h)
            {
                if (previewTex != null) { previewTex.Release(); DestroyImmediate(previewTex); }
                previewTex = new RenderTexture(w, h, 24) { hideFlags = HideFlags.HideAndDontSave };
            }
            Vector2 size = BoardSize(s);
            previewCam.aspect = r.width / r.height;
            previewCam.orthographicSize = Mathf.Max(size.y, size.x / previewCam.aspect) * Scale * 0.6f;
            previewCam.targetTexture = previewTex;
            Canvas.ForceUpdateCanvases();
            previewCam.Render();
            GUI.DrawTexture(r, previewTex, ScaleMode.StretchToFill, false);
        }

        // ---------- layout ----------

        public struct Layout
        {
            public Vector2 board;     // whole board size
            public float contentW;    // width of the text column
            public float titleH, bodyH, stackH;
            public bool overflow;
        }

        static float Inset(Settings s) => s.frame ? s.frameWidth : 0f;
        static float Edge(Settings s) => Inset(s) + s.padding;
        static bool HasTitle(Settings s) => s.showTitle && !string.IsNullOrEmpty(s.title);
        static float TitleBlock(Settings s, float titleH) => HasTitle(s) ? titleH + s.gap + (s.divider ? DividerThickness + s.gap : 0f) : 0f;

        static TextMeshProUGUI probe;
        static Vector2 Measure(string text, Settings s, float size, float maxW)
        {
            if (probe == null) probe = Resources.FindObjectsOfTypeAll<TextMeshProUGUI>().FirstOrDefault(t => t.name == "CreditBoardProbe" && (t.hideFlags & HideFlags.DontSave) != 0);
            if (probe == null)
            {
                var go = new GameObject("CreditBoardProbe") { hideFlags = HideFlags.HideAndDontSave };
                probe = go.AddComponent<TextMeshProUGUI>();
            }
            Style(probe, s, size, Color.white);
            if (string.IsNullOrEmpty(text)) return Vector2.zero;
            float w = Mathf.Min(probe.GetPreferredValues(text, Mathf.Infinity, 0f).x, maxW);
            return new Vector2(w, probe.GetPreferredValues(text, w + 0.5f, 0f).y);
        }

        public static Layout Compute(Settings s)
        {
            var l = new Layout();
            float edge = Edge(s);
            float maxContent = (s.autoSize ? s.maxWidth : s.width) - edge * 2f;
            maxContent = Mathf.Max(10f, maxContent);
            Vector2 body = Measure(s.body, s, s.fontSize, maxContent);
            Vector2 title = HasTitle(s) ? Measure(s.title, s, s.titleSize, maxContent) : Vector2.zero;
            l.contentW = s.autoSize ? Mathf.Min(Mathf.Ceil(Mathf.Max(body.x, title.x, 10f)) + 1f, Mathf.Max(maxContent, 10f)) : maxContent;
            if (!s.autoSize)
            {
                body.y = Measure(s.body, s, s.fontSize, l.contentW).y;
                if (HasTitle(s)) title.y = Measure(s.title, s, s.titleSize, l.contentW).y;
            }
            l.titleH = Mathf.Ceil(title.y);
            l.bodyH = Mathf.Ceil(body.y);
            l.stackH = TitleBlock(s, l.titleH) + l.bodyH;
            l.board = s.autoSize ? new Vector2(l.contentW + edge * 2f, l.stackH + edge * 2f) : new Vector2(s.width, s.height);
            l.overflow = !s.autoSize && l.stackH > s.height - edge * 2f + 0.5f;
            return l;
        }

        static Vector2 BoardSize(Settings s) => Compute(s).board;

        // ---------- warnings ----------

        public static List<string> Warnings(Settings s)
        {
            var w = new List<string>();
            if (s.font == null) { w.Add("フォントが未選択です。"); return w; }
            if (string.IsNullOrEmpty(s.body)) w.Add("本文が空です。");
            string text = (HasTitle(s) ? s.title : "") + s.body;
            var missing = new List<char>();
            foreach (char c in text.Distinct())
                if (!char.IsWhiteSpace(c) && !char.IsSurrogate(c) && !s.font.HasCharacter(c, true, false)) missing.Add(c);
            if (s.font.atlasPopulationMode == AtlasPopulationMode.Dynamic)
                w.Add("動的フォントです。欠字は判定できません。また表示時に文字がアトラスへ追加され、フォントアセットが変更扱いになることがあります（静的フォント推奨）。");
            else if (missing.Count > 0)
                w.Add("このフォントにない文字（□で表示されます）：" + new string(missing.Take(40).ToArray()) + (missing.Count > 40 ? " ほか" : ""));
            Layout l = Compute(s);
            if (l.overflow) w.Add("文字が枠からはみ出します（必要な高さ 約" + Mathf.CeilToInt(l.stackH + Edge(s) * 2f) + "mm ／ 現在 " + Mathf.FloorToInt(s.height) + "mm）。自動サイズにするか、高さ・文字サイズ・余白を調整してください。");
            return w;
        }

        // ---------- build / apply / read ----------

        public static bool IsBoard(GameObject go) =>
            go != null && go.GetComponent<Canvas>() != null && go.transform.Find("Body") is Transform b && b.GetComponent<TextMeshProUGUI>() != null
            && go.transform.Find("Background") != null && go.transform.Find("Frame") != null && go.transform.Find("Title") != null;

        static GameObject Build()
        {
            var root = new GameObject("MenoCreditBoard", typeof(RectTransform), typeof(Canvas));
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            root.transform.localScale = Vector3.one * Scale;
            Child(root, "Frame", typeof(Image));
            Child(root, "Background", typeof(Image));
            Child(root, "Title", typeof(TextMeshProUGUI));
            Child(root, "Divider", typeof(Image));
            Child(root, "Body", typeof(TextMeshProUGUI));
            return root;
        }

        static GameObject Child(GameObject root, string name, System.Type t)
        {
            var go = new GameObject(name, typeof(RectTransform), t);
            go.transform.SetParent(root.transform, false);
            return go;
        }

        // Generated at the Scene view pivot, facing the Scene camera (yaw only).
        public static GameObject Create(Settings s)
        {
            GameObject root = Build();
            SceneView view = SceneView.lastActiveSceneView;
            if (view != null)
            {
                Vector3 f = view.camera.transform.forward; f.y = 0f;
                root.transform.SetPositionAndRotation(view.pivot, Quaternion.LookRotation(f.sqrMagnitude > 0.001f ? f.normalized : Vector3.forward));
            }
            Apply(root, s, false);
            Undo.RegisterCreatedObjectUndo(root, "Credit Board を生成");
            return root;
        }

        // Updates only the board's children and size; the root Transform's position/rotation/scale stay as placed.
        // Boards made by the first version (no Divider) get one added here.
        public static void Apply(GameObject root, Settings s, bool undo)
        {
            if (root.transform.Find("Divider") == null)
            {
                GameObject d = Child(root, "Divider", typeof(Image));
                d.transform.SetSiblingIndex(root.transform.Find("Body").GetSiblingIndex());
                if (undo) Undo.RegisterCreatedObjectUndo(d, "Credit Board を更新");
            }
            var rt = (RectTransform)root.transform;
            var frame = root.transform.Find("Frame").GetComponent<Image>();
            var back = root.transform.Find("Background").GetComponent<Image>();
            var title = root.transform.Find("Title").GetComponent<TextMeshProUGUI>();
            var divider = root.transform.Find("Divider").GetComponent<Image>();
            var body = root.transform.Find("Body").GetComponent<TextMeshProUGUI>();
            if (undo)
                Undo.RecordObjects(new Object[] { rt, frame, frame.rectTransform, frame.gameObject, back, back.rectTransform, title, title.rectTransform, title.gameObject,
                    divider, divider.rectTransform, divider.gameObject, body, body.rectTransform }, "Credit Board を更新");

            Layout l = Compute(s);
            rt.sizeDelta = l.board;
            Stretch(frame.rectTransform, 0f);
            frame.color = s.frameColor;
            frame.raycastTarget = false;
            frame.gameObject.SetActive(s.frame);
            Stretch(back.rectTransform, Inset(s));
            back.color = s.backColor;
            back.raycastTarget = false;

            // One stack, centred vertically in the board: title, divider, body.
            float y = l.stackH * 0.5f;
            bool hasTitle = HasTitle(s);
            title.gameObject.SetActive(hasTitle);
            title.text = s.title;
            Style(title, s, s.titleSize, s.titleColor);
            Place(title.rectTransform, l.contentW, l.titleH, ref y, hasTitle ? s.gap : 0f, hasTitle);
            bool hasDivider = hasTitle && s.divider;
            divider.gameObject.SetActive(hasDivider);
            divider.color = s.dividerColor;
            divider.raycastTarget = false;
            Place(divider.rectTransform, l.contentW, DividerThickness, ref y, s.gap, hasDivider);
            body.text = s.body;
            Style(body, s, s.fontSize, s.textColor);
            Place(body.rectTransform, l.contentW, l.bodyH, ref y, 0f, true);
            if (undo) foreach (Object o in new Object[] { rt, frame, back, title, divider, body }) EditorUtility.SetDirty(o);
        }

        static void Place(RectTransform r, float w, float h, ref float top, float after, bool used)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(0f, top - h * 0.5f);
            if (used) top -= h + after;
        }

        static void Style(TextMeshProUGUI t, Settings s, float size, Color color)
        {
            if (s.font != null) t.font = s.font;
            t.fontSize = size;
            t.color = color;
            t.richText = false;              // keep the pasted credit exactly as written
            t.parseCtrlCharacters = false;   // a literal "\n" in the credit stays as typed
            t.enableWordWrapping = true;
            t.overflowMode = TextOverflowModes.Overflow;
            t.lineSpacing = s.lineSpacing;
            t.margin = Vector4.zero;
            t.alignment = s.align == 0 ? TextAlignmentOptions.TopLeft : s.align == 2 ? TextAlignmentOptions.TopRight : TextAlignmentOptions.Top;
            t.raycastTarget = false;
        }

        static void Stretch(RectTransform r, float inset)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.pivot = new Vector2(0.5f, 0.5f);
            r.offsetMin = new Vector2(inset, inset);
            r.offsetMax = new Vector2(-inset, -inset);
        }

        // Works for both layouts: v1 boards (title/body stretched over fixed areas) and v2 stacks.
        public static Settings Read(GameObject root)
        {
            var frame = root.transform.Find("Frame").GetComponent<Image>();
            var back = root.transform.Find("Background").GetComponent<Image>();
            var title = root.transform.Find("Title").GetComponent<TextMeshProUGUI>();
            var body = root.transform.Find("Body").GetComponent<TextMeshProUGUI>();
            Transform dividerT = root.transform.Find("Divider");
            var divider = dividerT != null ? dividerT.GetComponent<Image>() : null;
            var rt = (RectTransform)root.transform;
            var s = new Settings
            {
                title = title.text, showTitle = title.gameObject.activeSelf, body = body.text, font = body.font,
                fontSize = body.fontSize, textColor = body.color, titleSize = title.fontSize, titleColor = title.color,
                backColor = back.color, frame = frame.gameObject.activeSelf, frameColor = frame.color, lineSpacing = body.lineSpacing,
                divider = divider != null && divider.gameObject.activeSelf,
                align = body.alignment == TextAlignmentOptions.TopLeft || body.alignment == TextAlignmentOptions.Left ? 0
                    : body.alignment == TextAlignmentOptions.TopRight || body.alignment == TextAlignmentOptions.Right ? 2 : 1,
                width = rt.sizeDelta.x, height = rt.sizeDelta.y
            };
            if (divider != null) s.dividerColor = divider.color;
            float inset = back.rectTransform.offsetMin.x;
            if (s.frame) s.frameWidth = inset;
            Rect bodyRect = LocalRect(rt, body.rectTransform);
            s.padding = Mathf.Max(0f, bodyRect.xMin - (-rt.sizeDelta.x * 0.5f) - inset);
            if (s.showTitle)
            {
                Rect titleRect = LocalRect(rt, title.rectTransform);
                float space = titleRect.yMin - bodyRect.yMax;
                s.gap = Mathf.Clamp(s.divider ? (space - DividerThickness) * 0.5f : space, 0f, 100f);
            }
            if (divider == null) s.gap = 12f; // v1 boards had no stack gap to read
            s.maxWidth = Mathf.Max(900f, s.width);
            // Auto mode when the board is exactly the size auto layout would give.
            s.autoSize = true;
            Vector2 auto = Compute(s).board;
            s.autoSize = Mathf.Abs(auto.x - s.width) < 1f && Mathf.Abs(auto.y - s.height) < 1f;
            return s;
        }

        static Rect LocalRect(RectTransform root, RectTransform child)
        {
            var c = new Vector3[4];
            child.GetWorldCorners(c);
            Vector3 a = root.InverseTransformPoint(c[0]), b = root.InverseTransformPoint(c[2]);
            return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
        }
    }
}
