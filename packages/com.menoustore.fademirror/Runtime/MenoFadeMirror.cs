using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class MenoFadeMirror : UdonSharpBehaviour
{
    public Renderer mirrorRenderer;
    public Slider opacitySlider;
    public Toggle mirrorToggle;
    public Text opacityLabel;
    public string persistenceKey = "menou.fademirror.opacity.v1";
    private Material mirrorMaterial;
    private bool dataReady;

    private void Start()
    {
        // Each placed prefab gets its own local material instance.
        if (mirrorRenderer != null) mirrorMaterial = mirrorRenderer.material;
        if (opacitySlider != null) opacitySlider.interactable = dataReady;
        _OnOpacityChanged();
        _OnMirrorToggled();
    }

    public void _OnOpacityChanged()
    {
        if (opacitySlider == null) return;
        float opacity = Mathf.Clamp01(opacitySlider.value);
        if (mirrorMaterial != null) mirrorMaterial.SetFloat("_Opacity", opacity);
        if (opacityLabel != null) opacityLabel.text = "鏡の濃さ  " + Mathf.RoundToInt(opacity * 100f) + "%";
        if (dataReady) PlayerData.SetFloat(persistenceKey, opacity);
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        float savedOpacity;
        if (opacitySlider != null && PlayerData.TryGetFloat(player, persistenceKey, out savedOpacity))
        {
            if (!float.IsNaN(savedOpacity) && !float.IsInfinity(savedOpacity))
                opacitySlider.SetValueWithoutNotify(Mathf.Clamp01(savedOpacity));
        }
        // Apply restored UI without writing back over the loaded data.
        _OnOpacityChanged();
        dataReady = true;
        if (opacitySlider != null) opacitySlider.interactable = true;
    }

    public void _OnMirrorToggled()
    {
        if (mirrorRenderer == null || mirrorToggle == null) return;
        mirrorRenderer.gameObject.SetActive(mirrorToggle.isOn);
    }
}
