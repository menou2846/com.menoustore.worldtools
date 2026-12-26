using System;
using System.Collections.Generic;
using UnityEngine;

namespace MenoStore.CreditManager
{
    public enum CreditNeed { 未確認, 必須, 任意, 不要 }
    public enum UsePermission { 未確認, 許可, 条件付き, 禁止 }

    [Serializable]
    public class CreditProduct
    {
        public string id = Guid.NewGuid().ToString("N");
        public string author = "";
        public string productName = "";
        public string url = "";
        public string termsUrl = "";
        [Tooltip("規約で指定された表記を原文のまま")]
        public string creditText = "";
        [Tooltip("規約を確認した日 (yyyy-MM-dd)")]
        public string confirmedDate = "";
        public string notes = "";
        public CreditNeed credit;
        public UsePermission worldUse;
        public UsePermission pedestalUse;
        public UsePermission publicUse;
        [Tooltip("この商品に属するフォルダの GUID（移動・改名に強い）")]
        public List<string> folderGuids = new List<string>();

        public string Label => string.IsNullOrEmpty(productName) ? "(商品名未入力)" : productName;
    }

    [Serializable]
    public class PedestalLink
    {
        public string role = "本体";
        public string productId = "";
    }

    [Serializable]
    public class PedestalEntry
    {
        public string sceneGuid = "";
        public string hierarchyPath = "";
        public string blueprintId = "";
        public string label = "";
        public List<PedestalLink> links = new List<PedestalLink>();
    }

    // Explicitly created and saved by the user from the window; never auto-created.
    [CreateAssetMenu(menuName = "menou-store/Credit Database", fileName = "MenoCreditDatabase")]
    public class MenoCreditDatabase : ScriptableObject
    {
        public List<CreditProduct> products = new List<CreditProduct>();
        public List<PedestalEntry> pedestals = new List<PedestalEntry>();
        [Tooltip("1段深い階層で商品を分けるフォルダの GUID（作者フォルダの中に複数商品がある場合）")]
        public List<string> splitFolderGuids = new List<string>();

        public CreditProduct Find(string id) => products.Find(p => p.id == id);
        public CreditProduct FindByFolder(string folderGuid) => products.Find(p => p.folderGuids.Contains(folderGuid));
    }
}
