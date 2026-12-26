using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MenoStore.CreditManager
{
    // Editor only. Reads the scene and assets, writes only to the Credit DB asset the user
    // chose and to export files the user saves. No network access; scans run only on click.
    public class MenoCreditManagerWindow : EditorWindow
    {
        const string PrefDb = "MenoCreditManager.DbGuid";
        static readonly string[] Tabs = { "Dashboard", "素材", "ペデスタル", "DB", "出力", "差分" };
        static readonly string[] Roles = { "本体", "衣装", "髪", "アクセ", "テクスチャ", "ギミック", "その他" };

        MenoCreditDatabase db;
        SceneAsset sceneAsset;
        ScanResult scan;
        List<string> warnings = new List<string>();
        int tab;
        Vector2 scroll, listScroll;
        int selected = -1;
        ExportScope scope;
        ExportFormat format;
        readonly HashSet<string> picked = new HashSet<string>();
        string output = "";
        string importPath = "";
        List<string> importErrors = new List<string>();
        List<CreditProduct> incoming;
        JsonCreditFile incomingFile;
        List<DiffLine> diff;

        [MenuItem("Meno Tools/Credit/Credit Manager")]
        public static void Open() => GetWindow<MenoCreditManagerWindow>("Credit Manager");

        void OnEnable()
        {
            string guid = EditorPrefs.GetString(PrefDb, "");
            if (!string.IsNullOrEmpty(guid)) db = AssetDatabase.LoadAssetAtPath<MenoCreditDatabase>(AssetDatabase.GUIDToAssetPath(guid));
            if (sceneAsset == null) sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(EditorSceneManager.GetActiveScene().path);
        }

        void OnGUI()
        {
            DrawHeader();
            tab = GUILayout.Toolbar(tab, Tabs, GUILayout.Height(24));
            EditorGUILayout.Space(4);
            switch (tab)
            {
                case 0: DrawDashboard(); break;
                case 1: DrawAssets(); break;
                case 2: DrawPedestals(); break;
                case 3: DrawDatabase(); break;
                case 4: DrawExport(); break;
                case 5: DrawDiff(); break;
            }
        }

        void DrawHeader()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                db = (MenoCreditDatabase)EditorGUILayout.ObjectField("クレジットDB", db, typeof(MenoCreditDatabase), false);
                if (EditorGUI.EndChangeCheck()) RememberDb();
                if (GUILayout.Button("新規作成…", GUILayout.Width(80))) CreateDb();
                using (new EditorGUI.DisabledScope(db == null || !EditorUtility.IsDirty(db)))
                    if (GUILayout.Button(db != null && EditorUtility.IsDirty(db) ? "DBを保存 *" : "DBを保存", GUILayout.Width(90)))
                        AssetDatabase.SaveAssetIfDirty(db);
            }
            sceneAsset = (SceneAsset)EditorGUILayout.ObjectField("対象Scene", sceneAsset, typeof(SceneAsset), false);
        }

        void RememberDb() => EditorPrefs.SetString(PrefDb, db != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(db)) : "");

        void CreateDb()
        {
            string path = EditorUtility.SaveFilePanelInProject("クレジットDBを作成", "MenoCreditDatabase", "asset", "保存先を選んでください");
            if (string.IsNullOrEmpty(path)) return;
            db = CreateInstance<MenoCreditDatabase>();
            AssetDatabase.CreateAsset(db, path);
            AssetDatabase.SaveAssetIfDirty(db);
            RememberDb();
        }

        void Edit(string what)
        {
            Undo.RecordObject(db, what);
            EditorUtility.SetDirty(db);
        }

        // ---------- Dashboard ----------

        void DrawDashboard()
        {
            using (new EditorGUI.DisabledScope(sceneAsset == null))
                if (GUILayout.Button("スキャン（読み取りのみ）", GUILayout.Height(30))) RunScan();
            EditorGUILayout.HelpBox("スキャンはボタンを押したときだけ実行します。Scene と素材は変更しません。外部通信はしません。", MessageType.None);
            if (scan == null) { EditorGUILayout.LabelField("まだスキャンしていません。"); return; }

            int registered = db == null ? 0 : scan.groups.Count(g => db.FindByFolder(g.folderGuid) != null);
            EditorGUILayout.LabelField("スキャン", scan.scenePath + "　" + scan.scannedAt.ToString("yyyy-MM-dd HH:mm"));
            EditorGUILayout.LabelField("参照素材（商品単位）", scan.groups.Count + " グループ ／ 参照アセット " + scan.groups.Sum(g => g.assetGuids.Count) + " 件（GUIDで重複排除）");
            EditorGUILayout.LabelField("登録済み ／ 未登録", registered + " ／ " + (scan.groups.Count - registered));
            EditorGUILayout.LabelField("アバターペデスタル", scan.pedestalsScanned ? scan.pedestals.Count + " 台" : "Scene が開かれていないため未検出");
            EditorGUILayout.LabelField("DBの商品", db == null ? "-" : db.products.Count + " 件");
            DrawWarnings();
        }

        void RunScan()
        {
            string path = AssetDatabase.GetAssetPath(sceneAsset);
            EditorUtility.DisplayProgressBar("Credit Manager", "参照を集計しています…", 0.5f);
            try { scan = MenoCreditCore.Scan(path, db); }
            finally { EditorUtility.ClearProgressBar(); }
            RefreshWarnings();
            Repaint();
        }

        void RefreshWarnings() => warnings = MenoCreditCore.Warnings(db, scan);

        void DrawWarnings()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("警告 " + warnings.Count + " 件", EditorStyles.boldLabel);
            if (GUILayout.Button("警告を更新", GUILayout.Width(100))) RefreshWarnings();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (string w in warnings)
                EditorGUILayout.HelpBox(w, w.StartsWith("禁止") ? MessageType.Error : MessageType.Warning);
            EditorGUILayout.EndScrollView();
        }

        // ---------- 素材 ----------

        void DrawAssets()
        {
            if (scan == null) { EditorGUILayout.HelpBox("Dashboard でスキャンしてください。", MessageType.Info); return; }
            if (db == null) { EditorGUILayout.HelpBox("登録するには DB を作成または選択してください。", MessageType.Info); }
            EditorGUILayout.HelpBox("README / LICENSE 等は「候補」です。内容は自動判定しません。規約は必ず本人が確認して DB に記入してください。", MessageType.None);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (AssetGroup g in scan.groups)
            {
                CreditProduct p = db != null ? db.FindByFolder(g.folderGuid) : null;
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(g.rootPath, EditorStyles.linkLabel)) Ping(g.rootPath);
                        GUILayout.FlexibleSpace();
                        GUILayout.Label(g.assetGuids.Count + " 件", GUILayout.Width(60));
                        GUILayout.Label(p != null ? "登録：" + p.Label : "未登録", p != null ? EditorStyles.boldLabel : EditorStyles.label, GUILayout.Width(220));
                    }
                    foreach (string c in g.licenseCandidates)
                        if (GUILayout.Button("候補：" + c, EditorStyles.miniLabel)) Ping(c);
                    if (db == null) continue;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (p == null)
                        {
                            if (GUILayout.Button("新しい商品として登録", GUILayout.Width(150)))
                            {
                                Edit("商品を登録");
                                var np = new CreditProduct { productName = Path.GetFileName(g.rootPath) };
                                np.folderGuids.Add(g.folderGuid);
                                db.products.Add(np);
                                selected = db.products.Count - 1;
                                RefreshWarnings();
                            }
                            int pick = EditorGUILayout.Popup("既存商品に追加", -1, db.products.Select(x => x.Label + "（" + x.author + "）").ToArray());
                            if (pick >= 0) { Edit("フォルダを紐付け"); db.products[pick].folderGuids.Add(g.folderGuid); RefreshWarnings(); }
                        }
                        else
                        {
                            if (GUILayout.Button("DBで開く", GUILayout.Width(80))) { selected = db.products.IndexOf(p); tab = 3; }
                            if (GUILayout.Button("紐付け解除", GUILayout.Width(80))) { Edit("紐付け解除"); p.folderGuids.Remove(g.folderGuid); RefreshWarnings(); }
                        }
                        GUILayout.FlexibleSpace();
                        string top = TopFolder(g.rootPath);
                        if (top != null)
                        {
                            string topGuid = AssetDatabase.AssetPathToGUID(top);
                            bool split = db.splitFolderGuids.Contains(topGuid);
                            bool now = GUILayout.Toggle(split, "中の商品フォルダごとに分ける", GUILayout.Width(190));
                            if (now != split)
                            {
                                Edit("分割設定");
                                if (now) db.splitFolderGuids.Add(topGuid); else db.splitFolderGuids.Remove(topGuid);
                                EditorApplication.delayCall += RunScan;
                            }
                        }
                    }
                }
            }
            EditorGUILayout.EndScrollView();
        }

        static string TopFolder(string root)
        {
            string[] parts = root.Split('/');
            return parts.Length >= 2 && parts[0] == "Assets" ? parts[0] + "/" + parts[1] : null;
        }

        static void Ping(string path)
        {
            UnityEngine.Object o = AssetDatabase.LoadMainAssetAtPath(path);
            if (o != null) EditorGUIUtility.PingObject(o);
        }

        // ---------- ペデスタル ----------

        void DrawPedestals()
        {
            EditorGUILayout.HelpBox("Blueprint ID からアバターの構成（使用素材）は取得できません（外部通信なし）。本体・衣装・髪・アクセ等は手動で紐付けてください。", MessageType.Info);
            if (scan == null) { EditorGUILayout.HelpBox("Dashboard でスキャンしてください。", MessageType.Info); return; }
            if (!scan.pedestalsScanned) { EditorGUILayout.HelpBox("ペデスタル検出には対象 Scene を開いた状態でスキャンしてください。", MessageType.Warning); return; }
            if (db == null) { EditorGUILayout.HelpBox("紐付けには DB を作成または選択してください。", MessageType.Info); }
            string[] productNames = db == null ? new string[0] : db.products.Select(x => x.Label + "（" + x.author + "）").ToArray();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (FoundPedestal fp in scan.pedestals)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(fp.name, EditorStyles.boldLabel);
                    EditorGUILayout.SelectableLabel("Hierarchy: " + fp.hierarchyPath, GUILayout.Height(16));
                    EditorGUILayout.SelectableLabel("Blueprint ID: " + (string.IsNullOrEmpty(fp.blueprintId) ? "（未設定）" : fp.blueprintId), GUILayout.Height(16));
                    if (db == null) continue;
                    PedestalEntry e = MenoCreditCore.FindPedestal(db, scan, fp);
                    if (e == null)
                    {
                        if (GUILayout.Button("DBに登録して紐付けを始める", GUILayout.Width(200)))
                        {
                            Edit("ペデスタル登録");
                            db.pedestals.Add(new PedestalEntry { sceneGuid = scan.sceneGuid, hierarchyPath = fp.hierarchyPath, blueprintId = fp.blueprintId, label = fp.name });
                            RefreshWarnings();
                        }
                        continue;
                    }
                    if (e.hierarchyPath != fp.hierarchyPath || e.blueprintId != fp.blueprintId)
                    {
                        EditorGUILayout.HelpBox("DBの記録と Hierarchy / Blueprint ID が違います（移動・差し替え？）", MessageType.Warning);
                        if (GUILayout.Button("現在の値でDBを更新", GUILayout.Width(160))) { Edit("ペデスタル更新"); e.hierarchyPath = fp.hierarchyPath; e.blueprintId = fp.blueprintId; }
                    }
                    for (int i = 0; i < e.links.Count; i++)
                    {
                        PedestalLink l = e.links[i];
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            int r = Array.IndexOf(Roles, l.role);
                            int nr = EditorGUILayout.Popup(r < 0 ? Roles.Length - 1 : r, Roles, GUILayout.Width(90));
                            if (nr != r) { Edit("役割"); l.role = Roles[nr]; }
                            int pi = db.products.FindIndex(x => x.id == l.productId);
                            int npi = EditorGUILayout.Popup(pi, productNames);
                            if (npi != pi) { Edit("紐付け商品"); l.productId = db.products[npi].id; RefreshWarnings(); }
                            if (pi < 0) GUILayout.Label("（未選択/DBにない）", GUILayout.Width(110));
                            if (GUILayout.Button("×", GUILayout.Width(24))) { Edit("紐付け削除"); e.links.RemoveAt(i--); RefreshWarnings(); }
                        }
                    }
                    if (GUILayout.Button("＋ 素材を紐付け", GUILayout.Width(120))) { Edit("紐付け追加"); e.links.Add(new PedestalLink()); }
                }
            }
            if (db != null)
            {
                var missing = db.pedestals.Where(e => e.sceneGuid == scan.sceneGuid && !scan.pedestals.Any(fp => MenoCreditCore.FindPedestal(db, scan, fp) == e)).ToList();
                foreach (PedestalEntry e in missing)
                    EditorGUILayout.HelpBox("DBにあるが Scene に見つからないペデスタル：" + e.hierarchyPath + "（DBからは消しません）", MessageType.Warning);
            }
            EditorGUILayout.EndScrollView();
        }

        // ---------- DB ----------

        void DrawDatabase()
        {
            if (db == null) { EditorGUILayout.HelpBox("「新規作成…」で DB を作成するか、既存の DB を選んでください。", MessageType.Info); return; }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(240)))
                {
                    if (GUILayout.Button("＋ 商品を追加")) { Edit("商品追加"); db.products.Add(new CreditProduct()); selected = db.products.Count - 1; }
                    listScroll = EditorGUILayout.BeginScrollView(listScroll);
                    for (int i = 0; i < db.products.Count; i++)
                    {
                        CreditProduct p = db.products[i];
                        bool on = GUILayout.Toggle(i == selected, p.Label + "\n" + p.author, "Button", GUILayout.Height(34));
                        if (on) selected = i;
                    }
                    EditorGUILayout.EndScrollView();
                }
                using (new EditorGUILayout.VerticalScope())
                {
                    if (selected < 0 || selected >= db.products.Count) { EditorGUILayout.LabelField("左の一覧から商品を選んでください。"); return; }
                    CreditProduct p = db.products[selected];
                    scroll = EditorGUILayout.BeginScrollView(scroll);
                    EditorGUI.BeginChangeCheck();
                    string author = EditorGUILayout.TextField("作者", p.author);
                    string name = EditorGUILayout.TextField("商品名", p.productName);
                    string url = EditorGUILayout.TextField("商品URL", p.url);
                    string terms = EditorGUILayout.TextField("規約URL", p.termsUrl);
                    EditorGUILayout.LabelField("指定表記（原文のまま）");
                    string text = EditorGUILayout.TextArea(p.creditText, GUILayout.MinHeight(48));
                    string date = EditorGUILayout.TextField("確認日 (yyyy-MM-dd)", p.confirmedDate);
                    CreditNeed credit = (CreditNeed)EditorGUILayout.EnumPopup("表記", p.credit);
                    UsePermission world = (UsePermission)EditorGUILayout.EnumPopup("ワールド利用", p.worldUse);
                    UsePermission ped = (UsePermission)EditorGUILayout.EnumPopup("ペデスタル利用", p.pedestalUse);
                    UsePermission pub = (UsePermission)EditorGUILayout.EnumPopup("パブリック利用", p.publicUse);
                    EditorGUILayout.LabelField("備考（条件付きの条件など）");
                    string notes = EditorGUILayout.TextArea(p.notes, GUILayout.MinHeight(48));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Edit("商品編集");
                        p.author = author; p.productName = name; p.url = url; p.termsUrl = terms; p.creditText = text; p.confirmedDate = date;
                        p.credit = credit; p.worldUse = world; p.pedestalUse = ped; p.publicUse = pub; p.notes = notes;
                        RefreshWarnings();
                    }
                    if (GUILayout.Button("今日の日付を確認日に", GUILayout.Width(160))) { Edit("確認日"); p.confirmedDate = DateTime.Now.ToString("yyyy-MM-dd"); }
                    EditorGUILayout.Space(4);
                    EditorGUILayout.LabelField("紐付いたフォルダ", EditorStyles.boldLabel);
                    foreach (string g in p.folderGuids.ToArray())
                    {
                        string path = AssetDatabase.GUIDToAssetPath(g);
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (GUILayout.Button(string.IsNullOrEmpty(path) ? "（見つからない GUID " + g + "）" : path, EditorStyles.linkLabel)) Ping(path);
                            if (GUILayout.Button("×", GUILayout.Width(24))) { Edit("フォルダ解除"); p.folderGuids.Remove(g); }
                        }
                    }
                    EditorGUILayout.Space(8);
                    if (GUILayout.Button("この商品を削除", GUILayout.Width(120))
                        && EditorUtility.DisplayDialog("商品を削除", p.Label + " を DB から削除しますか？（ペデスタルの紐付けは「DBにない」警告になります）", "削除", "やめる"))
                    {
                        Edit("商品削除"); db.products.RemoveAt(selected); selected = -1; RefreshWarnings();
                    }
                    EditorGUILayout.EndScrollView();
                }
            }
        }

        // ---------- 出力 ----------

        void DrawExport()
        {
            if (db == null) { EditorGUILayout.HelpBox("DB を選んでください。", MessageType.Info); return; }
            EditorGUILayout.HelpBox(scan != null ? "対象：スキャンした Scene で使われている商品（素材＋ペデスタル紐付け）" : "スキャン未実行のため、DB の全商品が対象です。", MessageType.None);
            scope = (ExportScope)EditorGUILayout.EnumPopup("範囲", scope);
            format = (ExportFormat)EditorGUILayout.EnumPopup("形式", format);
            List<CreditProduct> candidates = MenoCreditCore.Select(db, scan, ExportScope.全体, null);
            if (scope == ExportScope.個別)
            {
                listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.MaxHeight(140));
                foreach (CreditProduct p in candidates)
                {
                    bool on = picked.Contains(p.id);
                    if (EditorGUILayout.ToggleLeft(p.Label + "（" + p.author + "）", on) != on) { if (on) picked.Remove(p.id); else picked.Add(p.id); }
                }
                EditorGUILayout.EndScrollView();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("生成", GUILayout.Height(26)))
                {
                    RefreshWarnings();
                    output = MenoCreditCore.Export(db, scan, MenoCreditCore.Select(db, scan, scope, picked), format, warnings);
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(output)))
                {
                    if (GUILayout.Button("コピー", GUILayout.Height(26))) EditorGUIUtility.systemCopyBuffer = output;
                    if (GUILayout.Button("ファイルに保存…", GUILayout.Height(26))) SaveOutput();
                }
            }
            int blocking = warnings.Count(w => w.StartsWith("禁止") || w.StartsWith("未登録") || w.StartsWith("未確認"));
            if (blocking > 0) EditorGUILayout.HelpBox("未登録・禁止・未確認が " + blocking + " 件あります（Dashboard で確認）。出力は可能ですが、公開前に解消してください。", MessageType.Warning);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.TextArea(output, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        void SaveOutput()
        {
            string ext = format == ExportFormat.Text ? "txt" : format == ExportFormat.Markdown ? "md" : format == ExportFormat.CSV ? "csv" : "json";
            string path = EditorUtility.SaveFilePanel("出力を保存", "", "credits." + ext, ext);
            if (string.IsNullOrEmpty(path)) return;
            // CSV gets a BOM so Excel opens Japanese correctly.
            File.WriteAllText(path, output, new System.Text.UTF8Encoding(format == ExportFormat.CSV));
        }

        // ---------- 差分 ----------

        void DrawDiff()
        {
            if (db == null) { EditorGUILayout.HelpBox("DB を選んでください。", MessageType.Info); return; }
            EditorGUILayout.HelpBox("このツールで出力した JSON を検証して読み込み、DB との差分を表示します。反映は追加・更新のみで、DB の商品は削除しません。", MessageType.None);
            if (GUILayout.Button("JSON を開く…", GUILayout.Width(120)))
            {
                string path = EditorUtility.OpenFilePanel("JSON を開く", "", "json");
                if (!string.IsNullOrEmpty(path)) LoadJson(path);
            }
            if (!string.IsNullOrEmpty(importPath)) EditorGUILayout.LabelField("ファイル", importPath);
            foreach (string e in importErrors) EditorGUILayout.HelpBox(e, MessageType.Error);
            if (incoming == null) return;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (diff.Count == 0) EditorGUILayout.LabelField("差分はありません。");
            foreach (DiffLine d in diff)
                EditorGUILayout.HelpBox("[" + d.kind + "] " + d.text, d.kind == "変更" ? MessageType.Warning : MessageType.Info);
            EditorGUILayout.EndScrollView();
            using (new EditorGUI.DisabledScope(!diff.Any(d => d.kind != "JSONにない")))
                if (GUILayout.Button("DBに反映（追加・更新のみ）", GUILayout.Height(26))
                    && EditorUtility.DisplayDialog("DBに反映", "追加 " + diff.Count(d => d.kind == "追加") + " 件、更新 " + diff.Count(d => d.kind == "変更") + " 件を反映します。", "反映", "やめる"))
                {
                    Edit("JSONを反映");
                    MenoCreditCore.Apply(db, incoming, incomingFile.pedestals);
                    diff = MenoCreditCore.Diff(db, incoming);
                    RefreshWarnings();
                }
        }

        void LoadJson(string path)
        {
            importPath = path;
            importErrors = new List<string>();
            incoming = MenoCreditCore.ParseJson(File.ReadAllText(path), importErrors, out incomingFile);
            diff = incoming != null ? MenoCreditCore.Diff(db, incoming) : null;
        }
    }
}
