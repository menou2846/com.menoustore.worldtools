using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Components;

namespace MenoStore.CreditManager
{
    // One "product unit": every dependency under the same root folder, deduplicated by GUID.
    public class AssetGroup
    {
        public string rootPath;
        public string folderGuid;
        public List<string> assetGuids = new List<string>();
        public List<string> licenseCandidates = new List<string>();
    }

    public class FoundPedestal
    {
        public string hierarchyPath;
        public string blueprintId;
        public string name;
    }

    public class ScanResult
    {
        public string scenePath;
        public string sceneGuid;
        public DateTime scannedAt;
        public List<AssetGroup> groups = new List<AssetGroup>();
        public List<FoundPedestal> pedestals = new List<FoundPedestal>();
        public bool pedestalsScanned;
    }

    public enum ExportScope { 全体, 個別, 必須のみ }
    public enum ExportFormat { Text, Markdown, CSV, JSON }

    // JSON exchange format. Enums are written as their names so the file stays readable.
    [Serializable] public class JsonProduct
    {
        public string id, author, productName, url, termsUrl, creditText, confirmedDate, notes;
        public string credit, worldUse, pedestalUse, publicUse;
        public List<string> folderGuids = new List<string>();
    }
    [Serializable] public class JsonCreditFile
    {
        public string schema;
        public string generatedAt;
        public string scene;
        public List<JsonProduct> products = new List<JsonProduct>();
        public List<PedestalEntry> pedestals = new List<PedestalEntry>();
        public List<string> warnings = new List<string>();
    }

    public class DiffLine
    {
        public string kind; // 追加 / 変更 / JSONにない
        public string productId;
        public string text;
    }

    public static class MenoCreditCore
    {
        public const string Schema = "menou-credit-v1";
        static readonly Regex LicenseName = new Regex(@"readme|license|licence|terms|copying|利用規約|規約|ライセンス|お読みください|はじめに", RegexOptions.IgnoreCase);
        static readonly string[] LicenseExt = { ".txt", ".md", ".pdf", ".html", ".htm", ".url", "" };

        // ---------- scan (manual only, read only) ----------

        public static ScanResult Scan(string scenePath, MenoCreditDatabase db)
        {
            var result = new ScanResult { scenePath = scenePath, sceneGuid = AssetDatabase.AssetPathToGUID(scenePath), scannedAt = DateTime.Now };
            var split = db != null ? db.splitFolderGuids : new List<string>();
            var byRoot = new Dictionary<string, AssetGroup>();
            foreach (string path in AssetDatabase.GetDependencies(scenePath, true).Distinct())
            {
                if (path == scenePath) continue;
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid)) continue;
                string root = GroupRoot(path, split);
                if (!byRoot.TryGetValue(root, out AssetGroup g))
                {
                    g = new AssetGroup { rootPath = root, folderGuid = AssetDatabase.AssetPathToGUID(root) };
                    byRoot.Add(root, g);
                }
                if (!g.assetGuids.Contains(guid)) g.assetGuids.Add(guid);
            }
            foreach (AssetGroup g in byRoot.Values) g.licenseCandidates = FindLicenseCandidates(g.rootPath);
            result.groups = byRoot.Values.OrderBy(g => g.rootPath, StringComparer.Ordinal).ToList();

            Scene scene = SceneManager.GetSceneByPath(scenePath);
            if (scene.IsValid() && scene.isLoaded)
            {
                result.pedestalsScanned = true;
                foreach (GameObject rootGo in scene.GetRootGameObjects())
                foreach (VRCAvatarPedestal p in rootGo.GetComponentsInChildren<VRCAvatarPedestal>(true))
                    result.pedestals.Add(new FoundPedestal { hierarchyPath = HierarchyPath(p.transform), blueprintId = p.blueprintId ?? "", name = p.gameObject.name });
            }
            return result;
        }

        // Assets/<A>/... groups by A; a split folder groups one level deeper. Packages group by package.
        public static string GroupRoot(string path, List<string> splitFolderGuids)
        {
            string[] parts = path.Split('/');
            if (parts.Length < 3) return parts[0];
            string root = parts[0] + "/" + parts[1];
            if (parts[0] == "Assets" && parts.Length > 3 && splitFolderGuids != null
                && splitFolderGuids.Contains(AssetDatabase.AssetPathToGUID(root)))
                root += "/" + parts[2];
            return root;
        }

        // Candidates only: file names that look like README / license. Contents are never interpreted.
        public static List<string> FindLicenseCandidates(string root)
        {
            var list = new List<string>();
            string full = ToFullPath(root);
            if (full == null || !Directory.Exists(full)) return list;
            try
            {
                // Files directly under Assets must not pull in every product's README.
                SearchOption depth = root == "Assets" ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories;
                foreach (string f in Directory.EnumerateFiles(full, "*", depth))
                {
                    if (f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (!LicenseName.IsMatch(name) || !LicenseExt.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
                    list.Add(root + f.Substring(full.Length).Replace('\\', '/'));
                    if (list.Count >= 8) break;
                }
            }
            catch (Exception) { }
            return list;
        }

        static string ToFullPath(string root)
        {
            if (root.StartsWith("Packages/"))
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(root);
                return info != null ? info.resolvedPath : null;
            }
            return Path.GetFullPath(root);
        }

        public static string HierarchyPath(Transform t)
        {
            string path = t.name;
            for (Transform p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        // ---------- warnings ----------

        public static List<string> Warnings(MenoCreditDatabase db, ScanResult scan)
        {
            var w = new List<string>();
            if (db == null) { w.Add("DB未選択：DBを作成または選択してください"); return w; }
            var checkedProducts = new HashSet<string>();
            if (scan != null)
            {
                foreach (AssetGroup g in scan.groups)
                {
                    CreditProduct p = db.FindByFolder(g.folderGuid);
                    if (p == null) w.Add("未登録：" + g.rootPath + "（" + g.assetGuids.Count + "件）");
                    else if (checkedProducts.Add(p.id)) ProductWarnings(p, w);
                }
                foreach (FoundPedestal fp in scan.pedestals)
                {
                    PedestalEntry e = FindPedestal(db, scan, fp);
                    if (e == null || e.links.Count == 0) { w.Add("ペデスタル紐付けなし：" + fp.hierarchyPath); continue; }
                    foreach (PedestalLink l in e.links)
                    {
                        CreditProduct p = db.Find(l.productId);
                        if (p == null) { w.Add("ペデスタルの紐付け先がDBにない：" + fp.hierarchyPath + "（" + l.role + "）"); continue; }
                        if (p.pedestalUse == UsePermission.禁止) w.Add("禁止：ペデスタル利用 " + p.Label + "（" + fp.hierarchyPath + "）");
                        else if (p.pedestalUse == UsePermission.未確認) w.Add("未確認：ペデスタル利用 " + p.Label + "（" + fp.hierarchyPath + "）");
                        if (checkedProducts.Add(p.id)) ProductWarnings(p, w);
                    }
                }
            }
            else foreach (CreditProduct p in db.products) ProductWarnings(p, w);
            // Most serious first: 禁止, then 未確認 and other checks, then 未登録.
            return w.OrderBy(x => x.StartsWith("禁止") ? 0 : x.StartsWith("未登録") ? 2 : 1).ToList();
        }

        static void ProductWarnings(CreditProduct p, List<string> w)
        {
            if (p.worldUse == UsePermission.禁止) w.Add("禁止：ワールド利用 " + p.Label);
            if (p.publicUse == UsePermission.禁止) w.Add("禁止：パブリック利用 " + p.Label);
            if (p.credit == CreditNeed.未確認) w.Add("未確認：表記要否 " + p.Label);
            if (p.worldUse == UsePermission.未確認) w.Add("未確認：ワールド利用 " + p.Label);
            if (p.publicUse == UsePermission.未確認) w.Add("未確認：パブリック利用 " + p.Label);
            if (p.credit == CreditNeed.必須 && string.IsNullOrEmpty(p.creditText)) w.Add("表記必須だが指定表記が空：" + p.Label);
        }

        // Matches by scene + hierarchy path. Blueprint ID is only a fallback for an entry whose
        // recorded path is gone (moved/renamed), since the same avatar often sits on several pedestals.
        public static PedestalEntry FindPedestal(MenoCreditDatabase db, ScanResult scan, FoundPedestal fp)
        {
            PedestalEntry byPath = db.pedestals.Find(e => e.sceneGuid == scan.sceneGuid && e.hierarchyPath == fp.hierarchyPath);
            if (byPath != null || string.IsNullOrEmpty(fp.blueprintId)) return byPath;
            return db.pedestals.Find(e => e.sceneGuid == scan.sceneGuid && e.blueprintId == fp.blueprintId
                && !scan.pedestals.Any(x => x.hierarchyPath == e.hierarchyPath));
        }

        // ---------- export ----------

        public static List<CreditProduct> Select(MenoCreditDatabase db, ScanResult scan, ExportScope scope, HashSet<string> picked)
        {
            IEnumerable<CreditProduct> list = db.products;
            if (scan != null)
            {
                var used = new HashSet<string>();
                foreach (AssetGroup g in scan.groups) { var p = db.FindByFolder(g.folderGuid); if (p != null) used.Add(p.id); }
                foreach (PedestalEntry e in db.pedestals.Where(e => e.sceneGuid == scan.sceneGuid))
                    foreach (PedestalLink l in e.links) used.Add(l.productId);
                list = list.Where(p => used.Contains(p.id));
            }
            if (scope == ExportScope.個別) list = list.Where(p => picked != null && picked.Contains(p.id));
            if (scope == ExportScope.必須のみ) list = list.Where(p => p.credit == CreditNeed.必須);
            return list.OrderBy(p => p.author).ThenBy(p => p.productName).ToList();
        }

        public static string Export(MenoCreditDatabase db, ScanResult scan, List<CreditProduct> list, ExportFormat format, List<string> warnings)
        {
            var sb = new StringBuilder();
            // The visible credit text leaves out products marked 表記不要; CSV/JSON keep every row as data.
            List<CreditProduct> shown = list.Where(p => p.credit != CreditNeed.不要).ToList();
            switch (format)
            {
                case ExportFormat.Text:
                    foreach (CreditProduct p in shown)
                    {
                        sb.AppendLine(string.IsNullOrEmpty(p.creditText) ? p.Label + " / " + p.author : p.creditText);
                        if (!string.IsNullOrEmpty(p.url)) sb.AppendLine(p.url);
                        sb.AppendLine();
                    }
                    break;
                case ExportFormat.Markdown:
                    sb.AppendLine("# クレジット");
                    sb.AppendLine();
                    foreach (CreditProduct p in shown)
                    {
                        sb.AppendLine("- **" + Md(p.Label) + "**（" + Md(p.author) + "）" + (string.IsNullOrEmpty(p.url) ? "" : " " + p.url));
                        if (!string.IsNullOrEmpty(p.creditText)) sb.AppendLine("  - 指定表記：" + Md(p.creditText).Replace("\n", " "));
                    }
                    if (warnings != null && warnings.Count > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("## 警告（公開前に確認）");
                        foreach (string w in warnings) sb.AppendLine("- " + Md(w));
                    }
                    break;
                case ExportFormat.CSV:
                    sb.AppendLine("id,作者,商品名,URL,規約URL,指定表記原文,確認日,表記,ワールド利用,ペデスタル利用,パブリック利用,備考");
                    foreach (CreditProduct p in list)
                        sb.AppendLine(string.Join(",", new[] { p.id, p.author, p.productName, p.url, p.termsUrl, p.creditText, p.confirmedDate,
                            p.credit.ToString(), p.worldUse.ToString(), p.pedestalUse.ToString(), p.publicUse.ToString(), p.notes }.Select(Csv)));
                    break;
                case ExportFormat.JSON:
                    var file = new JsonCreditFile { schema = Schema, generatedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"), scene = scan != null ? scan.scenePath : "" };
                    foreach (CreditProduct p in list) file.products.Add(ToJson(p));
                    var ids = new HashSet<string>(list.Select(p => p.id));
                    foreach (PedestalEntry e in db.pedestals)
                        if ((scan == null || e.sceneGuid == scan.sceneGuid) && e.links.All(l => ids.Contains(l.productId))) file.pedestals.Add(e);
                    if (warnings != null) file.warnings.AddRange(warnings);
                    sb.Append(JsonUtility.ToJson(file, true));
                    break;
            }
            return sb.ToString();
        }

        static string Md(string s) => (s ?? "").Replace("|", "\\|").Replace("*", "\\*");
        static string Csv(string s)
        {
            s = s ?? "";
            return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        static JsonProduct ToJson(CreditProduct p) => new JsonProduct
        {
            id = p.id, author = p.author, productName = p.productName, url = p.url, termsUrl = p.termsUrl, creditText = p.creditText,
            confirmedDate = p.confirmedDate, notes = p.notes, credit = p.credit.ToString(), worldUse = p.worldUse.ToString(),
            pedestalUse = p.pedestalUse.ToString(), publicUse = p.publicUse.ToString(), folderGuids = new List<string>(p.folderGuids)
        };

        // ---------- import (validated) and diff ----------

        // Returns null and fills errors when the file must not be used.
        public static List<CreditProduct> ParseJson(string json, List<string> errors, out JsonCreditFile file)
        {
            file = null;
            try { file = JsonUtility.FromJson<JsonCreditFile>(json); }
            catch (Exception e) { errors.Add("JSONとして読めません：" + e.Message); return null; }
            if (file == null) { errors.Add("JSONが空です"); return null; }
            if (file.schema != Schema) errors.Add("schema が " + Schema + " ではありません（" + file.schema + "）");
            var list = new List<CreditProduct>();
            var seen = new HashSet<string>();
            for (int i = 0; i < (file.products?.Count ?? 0); i++)
            {
                JsonProduct j = file.products[i];
                string at = "products[" + i + "]";
                if (string.IsNullOrEmpty(j.id)) { errors.Add(at + "：id が空"); continue; }
                if (!seen.Add(j.id)) errors.Add(at + "：id が重複 " + j.id);
                if (string.IsNullOrEmpty(j.productName) && string.IsNullOrEmpty(j.author)) errors.Add(at + "：作者と商品名が両方空");
                var p = new CreditProduct
                {
                    id = j.id, author = j.author ?? "", productName = j.productName ?? "", url = j.url ?? "", termsUrl = j.termsUrl ?? "",
                    creditText = j.creditText ?? "", confirmedDate = j.confirmedDate ?? "", notes = j.notes ?? "",
                    folderGuids = j.folderGuids ?? new List<string>()
                };
                p.credit = ParseEnum<CreditNeed>(j.credit, at + ".credit", errors);
                p.worldUse = ParseEnum<UsePermission>(j.worldUse, at + ".worldUse", errors);
                p.pedestalUse = ParseEnum<UsePermission>(j.pedestalUse, at + ".pedestalUse", errors);
                p.publicUse = ParseEnum<UsePermission>(j.publicUse, at + ".publicUse", errors);
                if (!string.IsNullOrEmpty(p.confirmedDate) && !DateTime.TryParse(p.confirmedDate, out _)) errors.Add(at + "：確認日が日付ではありません " + p.confirmedDate);
                list.Add(p);
            }
            foreach (PedestalEntry e in file.pedestals ?? new List<PedestalEntry>())
                foreach (PedestalLink l in e.links)
                    if (!seen.Contains(l.productId)) errors.Add("ペデスタル " + e.hierarchyPath + " の紐付け先 " + l.productId + " が products にない");
            return errors.Count == 0 ? list : null;
        }

        static T ParseEnum<T>(string s, string at, List<string> errors) where T : struct
        {
            if (Enum.TryParse(s, out T v) && Enum.IsDefined(typeof(T), v)) return v;
            errors.Add(at + "：不明な値 " + s);
            return default;
        }

        public static List<DiffLine> Diff(MenoCreditDatabase db, List<CreditProduct> incoming)
        {
            var lines = new List<DiffLine>();
            foreach (CreditProduct n in incoming)
            {
                CreditProduct o = db.Find(n.id);
                if (o == null) { lines.Add(new DiffLine { kind = "追加", productId = n.id, text = n.Label + "（" + n.author + "）" }); continue; }
                var changed = new List<string>();
                void Cmp(string name, string a, string b) { if ((a ?? "") != (b ?? "")) changed.Add(name + "「" + a + "」→「" + b + "」"); }
                Cmp("作者", o.author, n.author); Cmp("商品名", o.productName, n.productName); Cmp("URL", o.url, n.url);
                Cmp("規約URL", o.termsUrl, n.termsUrl); Cmp("指定表記", o.creditText, n.creditText); Cmp("確認日", o.confirmedDate, n.confirmedDate);
                Cmp("備考", o.notes, n.notes); Cmp("表記", o.credit.ToString(), n.credit.ToString());
                Cmp("ワールド", o.worldUse.ToString(), n.worldUse.ToString()); Cmp("ペデスタル", o.pedestalUse.ToString(), n.pedestalUse.ToString());
                Cmp("パブリック", o.publicUse.ToString(), n.publicUse.ToString());
                Cmp("フォルダ", string.Join(";", o.folderGuids), string.Join(";", n.folderGuids));
                if (changed.Count > 0) lines.Add(new DiffLine { kind = "変更", productId = n.id, text = n.Label + "：" + string.Join(" / ", changed) });
            }
            var ids = new HashSet<string>(incoming.Select(p => p.id));
            foreach (CreditProduct o in db.products)
                if (!ids.Contains(o.id)) lines.Add(new DiffLine { kind = "JSONにない", productId = o.id, text = o.Label + "（DBには残します）" });
            return lines;
        }

        // Adds and updates only; never deletes DB entries.
        public static void Apply(MenoCreditDatabase db, List<CreditProduct> incoming, List<PedestalEntry> pedestals)
        {
            foreach (CreditProduct n in incoming)
            {
                int i = db.products.FindIndex(p => p.id == n.id);
                if (i < 0) db.products.Add(n); else db.products[i] = n;
            }
            if (pedestals != null)
                foreach (PedestalEntry e in pedestals)
                {
                    int i = db.pedestals.FindIndex(x => x.sceneGuid == e.sceneGuid && x.hierarchyPath == e.hierarchyPath);
                    if (i < 0) db.pedestals.Add(e); else db.pedestals[i] = e;
                }
        }
    }
}
