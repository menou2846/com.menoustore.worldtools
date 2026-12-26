using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;

// ボードの書体（TMP標準の LiberationSans SDF）に無い日本語を、同梱の書体で補う。英数字の見た目は変えない。
public static class VisitorsBoardFontSetup
{
    private const string FontPath = "Packages/com.menoustore.visitorsboard/Fonts/MenoZenKaku SDF.asset";

    [MenuItem("Meno Tools/Visitors Board/日本語が□になる時の修正")]
    public static void Apply()
    {
        var main = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath("8f586378b4e144a9851e7b34d9b748ee"));
        var japanese = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (main == null) { Debug.LogWarning("[Visitors Board] 先に Window > TextMeshPro > Import TMP Essential Resources を実行してください。"); return; }
        if (main.fallbackFontAssetTable == null) main.fallbackFontAssetTable = new List<TMP_FontAsset>();
        if (main.fallbackFontAssetTable.Contains(japanese)) { Debug.Log("[Visitors Board] すでに設定済みです。"); return; }
        Undo.RecordObject(main, "Add Japanese Fallback Font");
        main.fallbackFontAssetTable.Add(japanese);
        EditorUtility.SetDirty(main);
        AssetDatabase.SaveAssetIfDirty(main);
        Debug.Log("[Visitors Board] LiberationSans SDF に日本語の書体を追加しました。");
    }
}
