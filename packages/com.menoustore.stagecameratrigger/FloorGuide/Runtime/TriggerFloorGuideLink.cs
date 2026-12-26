using UnityEngine;

namespace Meno.TriggerFloorGuide
{
    // Editor-only link. Lives on an EditorOnly-tagged child, so builds keep only the plain Mesh/TMP objects.
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu("")]
    public class TriggerFloorGuideLink : MonoBehaviour
    {
        public BoxCollider target;
        public Transform monitor;          // label reads toward this; null = trigger forward
        public MeshFilter guide;           // outline + icon mesh
        public Transform label;            // TextMeshPro object
        public float lineWidth = 0.05f;
        public float yOffset = 0.004f;
        public bool overrideFloor;
        public float floorY;
        public float labelMargin = 0.3f;
        public Vector2 labelOffset;        // x: reader's right, y: toward monitor (m)
        public float labelMaxWidth = 3.6f;
        [Multiline] public string labelText = "";
        [System.NonSerialized] public string lastSignature;
        [System.NonSerialized] public float lastFloorY;

#if UNITY_EDITOR
        public static readonly System.Collections.Generic.HashSet<TriggerFloorGuideLink> All = new System.Collections.Generic.HashSet<TriggerFloorGuideLink>();
        public static System.Action Changed;
        void OnEnable() { All.Add(this); lastSignature = null; Changed?.Invoke(); }
        void OnDisable() { All.Remove(this); }
        void OnValidate() { lastSignature = null; Changed?.Invoke(); }
#endif
    }
}
