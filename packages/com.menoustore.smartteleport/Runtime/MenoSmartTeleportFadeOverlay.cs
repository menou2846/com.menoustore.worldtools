using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace MenoTools.SmartTeleport
{
    /// <summary>
    /// Meno Smart Teleport 軽量フェードオーバーレイ制御（完全ローカル・待機時 Update なし）。
    /// アルファ値が 0 以下の間は Renderer と GameObject を完全に無効化し、描画コストをゼロにする。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MenoSmartTeleportFadeOverlay : UdonSharpBehaviour
    {
        [Tooltip("フェード描画用の軽量キューブ/クワッド（頭部を覆う専用オブジェクト）")]
        public GameObject overlayObject;

        [Tooltip("フェード描画用の Renderer（MaterialPropertyBlock で _Color を更新）")]
        public Renderer overlayRenderer;

        private MaterialPropertyBlock mpb;
        private int colorPropId;
        private bool propInitialized;
        private float currentAlpha;
        private MenoSmartTeleport activeOwner;

        private void Start()
        {
            _ForceClear();
        }

        private void EnsurePropReady()
        {
            if (propInitialized) return;
            propInitialized = true;
            mpb = new MaterialPropertyBlock();
            colorPropId = VRCShader.PropertyToID("_Color");
        }

        public bool _TryAcquire(MenoSmartTeleport requester)
        {
            if (requester == null) return false;
            if (activeOwner != null && activeOwner != requester) return false;
            activeOwner = requester;
            return true;
        }

        public void _Release(MenoSmartTeleport requester)
        {
            if (activeOwner == null || activeOwner == requester)
            {
                _ForceClear();
            }
        }

        public void _ForceClear()
        {
            currentAlpha = 0f;
            activeOwner = null;
            if (overlayRenderer != null)
            {
                overlayRenderer.enabled = false;
            }
            if (overlayObject != null)
            {
                overlayObject.SetActive(false);
            }
        }

        public void _SetFade(Color baseColor, float alpha, Vector3 headPosition, bool hasHeadPosition)
        {
            float clamped = Mathf.Clamp01(alpha);
            currentAlpha = clamped;

            if (clamped <= 0.001f)
            {
                if (overlayRenderer != null) overlayRenderer.enabled = false;
                if (overlayObject != null) overlayObject.SetActive(false);
                return;
            }

            if (overlayObject != null)
            {
                if (!overlayObject.activeSelf) overlayObject.SetActive(true);
                if (hasHeadPosition)
                {
                    overlayObject.transform.position = headPosition;
                }
            }

            if (overlayRenderer != null)
            {
                EnsurePropReady();
                if (!overlayRenderer.enabled) overlayRenderer.enabled = true;
                Color c = new Color(baseColor.r, baseColor.g, baseColor.b, clamped);
                mpb.SetColor(colorPropId, c);
                overlayRenderer.SetPropertyBlock(mpb);
            }
        }

        public float _GetCurrentAlpha()
        {
            return currentAlpha;
        }

        public bool _IsVisible()
        {
            return overlayObject != null
                && overlayObject.activeSelf
                && overlayRenderer != null
                && overlayRenderer.enabled
                && currentAlpha > 0.001f;
        }

        public bool _HasActiveOwner()
        {
            return activeOwner != null;
        }
    }
}
