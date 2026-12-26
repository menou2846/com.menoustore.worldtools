using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Meno.TriggerFloorGuide.EditorTools
{
    // Keeps floor guides in step with their BoxCollider. Runs only on edit/undo events, and only rebuilds when the signature changes.
    [InitializeOnLoad]
    public static class TriggerFloorGuideSync
    {
        public const string MatPath = "Packages/com.menoustore.stagecameratrigger/FloorGuide/M_TriggerFloorGuide.mat";
        public const string IconMatPath = "Packages/com.menoustore.stagecameratrigger/FloorGuide/M_TriggerFloorGuide_Icon.mat";
        public const string LabelMatPath = "Packages/com.menoustore.stagecameratrigger/FloorGuide/M_TriggerFloorGuide_Label.mat";
        public const string DefaultText = "舞台カメラ視聴エリア\n<size=58%>この範囲に入ると映像が表示されます</size>";
        static readonly Color TextColor = new Color(1f, 0.96f, 0.86f, 1f);
        const float TextH = 0.6f, IconW = 0.44f, IconH = 0.25f;
        static bool queued;
        static readonly System.Reflection.MethodInfo IntersectRayMesh = typeof(HandleUtility).GetMethod("IntersectRayMesh", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);

        static TriggerFloorGuideSync()
        {
            ObjectChangeEvents.changesPublished += (ref ObjectChangeEventStream s) => Queue();
            Undo.undoRedoPerformed += Queue;
            TriggerFloorGuideLink.Changed += Queue;
            Queue();
        }

        static void Queue()
        {
            if (queued) return;
            queued = true;
            EditorApplication.delayCall += () => { queued = false; SyncAll(false); };
        }

        [MenuItem("Meno Tools/Stage Camera/床ガイドをすべて作り直す")]
        static void RebuildAllMenu() => SyncAll(true);

        [MenuItem("Meno Tools/Stage Camera/選択したトリガーに床ガイドを付ける")]
        static void AddMenu()
        {
            var bc = Selection.activeGameObject ? Selection.activeGameObject.GetComponent<BoxCollider>() : null;
            if (!bc) { Debug.LogWarning("[TriggerFloorGuide] BoxCollider を選択してください"); return; }
            Selection.activeObject = Create(bc, bc.transform.parent ? bc.transform.parent.parent : null, null, DefaultText).gameObject;
        }

        public static void SyncAll(bool force)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var seen = new HashSet<BoxCollider>();
            foreach (var l in TriggerFloorGuideLink.All.ToArray())
            {
                if (!l) continue;
                if (l.target && !seen.Add(l.target)) Debug.LogWarning("[TriggerFloorGuide] 同じColliderに複数のガイドがあります: " + l.target.name, l);
                Sync(l, force);
            }
        }

        public static TriggerFloorGuideLink Create(BoxCollider bc, Transform parent, Transform monitor, string text)
        {
            var existing = TriggerFloorGuideLink.All.FirstOrDefault(x => x && x.target == bc);
            if (existing) return existing;
            var go = new GameObject((bc.transform.parent ? bc.transform.parent.name : bc.name) + "_FloorGuide");
            Undo.RegisterCreatedObjectUndo(go, "Create Trigger Floor Guide");
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            Quiet(mr);

            var lgo = new GameObject("Label");
            lgo.transform.SetParent(go.transform, false);
            var tmp = lgo.AddComponent<TextMeshPro>();
            tmp.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Packages/com.menoustore.stagecameratrigger/Fonts/MenoZenKaku SDF.asset");
            tmp.fontSharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(LabelMatPath);
            tmp.color = TextColor;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 0.8f;
            tmp.fontSizeMax = 2.6f;
            tmp.lineSpacing = 10f;
            Quiet(lgo.GetComponent<MeshRenderer>());

            var linkGo = new GameObject("_GuideLink (EditorOnly)") { tag = "EditorOnly" };
            linkGo.transform.SetParent(go.transform, false);
            var link = linkGo.AddComponent<TriggerFloorGuideLink>();
            link.target = bc; link.monitor = monitor; link.guide = mf; link.label = lgo.transform; link.labelText = text;
            Sync(link, true);
            return link;
        }

        static void Quiet(Renderer r)
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.allowOcclusionWhenDynamic = false;
        }

        static string Sig(TriggerFloorGuideLink l)
        {
            var t = l.target.transform;
            return string.Join("|", t.localToWorldMatrix.ToString("F4"), l.target.center.ToString("F4"), l.target.size.ToString("F4"),
                l.guide.transform.localToWorldMatrix.ToString("F4"), l.monitor ? l.monitor.position.ToString("F3") : "-",
                l.lineWidth, l.yOffset, l.overrideFloor, l.floorY, l.labelMargin, l.labelOffset, l.labelMaxWidth, l.labelText, l.label ? l.label.GetInstanceID() : 0);
        }

        static Vector2 XZ(Vector3 v) => new Vector2(v.x, v.z);

        public static void Sync(TriggerFloorGuideLink l, bool force)
        {
            if (!l.target || !l.guide) return;
            string sig = Sig(l);
            if (!force && sig == l.lastSignature) return;
            l.lastSignature = sig;

            var t = l.target.transform; var c = l.target.center; var h = l.target.size * 0.5f;
            var pts = new List<Vector2>(8); float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var w = t.TransformPoint(c + Vector3.Scale(h, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                pts.Add(XZ(w)); minY = Mathf.Min(minY, w.y); maxY = Mathf.Max(maxY, w.y);
            }
            var hull = Hull(pts);
            if (hull.Count < 3) return;
            var cen = Vector2.zero; foreach (var p in hull) cen += p; cen /= hull.Count;

            // floor height per point from rendered meshes (raked stage, steps inside one area)
            var floorProbe = l.overrideFloor ? null : new FloorProbe(maxY, minY, hull);
            float F(Vector2 p) => floorProbe == null ? l.floorY : floorProbe.At(p);
            l.lastFloorY = F(cen);
            float y = l.yOffset;

            // label "up" = toward monitor, snapped to the nearest box axis
            var want = l.monitor ? XZ(l.monitor.position) - cen : XZ(t.forward);
            Vector2 dir = Vector2.up; float best = float.MinValue;
            foreach (var a in new[] { XZ(t.right), -XZ(t.right), XZ(t.forward), -XZ(t.forward) })
            {
                if (a.sqrMagnitude < 1e-6f) continue;
                float d = Vector2.Dot(a.normalized, want.normalized);
                if (d > best) { best = d; dir = a.normalized; }
            }
            var right = new Vector2(dir.y, -dir.x);
            float back = float.MaxValue, front = float.MinValue, pmin = float.MaxValue, pmax = float.MinValue;
            foreach (var p in hull)
            {
                float u = Vector2.Dot(p - cen, dir), v = Vector2.Dot(p - cen, right);
                back = Mathf.Min(back, u); front = Mathf.Max(front, u); pmin = Mathf.Min(pmin, v); pmax = Mathf.Max(pmax, v);
            }
            float mid0 = (pmin + pmax) * 0.5f;

            var gt = l.guide.transform;
            var verts = new List<Vector3>(); var tris = new List<int>(); var iconTris = new List<int>(); var cur = tris;
            void Tri(Vector3 a, Vector3 b, Vector3 cc)
            {
                int n = verts.Count;
                verts.Add(gt.InverseTransformPoint(a));
                if (Vector3.Cross(b - a, cc - a).y >= 0) { verts.Add(gt.InverseTransformPoint(b)); verts.Add(gt.InverseTransformPoint(cc)); }
                else { verts.Add(gt.InverseTransformPoint(cc)); verts.Add(gt.InverseTransformPoint(b)); }
                cur.Add(n); cur.Add(n + 1); cur.Add(n + 2);
            }
            void Quad(Vector3 a, Vector3 b, Vector3 cc, Vector3 d) { Tri(a, b, cc); Tri(a, cc, d); }

            // outline: inward band along the convex hull (handles any rotation)
            int k = hull.Count; var inner = new Vector2[k];
            for (int i = 0; i < k; i++)
            {
                var p0 = hull[(i + k - 1) % k]; var p1 = hull[i]; var p2 = hull[(i + 1) % k];
                var n0 = Left(p1 - p0); var n1 = Left(p2 - p1);
                inner[i] = p1 + (n0 + n1) * (l.lineWidth / Mathf.Max(0.2f, 1f + Vector2.Dot(n0, n1)));
            }
            for (int i = 0; i < k; i++)
            {
                int j = (i + 1) % k, n = Mathf.Max(1, Mathf.CeilToInt((hull[j] - hull[i]).magnitude / 0.25f));
                for (int sgm = 0; sgm < n; sgm++)
                {
                    float t0 = (float)sgm / n, t1 = (float)(sgm + 1) / n;
                    var o0 = Vector2.Lerp(hull[i], hull[j], t0); var o1 = Vector2.Lerp(hull[i], hull[j], t1);
                    float f0 = F(o0), f1 = F(o1);
                    if (Mathf.Abs(f0 - f1) > 0.03f) continue; // break the line at steps instead of climbing them
                    float y0 = f0 + y, y1 = f1 + y;
                    var i0 = Vector2.Lerp(inner[i], inner[j], t0); var i1 = Vector2.Lerp(inner[i], inner[j], t1);
                    Quad(new Vector3(o0.x, y0, o0.y), new Vector3(o1.x, y1, o1.y), new Vector3(i1.x, y1, i1.y), new Vector3(i0.x, y0, i0.y));
                }
            }

            // label + icon near the back edge, reading toward the monitor
            float depthNeed = TextH + 0.06f + IconH, width = Mathf.Min(l.labelMaxWidth, pmax - pmin - 2 * l.labelMargin);
            bool roomForLabel = l.label && (front - back) > depthNeed + 2 * l.labelMargin && width > 1.0f;
            if (roomForLabel)
            {
                // full width first; in tight spots (existing floor markings) shrink and hug the frame
                var keep = floorProbe != null ? floorProbe.KeepOut : new List<Rect>();
                Vector3? found = null;
                foreach (var (wd, mg) in new[] { (width, l.labelMargin), (width * 0.7f, l.labelMargin), (1.0f, Mathf.Min(l.labelMargin, 0.15f)) })
                {
                    if (wd < 1.0f) continue;
                    if (pmax - pmin - 2 * mg < wd || front - back - 2 * mg < depthNeed) continue;
                    found = FindLabelSpot(F, p => InHull(hull, p), keep, cen, dir, right, back + mg, front - mg - depthNeed, pmin + mg + wd * 0.5f, pmax - mg - wd * 0.5f, mid0, depthNeed, wd);
                    if (found.HasValue) { found = new Vector3(found.Value.x, found.Value.y, wd); break; }
                }
                var spot = found ?? new Vector3(back + l.labelMargin, mid0, width);
                width = spot.z;
                float mid = spot.y + l.labelOffset.x;
                float tu = spot.x + TextH * 0.5f + l.labelOffset.y;
                float iu = tu + TextH * 0.5f + 0.06f + IconH * 0.5f;
                float iy = y + 0.001f + F(cen + dir * iu + right * mid), bw = IconW * 0.66f, bx = mid - IconW * 0.5f;
                Vector3 At(float u, float v, float off) { var p = cen + dir * u + right * v; return new Vector3(p.x, off, p.y); }
                cur = iconTris;
                Quad(At(iu - IconH * 0.5f, bx, iy), At(iu - IconH * 0.5f, bx + bw, iy), At(iu + IconH * 0.5f, bx + bw, iy), At(iu + IconH * 0.5f, bx, iy));
                float lx0 = bx + bw + 0.02f, lx1 = bx + IconW;
                Quad(At(iu - IconH * 0.2f, lx0, iy), At(iu - IconH * 0.5f, lx1, iy), At(iu + IconH * 0.5f, lx1, iy), At(iu + IconH * 0.2f, lx0, iy));
                cur = tris;
                // label tilts with the floor under it (raked stage)
                var lc = cen + dir * tu + right * mid; float hw = 0.8f, hh = TextH * 0.5f;
                var nrm = Vector3.Cross(new Vector3(dir.x, F(lc + dir * hh) - F(lc - dir * hh), dir.y),
                    new Vector3(right.x, F(lc + right * hw) - F(lc - right * hw), right.y)).normalized;
                if (nrm.y < 0) nrm = -nrm;
                if (nrm.y < 0.95f) nrm = Vector3.up; // across a step: stay flat
                ApplyLabel(l, new Vector3(lc.x, F(lc) + y + 0.002f, lc.y), nrm, Vector3.ProjectOnPlane(new Vector3(dir.x, 0, dir.y), nrm).normalized, width);
            }
            if (l.label && l.label.gameObject.activeSelf != roomForLabel) l.label.gameObject.SetActive(roomForLabel);

            ApplyMesh(l, verts, tris, iconTris);
        }

        // Label spot: flat (no step/prop under the sign), lowest floor level (the walkway, not stage tops), then nearest the back edge and centre.
        // ponytail: grid search, ~1.5k rays per rebuild; coarser steps if it ever lags while dragging.
        static Vector2? FindLabelSpot(System.Func<Vector2, float> F, System.Func<Vector2, bool> inside, List<Rect> keep, Vector2 cen, Vector2 dir, Vector2 right,
            float u0, float u1, float v0, float v1, float mid, float depth, float width)
        {
            Vector2? best = null; var bestScore = (float.MaxValue, float.MaxValue, float.MaxValue);
            var vs = new List<float> { Mathf.Clamp(mid, v0, v1) };
            for (float d = 0.5f; mid - d >= v0 - 1e-3f || mid + d <= v1 + 1e-3f; d += 0.5f)
            { if (mid + d <= v1 + 1e-3f) vs.Add(mid + d); if (mid - d >= v0 - 1e-3f) vs.Add(mid - d); }
            vs.Add(v0); vs.Add(v1); // hug either frame edge as a last resort
            // lowest floor level on a coarse grid; the first flat spot at that level (in search order) is the answer
            float minLvl = float.MaxValue;
            for (float u = u0; u <= u1 + depth + 1e-3f; u += 1f)
                for (float v = v0 - width * 0.5f; v <= v1 + width * 0.5f + 1e-3f; v += 1f)
                    minLvl = Mathf.Min(minLvl, Mathf.Round(F(cen + dir * u + right * v) / 0.05f));
            for (float u = u0; u <= u1 + 1e-3f; u += 0.25f)
                foreach (var v in vs)
                {
                    var p3 = new List<Vector3>(20); bool blocked = false;
                    for (int a = 0; a < 4 && !blocked; a++) for (int b = 0; b < 5 && !blocked; b++)
                    {
                        float uu = u + depth * a / 3f, vv = v - width * 0.5f + width * b / 4f;
                        var q = cen + dir * uu + right * vv;
                        if (keep.Any(r => r.Contains(q))) blocked = true;
                        else p3.Add(new Vector3(uu, F(q), vv));
                    }
                    // 30cm clearance from steps/edges of stage tops, so the sign isn't hidden behind a step when seen from afar
                    for (int a = 0; a < 6 && !blocked; a++) for (int b = 0; b < 7; b++)
                    {
                        float uu = u - 0.3f + (depth + 0.6f) * a / 5f, vv = v - width * 0.5f - 0.3f + (width + 0.6f) * b / 6f;
                        var q = cen + dir * uu + right * vv;
                        if (inside(q)) p3.Add(new Vector3(uu, F(q), vv));
                    }
                    if (blocked || PlaneResidual(p3) > 0.008f) continue;
                    var score = (Mathf.Round(p3.Average(x => x.y) / 0.05f), u - u0, Mathf.Abs(v - mid));
                    if (score.Item1 <= minLvl) return new Vector2(u, v);
                    if (score.CompareTo(bestScore) < 0) { bestScore = score; best = new Vector2(u, v); }
                }
            return best;
        }

        static bool InHull(List<Vector2> hull, Vector2 p)
        {
            for (int i = 0; i < hull.Count; i++)
            {
                var a = hull[i]; var b = hull[(i + 1) % hull.Count];
                if ((b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x) < 0) return false;
            }
            return true;
        }

        static float PlaneResidual(List<Vector3> pts)
        {
            float mx = pts.Average(p => p.x), mz = pts.Average(p => p.z), my = pts.Average(p => p.y);
            float sxx = 0, sxz = 0, szz = 0, sxy = 0, szy = 0;
            foreach (var p in pts) { float x = p.x - mx, z = p.z - mz, yy = p.y - my; sxx += x * x; sxz += x * z; szz += z * z; sxy += x * yy; szy += z * yy; }
            float det = sxx * szz - sxz * sxz, a = 0, b = 0;
            if (Mathf.Abs(det) > 1e-6f) { a = (sxy * szz - szy * sxz) / det; b = (szy * sxx - sxy * sxz) / det; }
            return pts.Max(p => Mathf.Abs(p.y - my - a * (p.x - mx) - b * (p.z - mz)));
        }

        static Vector2 Left(Vector2 e) { e.Normalize(); return new Vector2(-e.y, e.x); }

        static void ApplyMesh(TriggerFloorGuideLink l, List<Vector3> verts, List<int> tris, List<int> iconTris)
        {
            var m = l.guide.sharedMesh;
            bool shared = m && TriggerFloorGuideLink.All.Any(o => o && o != l && o.guide && o.guide.sharedMesh == m);
            if (!m || AssetDatabase.Contains(m) || shared)
            {
                m = new Mesh { name = l.guide.name + "_Mesh" };
                l.guide.sharedMesh = m;
            }
            var mr = l.guide.GetComponent<MeshRenderer>();
            var mats = new[] { AssetDatabase.LoadAssetAtPath<Material>(MatPath), AssetDatabase.LoadAssetAtPath<Material>(IconMatPath) };
            if (mr && !mr.sharedMaterials.SequenceEqual(mats)) { mr.sharedMaterials = mats; EditorUtility.SetDirty(mr); EditorSceneManager.MarkSceneDirty(mr.gameObject.scene); }
            if (m.subMeshCount == 2 && m.vertexCount == verts.Count && m.GetIndexCount(1) == iconTris.Count && m.vertices.Zip(verts, (a, b) => (a - b).sqrMagnitude < 1e-8f).All(x => x))
                return;
            m.Clear();
            m.SetVertices(verts);
            m.subMeshCount = 2;
            m.SetTriangles(tris, 0);
            m.SetTriangles(iconTris, 1);
            var up = l.guide.transform.InverseTransformDirection(Vector3.up).normalized;
            m.SetNormals(Enumerable.Repeat(up, verts.Count).ToList());
            m.SetUVs(0, Enumerable.Repeat(Vector2.zero, verts.Count).ToList());
            m.RecalculateBounds();
            EditorUtility.SetDirty(l.guide);
            EditorSceneManager.MarkSceneDirty(l.guide.gameObject.scene);
        }

        static void ApplyLabel(TriggerFloorGuideLink l, Vector3 pos, Vector3 nrm, Vector3 dir, float width)
        {
            var lt = l.label; bool changed = false;
            var rot = Quaternion.LookRotation(-nrm, dir);
            var ps = lt.parent ? lt.parent.lossyScale : Vector3.one;
            var ls = new Vector3(1f / ps.x, 1f / ps.y, 1f / ps.z);
            if ((lt.position - pos).sqrMagnitude > 1e-8f) { lt.position = pos; changed = true; }
            if (Quaternion.Angle(lt.rotation, rot) > 0.01f) { lt.rotation = rot; changed = true; }
            if ((lt.localScale - ls).sqrMagnitude > 1e-8f) { lt.localScale = ls; changed = true; }
            var tmp = lt.GetComponent<TextMeshPro>();
            if (tmp)
            {
                var size = new Vector2(width, TextH);
                if ((tmp.rectTransform.sizeDelta - size).sqrMagnitude > 1e-8f) { tmp.rectTransform.sizeDelta = size; changed = true; }
                if (tmp.text != l.labelText) { tmp.text = l.labelText; changed = true; }
                if (changed) EditorUtility.SetDirty(tmp);
            }
            if (changed) EditorSceneManager.MarkSceneDirty(lt.gameObject.scene);
        }

        // ponytail: brute-force over all MeshRenderers each rebuild (~800 here, <5ms); add a spatial cache if the scene grows a lot.
        class FloorProbe
        {
            readonly (MeshRenderer r, Mesh m)[] candidates; readonly float fromY, minY;
            readonly Dictionary<Vector2Int, float> cache = new Dictionary<Vector2Int, float>();
            // existing thin floor markings (tape lines, sight lines): the sign must not cover them
            public readonly List<Rect> KeepOut;
            public FloorProbe(float fromY, float minY, List<Vector2> area)
            {
                this.fromY = fromY + 0.05f; this.minY = minY - 2f;
                float x0 = area.Min(p => p.x), x1 = area.Max(p => p.x), z0 = area.Min(p => p.y), z1 = area.Max(p => p.y);
                candidates = Object.FindObjectsOfType<MeshRenderer>()
                    .Where(r => r.enabled && r.bounds.min.y <= this.fromY && r.bounds.max.y >= this.minY
                        && r.bounds.max.x >= x0 && r.bounds.min.x <= x1 && r.bounds.max.z >= z0 && r.bounds.min.z <= z1
                        && !r.GetComponentInParent<TMP_Text>()
                        && !TriggerFloorGuideLink.All.Any(g => g && g.guide && r.transform.IsChildOf(g.guide.transform)))
                    .Select(r => (r, r.GetComponent<MeshFilter>() ? r.GetComponent<MeshFilter>().sharedMesh : null))
                    .Where(x => x.Item2).ToArray();
                KeepOut = candidates.Select(x => x.r.bounds)
                    .Where(b => b.size.y < 0.05f && b.size.x * b.size.z < 10f && b.size.x * b.size.z > 0.01f)
                    .Select(b => Rect.MinMaxRect(b.min.x - 0.05f, b.min.z - 0.05f, b.max.x + 0.05f, b.max.z + 0.05f)).ToList();
            }
            // highest upward-facing rendered surface below the box top
            // cached on a 2.5cm grid: label-spot search re-samples the same floor many times
            public float At(Vector2 p)
            {
                var key = new Vector2Int(Mathf.RoundToInt(p.x * 40f), Mathf.RoundToInt(p.y * 40f));
                if (cache.TryGetValue(key, out var hit)) return hit;
                return cache[key] = Probe(new Vector2(key.x / 40f, key.y / 40f));
            }

            float Probe(Vector2 p)
            {
                var ray = new Ray(new Vector3(p.x, fromY, p.y), Vector3.down);
                float best = float.MinValue;
                foreach (var (r, m) in candidates)
                {
                    var b = r.bounds;
                    if (p.x < b.min.x || p.x > b.max.x || p.y < b.min.z || p.y > b.max.z) continue;
                    var args = new object[] { ray, m, r.transform.localToWorldMatrix, null };
                    if (!(bool)IntersectRayMesh.Invoke(null, args)) continue;
                    var h = (RaycastHit)args[3];
                    if (h.point.y > best && h.point.y >= minY) best = h.point.y;
                }
                return best > float.MinValue ? best : minY + 2f;
            }
        }

        // Andrew's monotone chain, CCW
        static List<Vector2> Hull(List<Vector2> p)
        {
            p = p.Distinct().OrderBy(a => a.x).ThenBy(a => a.y).ToList();
            if (p.Count < 3) return p;
            var hh = new List<Vector2>();
            float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hh.Count;
                foreach (var q in pass == 0 ? p : Enumerable.Reverse(p))
                {
                    while (hh.Count >= start + 2 && Cross(hh[hh.Count - 2], hh[hh.Count - 1], q) <= 1e-6f) hh.RemoveAt(hh.Count - 1);
                    hh.Add(q);
                }
                hh.RemoveAt(hh.Count - 1);
            }
            return hh;
        }
    }
}
