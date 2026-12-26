using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class StageProgramTablet : UdonSharpBehaviour
{
    [Header("公演名と見開き（白い半面を含め、1枚目から順に指定）")]
    public string performanceTitle = "公演名";
    public Texture2D[] pages;

    [Header("Prefab 内部参照")]
    public GameObject gripPrefab;
    [Tooltip("持ち出し中・閉じた後だけ表示する呼び戻し用しおり。開いた位置はこの本体の Transform")]
    public GameObject recallBookmark;
    public GameObject screen;
    public RawImage pageImage;
    public Image paper;
    public Text titleLabel, pageLabel, emptyLabel, pinLabel;
    public Button previousButton, nextButton;
    public CanvasGroup previousArrow, nextArrow;
    public GameObject reading, settings, desktopPosition;
    public RectTransform commonRows, actions, heading;
    public Text sizeLabel, brightnessLabel, distanceLabel, heightLabel;
    public Slider sizeSlider, brightnessSlider, distanceSlider, heightSlider;

    private GameObject grip;
    // Looked up in Reading so the scene's serialized public variables stay untouched.
    private Text followLabel;
    private VRCPickup pickup;
    private MeshCollider pickupHull;
    private BoxCollider[] uiTargets;
    private bool splitUI;
    private bool dragging;
    private float sizeAtPress;
    private float trackWidth;
    private Slider positionDrag;
    private Vector3 pressPosition;
    private Quaternion pressRotation;
    private int page;
    private int sizeIndex = 2;
    private int brightness = 100;
    private int distanceCm = 55;
    private int heightCm = -8;
    private bool pinned;
    private float fadeStart;
    private bool fading;
    private bool fadeQueued;
    private float opacity = 1f;
    private bool watching;
    private bool vr;
    private bool carrying;
    private bool carryQueued;
    private float carryYaw;
    private Quaternion settingsBasis;

    private int CountPages()
    {
        return pages == null ? 0 : pages.Length;
    }

    private void Start()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        vr = Utilities.IsValid(player) && player.IsUserInVR();
        _Call();
    }

    // Opens the local tablet at this object's Transform (the lobby spot).
    // The local clone has no Udon behaviour, ObjectSync or scene NetworkID assignment.
    public void _Call()
    {
        Open(false);
    }

    public void _CallHere()
    {
        Open(true);
    }

    private void Open(bool inFront)
    {
        if (!Utilities.IsValid(Networking.LocalPlayer)) return;
        if (!Utilities.IsValid(grip))
        {
            grip = Instantiate(gripPrefab);
            pickup = (VRCPickup)grip.GetComponent(typeof(VRCPickup));
            pickupHull = grip.GetComponent<MeshCollider>();
            uiTargets = screen.GetComponents<BoxCollider>();
            followLabel = reading.transform.Find("_Follow/Caption").GetComponent<Text>();
            screen.transform.SetParent(grip.transform, false);
        }
        if (pickup.IsHeld || (inFront && carrying)) return;
        // Lobby button pressed while the tablet already rests open at home: keep settings, pin and page.
        if (!inFront && !carrying && grip.activeSelf
            && (grip.transform.position - transform.position).sqrMagnitude < 0.0001f) return;
        carrying = false;
        grip.SetActive(true);
        screen.SetActive(true);
        CommitSettings();
        SetPin(false);
        ApplySize();
        if (inFront) Place();
        else grip.transform.SetPositionAndRotation(transform.position, transform.rotation);
        titleLabel.text = performanceTitle;
        Display(false);
        _Watch();
    }

    // The local Pickup clone has no networked behaviour or pickup event receiver.
    public void _Watch()
    {
        UpdateGripTargets();
        // The lobby button (recallBookmark) stays visible at all times so visitors notice the tablet.
        if (Utilities.IsValid(recallBookmark)) recallBookmark.SetActive(true);
        // Keep polling while open: the Pickup clone has no event receiver, so this tracks hold/drop.
        if (watching || !grip.activeSelf) return;
        watching = true;
        SendCustomEventDelayedSeconds(nameof(_Tick), 0.1f);
    }

    public void _Tick()
    {
        watching = false;
        if (grip.activeSelf) _Watch();
    }

    private void Place()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || pickup.IsHeld) return;
        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 forward = head.rotation * Vector3.forward;
        Vector3 right = head.rotation * Vector3.right;
        Vector3 up = Vector3.Cross(forward, right);
        Vector3 offset = forward * (distanceCm * 0.01f) + up * (heightCm * 0.01f);
        grip.transform.SetPositionAndRotation(head.position + offset, Quaternion.LookRotation(offset, up));
    }

    private void Release()
    {
        if (pickup.IsHeld) pickup.Drop();
    }

    public void _Front()
    {
        carrying = false;
        CommitSettings();
        Release();
        SetPin(false);
        Place();
    }

    // Three exclusive modes, same on Desktop and VR:
    // free (Pickup on the non-UI body, stays where dropped), fixed in space, auto-follow.
    private void SetPin(bool value)
    {
        pinned = value;
        if (value) carrying = false;
        ShowMode();
    }

    private void ShowMode()
    {
        pickup.pickupable = !pinned && !carrying;
        UpdateGripTargets();
        Color on = new Color(0.96f, 0.81f, 0.55f);
        Color off = new Color(0.83f, 0.86f, 0.91f);
        pinLabel.text = pinned ? "固定解除" : "ここに固定";
        pinLabel.color = pinned ? on : off;
        followLabel.text = carrying ? "追従中" : "追従する";
        followLabel.color = carrying ? on : off;
    }

    private void UpdateGripTargets()
    {
        if (!Utilities.IsValid(pickupHull)) return;
        bool available = !pinned && !carrying && !dragging && !pickup.IsHeld;
        if (pickupHull.enabled != available) pickupHull.enabled = available;

        // Keep controls in front of the hull. A full-size UI Shape would consume
        // every front-facing ray, including clicks on the noninteractive artwork.
        bool split = available && !settings.activeSelf;
        if (splitUI == split || uiTargets == null || uiTargets.Length < 2) return;
        splitUI = split;
        uiTargets[0].size = split ? new Vector3(480f, 98f, 2f) : new Vector3(1440f, 1160f, 2f);
        uiTargets[0].center = split ? new Vector3(390f, 531f, 0f) : Vector3.zero;
        uiTargets[1].enabled = split;
    }

    // 「ここに固定」 holds the current spot; 「固定解除」 returns to free movement.
    public void _Pin()
    {
        if (pinned)
        {
            SetPin(false);
            return;
        }
        Vector3 pos = grip.transform.position;
        Quaternion rot = grip.transform.rotation;
        Release();
        grip.transform.SetPositionAndRotation(pos, rot);
        SetPin(true);
    }

    // Follow starts only from this button. Pressing it again stops in place (free).
    public void _Follow()
    {
        if (carrying)
        {
            carrying = false;
            ShowMode();
            return;
        }
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        Release();
        pinned = false;
        carrying = true;
        carryYaw = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).rotation.eulerAngles.y;
        ShowMode();
        if (!carryQueued) _CarryStep();
    }

    // Follows position every frame, but yaw only past 35 degrees so the
    // Desktop centre cursor can still aim across the page while walking.
    // VR eases toward the target and holds still during slider drags (comfort, laser aim).
    public void _CarryStep()
    {
        carryQueued = false;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!carrying || !grip.activeSelf || !Utilities.IsValid(player)) return;
        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        float delta = Mathf.DeltaAngle(carryYaw, head.rotation.eulerAngles.y);
        if (!settings.activeSelf && Mathf.Abs(delta) > 35f) carryYaw += delta - Mathf.Sign(delta) * 35f;
        Quaternion basis = Quaternion.Euler(0f, carryYaw, 0f);
        if (!vr) PositionRelativeToHead(head.position, basis);
        else if (!dragging)
        {
            Vector3 offset = basis * new Vector3(0f, heightCm * 0.01f, distanceCm * 0.01f);
            float t = 1f - Mathf.Exp(-6f * Time.deltaTime);
            grip.transform.SetPositionAndRotation(
                Vector3.Lerp(grip.transform.position, head.position + offset, t),
                Quaternion.Slerp(grip.transform.rotation, Quaternion.LookRotation(offset, Vector3.up), t));
        }
        carryQueued = true;
        SendCustomEventDelayedFrames(nameof(_CarryStep), 1);
    }

    public void _Close()
    {
        carrying = false;
        Release();
        SetPin(false);
        CommitSettings();
        fading = false;
        grip.SetActive(false);
        _Watch();
    }

    private void Tint()
    {
        float light = brightness * 0.01f;
        pageImage.color = new Color(light, light, light, opacity);
    }

    private void TintPaper()
    {
        // Keep dark labels readable at the minimum light setting.
        if (!Utilities.IsValid(paper)) return;
        float light = Mathf.Min(1f, 0.52f + brightness * 0.005f);
        paper.color = new Color(light, light * 0.99f, light * 0.98f, 1f);
    }

    private void Display(bool fade)
    {
        int count = CountPages();
        page = Mathf.Clamp(page, 0, Mathf.Max(0, count - 1));
        Texture2D tex = count == 0 ? null : pages[page];
        bool valid = Utilities.IsValid(tex);
        pageImage.enabled = valid;
        pageImage.texture = tex;
        emptyLabel.enabled = !valid;
        emptyLabel.text = count == 0 ? "パンフレット準備中" : "このページは準備中です";
        pageLabel.text = (count == 0 ? 0 : page + 1) + "  /  " + count;
        previousButton.interactable = page > 0;
        nextButton.interactable = page + 1 < count;
        previousArrow.alpha = previousButton.interactable ? 1f : 0.28f;
        nextArrow.alpha = nextButton.interactable ? 1f : 0.28f;
        if (valid)
        {
            float scale = Mathf.Min(1440f / tex.width, 970f / tex.height);
            pageImage.rectTransform.sizeDelta = new Vector2(tex.width * scale, tex.height * scale);
        }
        opacity = 1f;
        if (valid && fade)
        {
            opacity = 0.35f;
            fadeStart = Time.time;
            fading = true;
            if (!fadeQueued)
            {
                fadeQueued = true;
                SendCustomEventDelayedFrames(nameof(_Fade), 1);
            }
        }
        else fading = false;
        Tint();
    }

    public void _Fade()
    {
        fadeQueued = false;
        if (!fading) return;
        opacity = Mathf.Min(1f, 0.35f + (Time.time - fadeStart) * 5f);
        Tint();
        fading = opacity < 1f;
        fadeQueued = fading;
        if (fading) SendCustomEventDelayedFrames(nameof(_Fade), 1);
    }

    private void MovePage(int index)
    {
        if (index < 0 || index >= CountPages() || index == page) return;
        page = index;
        Display(true);
    }

    public void _Prev() { MovePage(page - 1); }
    public void _Next() { MovePage(page + 1); }

    public void _Settings()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        OpenSettings(Utilities.IsValid(player) && player.IsUserInVR());
    }

    private void OpenSettings(bool vr)
    {
        // Aim at the tablet once. Looking at the slider must not steer the tablet.
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!vr && Utilities.IsValid(player))
        {
            VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
            Vector3 toScreen = grip.transform.position - head.position;
            settingsBasis = head.rotation;
            if (toScreen.x * toScreen.x + toScreen.z * toScreen.z > 0.0001f)
                settingsBasis = Quaternion.LookRotation(toScreen, Vector3.up)
                    * Quaternion.Euler(Mathf.Atan2(heightCm, distanceCm) * Mathf.Rad2Deg, 0f, 0f);
        }
        reading.SetActive(false);
        desktopPosition.SetActive(!vr);
        heading.anchoredPosition = new Vector2(0f, vr ? 230f : 369f);
        commonRows.anchoredPosition = new Vector2(0f, vr ? 68f : 222f);
        actions.anchoredPosition = new Vector2(0f, vr ? -210f : -348f);
        settings.SetActive(true);
        UpdateGripTargets();
        SetSliders(sizeIndex, brightness, distanceCm, heightCm);
    }

    private void SetSliders(int size, int light, int distance, int height)
    {
        sizeSlider.SetValueWithoutNotify(size);
        brightnessSlider.SetValueWithoutNotify(light);
        distanceSlider.SetValueWithoutNotify(distance);
        heightSlider.SetValueWithoutNotify(height);
        UpdateLabels();
        TintPaper();
    }

    private int SizePercent(int index)
    {
        return index == 5 ? 200 : 50 + 25 * index;
    }

    private void UpdateLabels()
    {
        sizeLabel.text = SizePercent((int)sizeSlider.value) + "%";
        brightnessLabel.text = (int)brightnessSlider.value + "%";
        distanceLabel.text = (int)distanceSlider.value + " cm";
        heightLabel.text = (int)heightSlider.value + " cm";
    }

    private void ApplySize()
    {
        grip.transform.localScale = Vector3.one * (SizePercent(sizeIndex) * 0.01f);
        if (sizeAtPress > 0f) AdjustSizeTrack(sizeAtPress / grip.transform.localScale.x);
    }

    public void _StartDrag()
    {
        if (dragging) _EndDrag();
        dragging = true;
        UpdateGripTargets();
    }

    public void _StartSizeDrag()
    {
        if (!Utilities.IsValid(grip)) return;
        _StartDrag();
        sizeAtPress = grip.transform.localScale.x;
        trackWidth = ((RectTransform)sizeSlider.handleRect.parent).sizeDelta.x;
    }

    public void _StartDistanceDrag() { CapturePositionTrack(distanceSlider); }
    public void _StartHeightDrag() { CapturePositionTrack(heightSlider); }

    private void CapturePositionTrack(Slider slider)
    {
        _StartDrag();
        positionDrag = slider;
        RectTransform travel = (RectTransform)slider.handleRect.parent;
        trackWidth = travel.sizeDelta.x;
        pressPosition = travel.position;
        pressRotation = travel.rotation;
    }

    private void AdjustPositionTrack()
    {
        if (!Utilities.IsValid(positionDrag)) return;
        RectTransform thumb = positionDrag.handleRect;
        RectTransform travel = (RectTransform)thumb.parent;
        // Travel has no graphics. Its original plane maps the full drag even when
        // the book moves closer. Render the thumb on the actual moving slider.
        travel.SetPositionAndRotation(pressPosition, pressRotation);
        // Leave a small end margin for oblique rays at the extreme height settings.
        travel.sizeDelta = new Vector2(trackWidth * 0.96f, travel.sizeDelta.y);
        Transform slider = positionDrag.transform;
        float x = (positionDrag.normalizedValue - 0.5f) * trackWidth;
        thumb.SetPositionAndRotation(slider.TransformPoint(new Vector3(x, 0f, 0f)), slider.rotation);
    }

    // Slider.UpdateDrag converts the pointer through the handle's parent (Travel).
    // Keep that input interval stable while the visible track and thumb scale with the book.
    private void AdjustSizeTrack(float ratio)
    {
        RectTransform thumb = sizeSlider.handleRect;
        RectTransform travel = (RectTransform)thumb.parent;
        float center = ((RectTransform)sizeSlider.transform).anchoredPosition.x;
        travel.sizeDelta = new Vector2(trackWidth * ratio, travel.sizeDelta.y);
        travel.anchoredPosition = new Vector2(center * (ratio - 1f), 0f);
        float x = center + (sizeSlider.normalizedValue - 0.5f) * trackWidth;
        thumb.anchoredPosition = new Vector2(x * (1f - ratio), 0f);
    }

    public void _EndDrag()
    {
        if (Utilities.IsValid(positionDrag))
        {
            RectTransform thumb = positionDrag.handleRect;
            RectTransform travel = (RectTransform)thumb.parent;
            travel.sizeDelta = new Vector2(trackWidth, travel.sizeDelta.y);
            travel.localPosition = Vector3.zero;
            travel.localRotation = Quaternion.identity;
            // AdjustPositionTrack moves the thumb in 3D; restore z too or it floats off the panel.
            thumb.anchoredPosition3D = Vector3.zero;
            thumb.localRotation = Quaternion.identity;
            positionDrag = null;
        }
        if (sizeAtPress > 0f) AdjustSizeTrack(1f);
        sizeAtPress = 0f;
        dragging = false;
        UpdateGripTargets();
    }

    private void PositionRelativeToHead(Vector3 origin, Quaternion basis)
    {
        Vector3 offset = basis * new Vector3(0f, heightCm * 0.01f, distanceCm * 0.01f);
        grip.transform.SetPositionAndRotation(origin + offset, Quaternion.LookRotation(offset, basis * Vector3.up));
    }

    // Slider.onValueChanged -> SendCustomEvent. Keep the current drag target active.
    public void _Preview()
    {
        ApplySliders(false);
    }

    private void ApplySliders(bool reset)
    {
        if (!settings.activeSelf || !Utilities.IsValid(grip)) return;
        UpdateLabels();
        sizeIndex = (int)sizeSlider.value;
        brightness = (int)brightnessSlider.value;
        ApplySize();
        Tint();
        TintPaper();
        if (desktopPosition.activeSelf)
        {
            int distance = (int)distanceSlider.value;
            int height = (int)heightSlider.value;
            bool reposition = reset || distance != distanceCm || height != heightCm;
            distanceCm = distance;
            heightCm = height;
            VRCPlayerApi player = Networking.LocalPlayer;
            if (reposition && Utilities.IsValid(player))
            {
                Vector3 head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
                PositionRelativeToHead(head, carrying ? Quaternion.Euler(0f, carryYaw, 0f) : settingsBasis);
                AdjustPositionTrack();
            }
        }
    }

    private void CommitSettings()
    {
        if (!settings.activeSelf) return;
        _EndDrag();
        settings.SetActive(false);
        reading.SetActive(true);
        UpdateGripTargets();
    }

    public void _Back()
    {
        CommitSettings();
    }

    public void _ResetView()
    {
        _EndDrag();
        SetSliders(2, 100, 55, -8);
        ApplySliders(true);
    }
}
