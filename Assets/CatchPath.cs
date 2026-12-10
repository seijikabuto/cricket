using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[RequireComponent(typeof(LineRenderer))]
public class CatchPath : MonoBehaviour
{
    public TextAsset samples;
    public TextAsset accelerationSamples;
    public float lineWidth = 0.02f;
    [SerializeField, Min(0.01f)] private float pathScale = 1f;
    [SerializeField, Min(0.01f), Tooltip("Arrow length at an acceleration magnitude of 1.")] private float arrowLength = 0.25f;
    public int catchId = 1;
    [SerializeField, Min(0f), Tooltip("Seconds per point. Zero uses the recorded timestamps. Applied when playback starts from the beginning.")]
    private float stepTime = 0f;

    [SerializeField] private TMP_Text catchNumberText;

    [SerializeField, Min(0.01f)] private float ballDiameter = 0.15f;
    [SerializeField, Min(0.01f)] private float averagePointDiameter = 0.25f;
    [SerializeField, Min(0f), Tooltip("Minimum 3D spacing between purple points in recorded metres.")]
    private float minimumPurplePointSpacing = 0.1f;
    private float drawnPurplePointSpacing;
    private const int SamplesPerAveragePoint = 10;
    private readonly List<(Transform Marker, Vector3 Position)> averagePoints =
        new List<(Transform, Vector3)>();
    [SerializeField, Min(0.01f)] private float ballFollowSpeed = 20f;

    [SerializeField, Min(0.01f), Tooltip("Larger values require a longer change in smoothed X velocity direction.")]
    private float velocitySignAveragingTime = 0.35f;
    [SerializeField, Min(0f), Tooltip("Cumulative distance along the recorded XYZ trail before direction detection starts. Independent of Path Scale.")]
    private float minimumDirectionSwitchDistance = 0.1f;

    private RectTransform playbackEventEntries;
    private RectTransform xVelocityEntries;
    private int previousVelocitySampleIndex;
    [SerializeField, Min(0.01f)] private float xVelocityFollowSpeed = 8f;
    private TMP_Text smoothedXVelocityText;
    private TMP_Text lowestYText;
    private TMP_Text lowestYPositionWindowText;
    private TMP_Text lowestYVelocitySumsText;
    private float displayedMinimumDistance;
    private int bounceSampleIndex = -1;
    private int lowestYSampleIndex = -1;
    private float smoothedXVelocity;
    private float? targetXVelocity;
    private float averageVelocitySign;
    private int establishedVelocitySign;
    private double lastVelocityEventElapsedMs;
    private float distanceTraveled;
    private LineRenderer positionLine;

    [SerializeField, Min(0f), Tooltip("Minimum 3D jump between adjacent position readings, in metres.")]
    private float releaseMinimumPositionChange = 0.08f;
    [SerializeField, Min(0f), Tooltip("Minimum rise above the preceding acceleration magnitude average, in sensor units.")]
    private float releaseMinimumAccelerationRise = 0.2f;
    [SerializeField, Min(0f), Tooltip("Maximum time between the position jump and acceleration rise, in recorded milliseconds.")]
    private float releaseSignalWindowMs = 25f;
    [SerializeField, Min(0.1f)] private float releaseSearchSeconds = 2f;

    private MeshRenderer ballMarker;
    private TMP_Text ballMagnitudeText;
    private RectTransform ballMagnitudeCanvas;
    private Camera ballMagnitudeCamera;
    [UnityEngine.Serialization.FormerlySerializedAs("ballSpeedFollowSpeed")]
    [SerializeField, Min(0.01f)] private float ballMagnitudeFollowSpeed = 8f;
    private float? displayedBallMagnitude;
    private MeshRenderer releaseMarker;
    private int releaseSampleIndex = -1;
    private int releaseAccelerationSampleIndex = -1;
    private Rigidbody releasedBall;
    private TMP_Text launchMagnitudeText;
    private LineRenderer releaseDirectionLine;
    private Vector3 releaseDirectionWorld;
    [SerializeField] private bool showReleaseDirection = true;
    private Toggle releaseDirectionToggle;
    [SerializeField] private bool autoPauseOnDirectionSwitch = true;
    private Toggle autoPauseToggle;
    [SerializeField, Min(0.01f)] private float releaseDirectionLineLength = 2f;
    [SerializeField, Min(0.01f)] private float releaseDirectionLineWidth = 0.16f;

    [SerializeField, Min(0f), Tooltip("Launch impulse in newton-seconds per recorded magnitude unit.")]
    private float releaseImpulsePerMagnitude = 20f;


    private Material ballMarkerMaterial;
    private Material releaseMarkerMaterial;
    private Material averagePointMaterial;
    private Material releasedBallMaterial;
    [SerializeField] private bool autoFrame3D = true;
    private GameObject ownedEventSystem;
    private float drawnScale;
    private Transform accelerationArrow;
    private Mesh arrowMesh;
    private Material arrowMaterial;
    private int[] catchIds = System.Array.Empty<int>();

    [SerializeField, Min(0f), Tooltip("Distance allowance for tracking jitter, in metres.")]
    private float teleportDistanceAllowance = 0.5f;
    [SerializeField, Min(0f), Tooltip("Additional allowed distance per second between retained samples, in m/s.")]
    private float teleportMaxSpeed = 80f;

    private int drawnCatchId;
    private float loadedTeleportDistanceAllowance;
    private float loadedTeleportMaxSpeed;
    private double[] unfilteredTimes = System.Array.Empty<double>();
    private int[] retainedSampleIndices = System.Array.Empty<int>();
    private (double Time, Vector3 Value, float Magnitude)[] timeline = System.Array.Empty<(double Time, Vector3 Value, float Magnitude)>();
    private TextAsset drawnSamples;
    private TextAsset loadedAccelerationSamples;
    private (Vector3 Direction, float Magnitude)[] accelerationBySample;
    private int visibleCount;
    private bool isPlaying;
    private double elapsedMs;
    private double playbackStepMs;
    private double playbackStartedAt;

    private void Start()
    {
        positionLine = GetComponent<LineRenderer>();
        var canvas = new GameObject("Catch Playback UI", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas.transform.SetParent(transform, false);
        canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(800f, 600f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        if (catchNumberText == null)
            catchNumberText = CreateCatchNumberText(canvas.transform);

        var trailToggle = CreateVisibilityToggle(canvas.transform, "Show trail",
            new Vector2(20f, -65f), 144f, positionLine.enabled);
        trailToggle.onValueChanged.AddListener(show => positionLine.enabled = show);
        releaseDirectionToggle = CreateVisibilityToggle(canvas.transform, "Show launch line",
            new Vector2(218f, -110f), 175f, showReleaseDirection);
        releaseDirectionToggle.onValueChanged.AddListener(show => showReleaseDirection = show);
        autoPauseToggle = CreateVisibilityToggle(canvas.transform, "Auto pause",
            new Vector2(395f, -110f), 140f, autoPauseOnDirectionSwitch);
        autoPauseToggle.onValueChanged.AddListener(pause => autoPauseOnDirectionSwitch = pause);
        CreateLaunchMagnitudeText(canvas.transform);
        CreateSmoothedXVelocityText(canvas.transform);
        CreateLowestYText(canvas.transform);
        playbackEventEntries = CreatePlaybackList(canvas.transform, "Playback events", -20f);
        xVelocityEntries = CreatePlaybackList(canvas.transform, "X velocity (units/s)", -220f);
        CreateBallMarker();
        CreateBallMagnitudeText((RectTransform)canvas.transform);
        positionLine.useWorldSpace = false;
        var gradient = positionLine.colorGradient;
        gradient.mode = GradientMode.Blend;
        gradient.SetKeys(gradient.colorKeys, new[]
        {
            new GradientAlphaKey(0f, 0f),
            new GradientAlphaKey(1f, 1f)
        });
        positionLine.colorGradient = gradient;
        RefreshCatchIds();
        RefreshPath();
    }

    private TMP_Text CreateCatchNumberText(Transform canvas)
    {
        var labelObject = new GameObject("Catch Number", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObject.transform.SetParent(canvas, false);
        var label = labelObject.GetComponent<TextMeshProUGUI>();
        label.rectTransform.anchorMin = new Vector2(0f, 1f);
        label.rectTransform.anchorMax = new Vector2(0f, 1f);
        label.rectTransform.pivot = new Vector2(0f, 1f);
        label.rectTransform.anchoredPosition = new Vector2(20f, -20f);
        label.rectTransform.sizeDelta = new Vector2(260f, 48f);
        label.alignment = TextAlignmentOptions.TopLeft;
        label.fontSize = 28f;
        label.color = Color.white;
        label.raycastTarget = false;
        return label;
    }

    private Toggle CreateVisibilityToggle(Transform canvas, string caption, Vector2 position, float width, bool shown)
    {
        if (EventSystem.current == null)
        {
            ownedEventSystem = new GameObject("Catch Playback Event System",
                typeof(EventSystem), typeof(InputSystemUIInputModule));
        }

        var toggleObject = new GameObject(caption, typeof(RectTransform), typeof(Image), typeof(Toggle));
        toggleObject.transform.SetParent(canvas, false);
        var rect = (RectTransform)toggleObject.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(width, 34f);
        var background = toggleObject.GetComponent<Image>();
        background.color = new Color(0.12f, 0.16f, 0.21f, 0.95f);

        var indicatorObject = new GameObject("Checked", typeof(RectTransform), typeof(Image));
        indicatorObject.transform.SetParent(rect, false);
        var indicatorRect = (RectTransform)indicatorObject.transform;
        indicatorRect.anchorMin = indicatorRect.anchorMax = new Vector2(0f, 0.5f);
        indicatorRect.anchoredPosition = new Vector2(17f, 0f);
        indicatorRect.sizeDelta = new Vector2(14f, 14f);
        var indicator = indicatorObject.GetComponent<Image>();
        indicator.color = new Color(0.25f, 0.9f, 0.75f);
        indicator.raycastTarget = false;

        var labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObject.transform.SetParent(rect, false);
        var label = labelObject.GetComponent<TextMeshProUGUI>();
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(32f, 0f);
        label.rectTransform.offsetMax = Vector2.zero;
        label.text = caption;
        label.fontSize = 18f;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.raycastTarget = false;

        var toggle = toggleObject.GetComponent<Toggle>();
        toggle.targetGraphic = background;
        toggle.graphic = indicator;
        toggle.navigation = new Navigation { mode = Navigation.Mode.None };
        toggle.SetIsOnWithoutNotify(shown);
        return toggle;
    }

    private void CreateLaunchMagnitudeText(Transform canvas)
    {
        var labelObject = new GameObject("Launch Magnitude", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObject.transform.SetParent(canvas, false);
        launchMagnitudeText = labelObject.GetComponent<TextMeshProUGUI>();
        var rect = launchMagnitudeText.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(176f, -65f);
        rect.sizeDelta = new Vector2(210f, 34f);
        launchMagnitudeText.fontSize = 16f;
        launchMagnitudeText.alignment = TextAlignmentOptions.MidlineLeft;
        launchMagnitudeText.raycastTarget = false;
        launchMagnitudeText.text = "Launch magnitude: —";
    }

    private RectTransform CreatePlaybackList(Transform canvas, string heading, float topOffset, float rightOffset = -20f)
    {
        var panel = new GameObject(heading, typeof(RectTransform), typeof(Image), typeof(ScrollRect));
        panel.transform.SetParent(canvas, false);
        var panelRect = (RectTransform)panel.transform;
        panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = Vector2.one;
        panelRect.anchoredPosition = new Vector2(rightOffset, topOffset);
        panelRect.sizeDelta = new Vector2(240f, 190f);
        panel.GetComponent<Image>().color = new Color(0.12f, 0.16f, 0.21f, 0.95f);

        var titleObject = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
        titleObject.transform.SetParent(panelRect, false);
        var title = titleObject.GetComponent<TextMeshProUGUI>();
        title.rectTransform.anchorMin = new Vector2(0f, 1f);
        title.rectTransform.anchorMax = new Vector2(1f, 1f);
        title.rectTransform.offsetMin = new Vector2(10f, -32f);
        title.rectTransform.offsetMax = new Vector2(-10f, -6f);
        title.text = heading;
        title.fontSize = 17f;
        title.raycastTarget = false;

        var viewportObject = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewportObject.transform.SetParent(panelRect, false);
        var viewport = (RectTransform)viewportObject.transform;
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(10f, 8f);
        viewport.offsetMax = new Vector2(-10f, -34f);

        var content = new GameObject("Events", typeof(RectTransform),
            typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        content.transform.SetParent(viewport, false);
        var entries = (RectTransform)content.transform;
        entries.anchorMin = new Vector2(0f, 1f);
        entries.anchorMax = Vector2.one;
        entries.pivot = new Vector2(0.5f, 1f);
        entries.anchoredPosition = Vector2.zero;
        entries.sizeDelta = Vector2.zero;

        var layout = content.GetComponent<VerticalLayoutGroup>();
        layout.childForceExpandHeight = false;
        layout.spacing = 3f;
        content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var scroll = panel.GetComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = entries;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 20f;
        return entries;
    }

    private void AddPlaybackEvent(int index, string message)
    {
        double seconds = (timeline[index].Time - timeline[0].Time) / 1000.0;
        var entryObject = new GameObject("Playback event", typeof(RectTransform), typeof(TextMeshProUGUI));
        entryObject.transform.SetParent(playbackEventEntries, false);
        var entry = entryObject.GetComponent<TextMeshProUGUI>();
        entry.text = System.FormattableString.Invariant($"{seconds:0.000} s   ·   {message}");
        entry.fontSize = 16f;
        entry.raycastTarget = false;
    }

    private void ClearPlaybackEvents()
    {
        averageVelocitySign = 0f;
        establishedVelocitySign = 0;
        lastVelocityEventElapsedMs = 0;
        for (int i = playbackEventEntries.childCount - 1; i >= 0; i--)
        {
            var entry = playbackEventEntries.GetChild(i).gameObject;
            entry.SetActive(false);
            Destroy(entry);
        }

        playbackEventEntries.anchoredPosition = Vector2.zero;
    }

    private void CreateSmoothedXVelocityText(Transform canvas)
    {
        var labelObject = new GameObject("Smoothed X Velocity", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObject.transform.SetParent(canvas, false);
        smoothedXVelocityText = labelObject.GetComponent<TextMeshProUGUI>();
        var rect = smoothedXVelocityText.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(20f, -112f);
        rect.sizeDelta = new Vector2(275f, 50f);
        smoothedXVelocityText.fontSize = 18f;
        smoothedXVelocityText.raycastTarget = false;
    }

    private void CreateLowestYText(Transform canvas)
    {
        var labelObject = new GameObject("Lowest Y After Minimum Distance",
            typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObject.transform.SetParent(canvas, false);
        lowestYText = labelObject.GetComponent<TextMeshProUGUI>();
        var rect = lowestYText.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(20f, -170f);
        rect.sizeDelta = new Vector2(275f, 60f);
        lowestYText.fontSize = 18f;
        lowestYText.raycastTarget = false;

        var sumsObject = new GameObject("Y Velocity Sums", typeof(RectTransform), typeof(TextMeshProUGUI));
        sumsObject.transform.SetParent(canvas, false);
        lowestYVelocitySumsText = sumsObject.GetComponent<TextMeshProUGUI>();
        var sumsRect = lowestYVelocitySumsText.rectTransform;
        sumsRect.anchorMin = sumsRect.anchorMax = sumsRect.pivot = new Vector2(0f, 1f);
        sumsRect.anchoredPosition = new Vector2(20f, -225f);
        sumsRect.sizeDelta = new Vector2(275f, 65f);
        lowestYVelocitySumsText.fontSize = 16f;
        lowestYVelocitySumsText.raycastTarget = false;

        var positionWindowObject = new GameObject("Y Positions Around Lowest Y",
            typeof(RectTransform), typeof(TextMeshProUGUI));
        positionWindowObject.transform.SetParent(canvas, false);
        lowestYPositionWindowText = positionWindowObject.GetComponent<TextMeshProUGUI>();
        var positionWindowRect = lowestYPositionWindowText.rectTransform;
        positionWindowRect.anchorMin = positionWindowRect.anchorMax = positionWindowRect.pivot = new Vector2(0f, 1f);
        positionWindowRect.anchoredPosition = new Vector2(20f, -290f);
        positionWindowRect.sizeDelta = new Vector2(275f, 300f);
        lowestYPositionWindowText.enableAutoSizing = true;
        lowestYPositionWindowText.fontSizeMin = 12f;
        lowestYPositionWindowText.fontSizeMax = 16f;
        lowestYPositionWindowText.raycastTarget = false;
    }

    private void RefreshLowestY()
    {
        displayedMinimumDistance = minimumDirectionSwitchDistance;
        bounceSampleIndex = -1;
        float traveled = 0f;
        int lowestIndex = -1;
        for (int i = 0; i < timeline.Length; i++)
        {
            if (i > 0)
                traveled += Vector3.Distance(timeline[i - 1].Value, timeline[i].Value);

            if (traveled >= displayedMinimumDistance &&
                (lowestIndex < 0 || timeline[i].Value.y < timeline[lowestIndex].Value.y))
                lowestIndex = i;
        }

        if (lowestIndex != lowestYSampleIndex)
        {
            lowestYSampleIndex = lowestIndex;
            RebuildAveragePoints();
        }

        if (lowestIndex < 0)
        {
            lowestYText.text = timeline.Length == 0
                ? "Lowest Y after minimum distance\nNo samples"
                : "Lowest Y after minimum distance\nDistance not reached";
            lowestYPositionWindowText.text = string.Empty;
            lowestYVelocitySumsText.text = "bounce: false";
            return;
        }

        var lowest = timeline[lowestIndex];
        double seconds = (lowest.Time - timeline[0].Time) / 1000.0;
        lowestYText.text = System.FormattableString.Invariant(
            $"Lowest Y after minimum distance\n{lowest.Value.y:0.00000} m at {seconds:0.000} s");
        RefreshLowestYDetails(lowestIndex);
    }

    private void RefreshLowestYDetails(int lowestIndex)
    {
        const int samplesOnEachSide = 5;
        const int samplesToDisplayAfterLowest = 10;
        int first = Mathf.Max(0, lowestIndex - samplesOnEachSide);
        int last = Mathf.Min(timeline.Length - 1, lowestIndex + samplesToDisplayAfterLowest);
        int previous = Mathf.Max(0, first - 1);
        while (previous > 0 && timeline[previous - 1].Time == timeline[previous].Time)
            previous--;

        double beforeSum = 0;
        double afterSum = 0;
        int beforeCount = 0;
        int afterCount = 0;
        var text = new System.Text.StringBuilder("Samples around lowest Y\nTime (s)<pos=82px>Y (m)<pos=162px>Magnitude");
        for (int i = first; i <= last; i++)
        {
            double seconds = (timeline[i].Time - timeline[0].Time) / 1000.0;
            if (TryGetAxisVelocity(i, previous, vertical: true, out double velocity))
            {
                previous = i;
                if (i < lowestIndex)
                {
                    beforeSum += velocity;
                    beforeCount++;
                }
                else if (i > lowestIndex && i <= lowestIndex + samplesOnEachSide)
                {
                    afterSum += velocity;
                    afterCount++;
                }
            }

            text.AppendLine();
            if (i == lowestIndex)
                text.Append("<b>* ");

            string magnitude = accelerationBySample != null
                ? accelerationBySample[i].Magnitude.ToString("0.000", CultureInfo.InvariantCulture)
                : "—";
            text.Append(System.FormattableString.Invariant(
                $"{seconds:0.000}<pos=82px>{timeline[i].Value.y:0.00000}<pos=162px>{magnitude}"));
            if (i == lowestIndex)
                text.Append("</b>");
        }

        bool isBounce = beforeCount > 0 && afterCount > 0 && beforeSum < 0 && afterSum > 0;
        if (isBounce)
            bounceSampleIndex = lowestIndex;

        lowestYPositionWindowText.text = text.ToString();
        string before = beforeCount > 0 ? beforeSum.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture) : "—";
        string after = afterCount > 0 ? afterSum.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture) : "—";
        lowestYVelocitySumsText.text =
            $"Y velocity sums (m/s)<pos=168px>bounce: {(isBounce ? "true" : "false")}\nBefore ({beforeCount}/{samplesOnEachSide}): {before}\nAfter ({afterCount}/{samplesOnEachSide}): {after}";
    }

    private bool TryGetAxisVelocity(int index, int previousIndex, bool vertical, out double velocity)
    {
        var current = timeline[index];
        var previous = timeline[previousIndex];
        double seconds = (current.Time - previous.Time) / 1000.0;
        Vector3 displacement = current.Value - previous.Value;
        velocity = seconds > 0 ? (vertical ? displacement.y : displacement.x) / seconds : 0;
        return seconds > 0;
    }

    private void UpdateSmoothedXVelocity()
    {
        if (!targetXVelocity.HasValue)
            return;

        float blend = 1f - Mathf.Exp(-xVelocityFollowSpeed * Time.unscaledDeltaTime);
        smoothedXVelocity = Mathf.Lerp(smoothedXVelocity, targetXVelocity.Value, blend);
        smoothedXVelocityText.text = System.FormattableString.Invariant(
            $"Smoothed X velocity\n{smoothedXVelocity:+0.000;-0.000;0.000} units/s");
        UpdateVelocityDirectionEvent();
    }

    private void UpdateVelocityDirectionEvent()
    {
        double playbackDeltaSeconds = (elapsedMs - lastVelocityEventElapsedMs) / 1000.0;
        lastVelocityEventElapsedMs = elapsedMs;
        if (playbackDeltaSeconds <= 0 || visibleCount == 0 ||
            distanceTraveled < minimumDirectionSwitchDistance)
            return;

        const float velocityDeadZone = 0.001f;
        float sign = Mathf.Abs(smoothedXVelocity) < velocityDeadZone ? 0f : Mathf.Sign(smoothedXVelocity);
        float blend = 1f - Mathf.Exp(-(float)playbackDeltaSeconds / velocitySignAveragingTime);
        averageVelocitySign = Mathf.Lerp(averageVelocitySign, sign, blend);

        const float dominanceThreshold = 0.6f;
        if (Mathf.Abs(averageVelocitySign) < dominanceThreshold)
            return;

        int direction = averageVelocitySign > 0f ? 1 : -1;
        if (establishedVelocitySign != 0 && direction != establishedVelocitySign)
        {
            string message = direction > 0 ? "Direction switch to +X" : "Direction switch to −X";
            AddPlaybackEvent(visibleCount - 1, message);
            if (autoPauseOnDirectionSwitch)
                isPlaying = false;
        }

        establishedVelocitySign = direction;
    }

    private void RecordXVelocity(int index)
    {
        var current = timeline[index];
        if (index == 0)
        {
            previousVelocitySampleIndex = index;
            return;
        }

        distanceTraveled += Vector3.Distance(timeline[index - 1].Value, current.Value);
        if (!TryGetAxisVelocity(index, previousVelocitySampleIndex, vertical: false, out double vx))
            return;

        targetXVelocity = (float)vx;
        double timeSeconds = (current.Time - timeline[0].Time) / 1000.0;
        previousVelocitySampleIndex = index;

        const int historyLimit = 100;
        TMP_Text entry;
        if (xVelocityEntries.childCount < historyLimit)
        {
            var entryObject = new GameObject("X velocity sample", typeof(RectTransform), typeof(TextMeshProUGUI));
            entryObject.transform.SetParent(xVelocityEntries, false);
            entry = entryObject.GetComponent<TextMeshProUGUI>();
            entry.fontSize = 16f;
            entry.raycastTarget = false;
        }
        else
        {
            entry = xVelocityEntries.GetChild(historyLimit - 1).GetComponent<TMP_Text>();
        }

        entry.transform.SetAsFirstSibling();
        entry.text = System.FormattableString.Invariant($"{timeSeconds:0.000} s   ·   {vx:+0.000;-0.000;0.000}");
    }

    private void ResetXVelocity()
    {
        ClearAveragePoints();
        distanceTraveled = 0f;
        releaseSampleIndex = -1;
        releaseAccelerationSampleIndex = -1;
        DestroyReleasedBall();
        releaseMarker.enabled = false;
        targetXVelocity = null;
        displayedBallMagnitude = null;
        ballMagnitudeText.enabled = false;
        smoothedXVelocity = 0f;
        smoothedXVelocityText.text = "Smoothed X velocity\n—";
        previousVelocitySampleIndex = 0;
        for (int i = xVelocityEntries.childCount - 1; i >= 0; i--)
        {
            var entry = xVelocityEntries.GetChild(i);
            entry.gameObject.SetActive(false);
            entry.SetParent(null, false);
            Destroy(entry.gameObject);
        }

        xVelocityEntries.anchoredPosition = Vector2.zero;
    }

    private void CreateBallMarker()
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        ballMarkerMaterial = new Material(shader) { color = Color.white };
        releaseMarkerMaterial = new Material(shader) { color = Color.red };
        averagePointMaterial = new Material(shader) { color = new Color(0.8f, 0.45f, 1f) };
        releasedBallMaterial = new Material(shader) { color = new Color(0.25f, 0.85f, 1f) };

        ballMarker = CreateSphere("Ball", ballMarkerMaterial, physical: false).GetComponent<MeshRenderer>();
        releaseMarker = CreateSphere("Estimated Release Marker", releaseMarkerMaterial, physical: false)
            .GetComponent<MeshRenderer>();
        ballMarker.enabled = false;
        releaseMarker.enabled = false;
    }

    private GameObject CreateSphere(string label, Material material, bool physical)
    {
        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = label;
        sphere.layer = gameObject.layer;
        sphere.GetComponent<MeshRenderer>().sharedMaterial = material;
        if (!physical)
        {
            sphere.transform.SetParent(transform, false);
            var collider = sphere.GetComponent<SphereCollider>();
            collider.enabled = false;
            Destroy(collider);
        }

        return sphere;
    }

    private void FrameCatchIn3D()
    {
        if (!autoFrame3D || timeline.Length == 0)
            return;

        if (ballMagnitudeCamera == null)
            ballMagnitudeCamera = Camera.main;
        if (ballMagnitudeCamera == null)
            return;

        var camera = ballMagnitudeCamera;
        camera.orthographic = false;
        Vector3 first = transform.TransformPoint(timeline[0].Value * drawnScale);
        var bounds = new Bounds(first, Vector3.zero);
        for (int i = 1; i < timeline.Length; i++)
            bounds.Encapsulate(transform.TransformPoint(timeline[i].Value * drawnScale));

        float radius = Mathf.Max(bounds.extents.magnitude, ballDiameter);
        float halfVertical = camera.fieldOfView * Mathf.Deg2Rad * 0.5f;
        float halfHorizontal = Mathf.Atan(Mathf.Tan(halfVertical) * camera.aspect);
        float distance = radius * 1.15f / Mathf.Sin(Mathf.Min(halfVertical, halfHorizontal));
        Vector3 viewOffset = new Vector3(0.4f, 0.35f, -1f).normalized;
        camera.transform.SetPositionAndRotation(bounds.center + viewOffset * distance,
            Quaternion.LookRotation(-viewOffset, Vector3.up));
        camera.farClipPlane = Mathf.Max(camera.farClipPlane, distance + radius * 2f);
    }

    private void CreateBallMagnitudeText(RectTransform canvas)
    {
        ballMagnitudeCanvas = canvas;
        var labelObject = new GameObject("Ball Magnitude", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObject.transform.SetParent(canvas, false);
        ballMagnitudeText = labelObject.GetComponent<TextMeshProUGUI>();
        var rect = ballMagnitudeText.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(125f, 26f);
        ballMagnitudeText.fontSize = 18f;
        ballMagnitudeText.fontStyle = FontStyles.Bold;
        ballMagnitudeText.raycastTarget = false;
        ballMagnitudeText.enabled = false;
    }

    private void UpdateBallMagnitudeText()
    {
        if (ballMagnitudeCamera == null)
            ballMagnitudeCamera = Camera.main;

        if (visibleCount == 0 || accelerationBySample == null || !ballMarker.enabled || ballMagnitudeCamera == null)
        {
            ballMagnitudeText.enabled = false;
            return;
        }

        Vector3 screen = ballMagnitudeCamera.WorldToScreenPoint(ballMarker.transform.position);
        if (screen.z <= 0 || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                ballMagnitudeCanvas, new Vector2(screen.x, screen.y), null, out Vector2 position))
        {
            ballMagnitudeText.enabled = false;
            return;
        }

        float targetMagnitude = accelerationBySample[visibleCount - 1].Magnitude;
        float blend = 1f - Mathf.Exp(-ballMagnitudeFollowSpeed * Time.unscaledDeltaTime);
        displayedBallMagnitude = Mathf.Lerp(displayedBallMagnitude ?? targetMagnitude, targetMagnitude, blend);
        ballMagnitudeText.text = System.FormattableString.Invariant($"Mag {displayedBallMagnitude.Value:0.000}");
        ballMagnitudeText.rectTransform.anchoredPosition = position + new Vector2(12f, 14f);
        ballMagnitudeText.enabled = true;
    }

    private void UpdateBallMarker()
    {
        if (visibleCount == 0)
        {
            ballMarker.enabled = false;
            return;
        }

        Vector3 target = timeline[visibleCount - 1].Value * drawnScale;
        float blend = 1f - Mathf.Exp(-ballFollowSpeed * Time.unscaledDeltaTime);
        ballMarker.transform.localPosition = ballMarker.enabled
            ? Vector3.Lerp(ballMarker.transform.localPosition, target, blend)
            : target;
        ballMarker.transform.localScale = Vector3.one * ballDiameter;
        ballMarker.enabled = true;
    }

    private void RefreshCatchIds()
    {
        var ids = new SortedSet<int>();
        if (samples != null)
        {
            foreach (string row in samples.text.Split('\n'))
            {
                int comma = row.IndexOf(',');
                if (comma > 0 && int.TryParse(row.Substring(0, comma), out int id))
                    ids.Add(id);
            }
        }

        catchIds = ids.ToArray();
    }

    private void ChangeCatch(int direction)
    {
        int index = System.Array.BinarySearch(catchIds, catchId);
        if (index >= 0)
            index += direction;
        else
            index = ~index + (direction < 0 ? -1 : 0);

        if (index >= 0 && index < catchIds.Length)
            catchId = catchIds[index];
    }

    private void Update()
    {
        if (samples != drawnSamples)
            RefreshCatchIds();

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.leftArrowKey.wasPressedThisFrame)
                ChangeCatch(-1);
            else if (keyboard.rightArrowKey.wasPressedThisFrame)
                ChangeCatch(1);
        }

        if (samples != drawnSamples || catchId != drawnCatchId ||
            teleportDistanceAllowance != loadedTeleportDistanceAllowance || teleportMaxSpeed != loadedTeleportMaxSpeed)
            RefreshPath();
        else if (accelerationSamples != loadedAccelerationSamples)
        {
            RefreshAcceleration();
            RefreshLowestY();
        }

        if (displayedMinimumDistance != minimumDirectionSwitchDistance)
            RefreshLowestY();

        positionLine.widthMultiplier = lineWidth;
        if (drawnPurplePointSpacing != minimumPurplePointSpacing)
            RebuildAveragePoints();

        if (drawnScale != pathScale)
        {
            drawnScale = pathScale;
            FrameCatchIn3D();
            UpdatePositionLine(0);
            foreach (var point in averagePoints)
                point.Marker.localPosition = point.Position * drawnScale;
        }

        if (keyboard?.spaceKey.wasPressedThisFrame == true && timeline.Length > 0)
        {
            if (isPlaying)
            {
                AdvancePlayback();
                isPlaying = false;
                UpdateVisualization();
                return;
            }

            if (visibleCount == timeline.Length)
            {
                elapsedMs = 0;
                visibleCount = 0;
                positionLine.positionCount = 0;
                ballMarker.enabled = false;
                ClearPlaybackEvents();
                ResetXVelocity();
            }

            if (visibleCount == 0)
            {
                playbackStepMs = stepTime * 1000.0;
                releaseSampleIndex = FindReleaseSample();
            }

            playbackStartedAt = Time.unscaledTimeAsDouble - elapsedMs / 1000.0;
            isPlaying = true;
        }

        if (isPlaying)
            AdvancePlayback();

        UpdateVisualization();
    }

    private void AdvancePlayback()
    {
        elapsedMs = (Time.unscaledTimeAsDouble - playbackStartedAt) * 1000.0;
        double firstSampleTime = timeline[0].Time;
        int nextCount = visibleCount;
        while (nextCount < timeline.Length &&
               (playbackStepMs > 0 ? nextCount * playbackStepMs : timeline[nextCount].Time - firstSampleTime) <= elapsedMs)
            nextCount++;

        if (nextCount != visibleCount)
        {
            int previousCount = visibleCount;
            visibleCount = nextCount;
            UpdatePositionLine(previousCount);
            if (releaseSampleIndex >= previousCount && releaseSampleIndex < nextCount)
            {
                releaseMarker.enabled = true;
                AddPlaybackEvent(releaseSampleIndex, "Estimated release");
                LaunchReleasedBall(releaseSampleIndex);
            }

            if (bounceSampleIndex >= previousCount && bounceSampleIndex < nextCount)
                AddPlaybackEvent(bounceSampleIndex, "Bounce");

            for (int index = previousCount; index < nextCount; index++)
            {
                RecordXVelocity(index);
                if (releaseSampleIndex >= 0 && index >= releaseSampleIndex && index <= lowestYSampleIndex &&
                    (index - releaseSampleIndex + 1) % SamplesPerAveragePoint == 0)
                    AddAveragePoint(index);
            }
        }

        if (visibleCount == timeline.Length)
            isPlaying = false;
    }

    private void AddAveragePoint(int lastIndex)
    {
        Vector3 position = GetAveragePointPosition(lastIndex);
        foreach (var point in averagePoints)
        {
            if (PurplePointsTooClose(position, point.Position))
                return;
        }
        var marker = CreateSphere("Average Position", averagePointMaterial, physical: false);
        marker.transform.localPosition = position * drawnScale;
        marker.transform.localScale = Vector3.one * averagePointDiameter;
        averagePoints.Add((marker.transform, position));
    }

    private Vector3 GetAveragePointPosition(int lastIndex)
    {
        Vector3 sum = Vector3.zero;
        for (int i = lastIndex - SamplesPerAveragePoint + 1; i <= lastIndex; i++)
            sum += timeline[i].Value;

        return sum / SamplesPerAveragePoint;
    }

    private bool PurplePointsTooClose(Vector3 a, Vector3 b)
    {
        float squaredDistance = (a - b).sqrMagnitude;
        return squaredDistance == 0f || squaredDistance < minimumPurplePointSpacing * minimumPurplePointSpacing;
    }

    private void RebuildAveragePoints()
    {
        drawnPurplePointSpacing = minimumPurplePointSpacing;
        ClearAveragePoints();
        if (releaseSampleIndex < 0)
            return;

        int end = Mathf.Min(lowestYSampleIndex, visibleCount - 1);
        for (int index = releaseSampleIndex + SamplesPerAveragePoint - 1; index <= end;
             index += SamplesPerAveragePoint)
            AddAveragePoint(index);
    }

    private void ClearAveragePoints()
    {
        foreach (var point in averagePoints)
            Destroy(point.Marker.gameObject);

        averagePoints.Clear();
    }

    private void UpdatePositionLine(int startIndex)
    {
        positionLine.positionCount = visibleCount;
        for (int i = startIndex; i < visibleCount; i++)
            positionLine.SetPosition(i, timeline[i].Value * drawnScale);
    }

    private int FindReleaseSample()
    {
        releaseAccelerationSampleIndex = -1;
        if (accelerationBySample == null || timeline.Length == 0)
            return -1;

        const int baselineSteps = 5;
        const int followThroughSteps = 4;
        int end = bounceSampleIndex >= 0 ? bounceSampleIndex : timeline.Length;
        double searchEnd = timeline[0].Time + releaseSearchSeconds * 1000.0;

        for (int i = baselineSteps + 1;
             i + followThroughSteps < end && timeline[i].Time <= searchEnd;
             i++)
        {
            if (timeline[i].Time <= timeline[i - 1].Time)
                continue;

            Vector3 jump = timeline[i].Value - timeline[i - 1].Value;
            float jumpDistance = jump.magnitude;
            if (jumpDistance <= 0f || jumpDistance < releaseMinimumPositionChange)
                continue;

            float earlierDistance = 0f;
            for (int j = i - baselineSteps; j < i; j++)
                earlierDistance += Vector3.Distance(timeline[j].Value, timeline[j - 1].Value);

            if (jumpDistance < 2f * earlierDistance / baselineSteps)
                continue;

            Vector3 followThrough = timeline[i + followThroughSteps].Value - timeline[i].Value;
            if (Vector3.Dot(followThrough, jump.normalized) < jumpDistance * 0.5f)
                continue;

            double candidateTime = timeline[i].Time;
            int sample = i;
            while (sample > baselineSteps && candidateTime - timeline[sample - 1].Time <= releaseSignalWindowMs)
                sample--;

            int strongestSample = -1;
            float strongestRise = 0f;
            for (; sample < end && timeline[sample].Time - candidateTime <= releaseSignalWindowMs; sample++)
            {
                float earlierMagnitude = 0f;
                for (int j = sample - baselineSteps; j < sample; j++)
                    earlierMagnitude += accelerationBySample[j].Magnitude;

                float rise = accelerationBySample[sample].Magnitude - earlierMagnitude / baselineSteps;
                if (rise > strongestRise && rise >= releaseMinimumAccelerationRise)
                {
                    strongestRise = rise;
                    strongestSample = sample;
                }
            }

            if (strongestSample >= 0)
            {
                releaseAccelerationSampleIndex = strongestSample;
                return i;
            }
        }

        return -1;
    }

    private void LaunchReleasedBall(int index)
    {
        if (accelerationBySample == null || releaseAccelerationSampleIndex < 0)
            return;

        DestroyReleasedBall();
        var origin = timeline[index];
        Vector3 direction = EstimateReleasedBallDirection(index);
        float magnitude = accelerationBySample[releaseAccelerationSampleIndex].Magnitude;

        var ball = CreateSphere("Released Physics Ball", releasedBallMaterial, physical: true);
        releaseMarker.transform.localPosition = origin.Value * drawnScale;
        ball.transform.position = releaseMarker.transform.position;
        ball.transform.localScale = Vector3.one * ballDiameter;
        ball.layer = gameObject.layer;

        releasedBall = ball.AddComponent<Rigidbody>();
        releasedBall.isKinematic = true;
        releasedBall.position = releaseMarker.transform.position;
        Vector3 impulse = transform.TransformDirection(direction) * (magnitude * releaseImpulsePerMagnitude);
        DrawReleaseDirection(releasedBall.position, impulse);
        StartCoroutine(ApplyReleaseImpulseNextFrame(releasedBall, impulse, magnitude));
    }

    private void DrawReleaseDirection(Vector3 origin, Vector3 impulse)
    {
        if (impulse.sqrMagnitude <= 0f)
            return;

        var lineObject = new GameObject("Release Direction Debug Line", typeof(LineRenderer));
        lineObject.transform.SetParent(transform, false);
        releaseDirectionLine = lineObject.GetComponent<LineRenderer>();
        releaseDirectionLine.useWorldSpace = true;
        releaseDirectionLine.sharedMaterial = positionLine.sharedMaterial;
        releaseDirectionLine.startColor = Color.yellow;
        releaseDirectionLine.endColor = Color.yellow;
        releaseDirectionLine.widthMultiplier = releaseDirectionLineWidth;
        releaseDirectionLine.sortingLayerID = releaseMarker.sortingLayerID;
        releaseDirectionLine.sortingOrder = releaseMarker.sortingOrder + 2;
        releaseDirectionLine.positionCount = 2;
        releaseDirectionLine.SetPosition(0, origin);
        releaseDirectionWorld = impulse.normalized;
        releaseDirectionLine.SetPosition(1, origin + releaseDirectionWorld * releaseDirectionLineLength);
        releaseDirectionLine.enabled = showReleaseDirection;
    }

    private System.Collections.IEnumerator ApplyReleaseImpulseNextFrame(Rigidbody ball, Vector3 impulse, float magnitude)
    {
        yield return null;
        if (ball == null || ball != releasedBall)
            yield break;

        ball.isKinematic = false;
        ball.useGravity = true;
        ball.interpolation = RigidbodyInterpolation.Interpolate;
        ball.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        ball.AddForce(impulse, ForceMode.Impulse);
        if (impulse.sqrMagnitude > 0f)
            launchMagnitudeText.text = System.FormattableString.Invariant($"Launch magnitude: {magnitude:0.000}");
    }

    private Vector3 EstimateReleasedBallDirection(int index)
    {
        const int launchPointCount = 3;
        var points = new List<Vector3>(launchPointCount);
        for (int lastIndex = index + SamplesPerAveragePoint - 1;
             lastIndex <= lowestYSampleIndex && points.Count < launchPointCount;
             lastIndex += SamplesPerAveragePoint)
        {
            Vector3 candidate = GetAveragePointPosition(lastIndex);
            if (!points.Exists(point => PurplePointsTooClose(candidate, point)))
                points.Add(candidate);
        }

        if (points.Count < launchPointCount)
            return Vector3.zero;

        Vector3 target = (points[0] + points[1] + points[2]) / launchPointCount;
        return (target - timeline[index].Value).normalized;
    }

    private void DestroyReleasedBall()
    {
        if (releasedBall != null)
            Destroy(releasedBall.gameObject);

        releasedBall = null;
        if (launchMagnitudeText != null)
            launchMagnitudeText.text = "Launch magnitude: —";
        if (releaseDirectionLine != null)
            Destroy(releaseDirectionLine.gameObject);

        releaseDirectionLine = null;
    }

    private void UpdateVisualization()
    {
        UpdateSmoothedXVelocity();
        UpdateBallMarker();
        UpdateBallMagnitudeText();
        if (autoPauseToggle.isOn != autoPauseOnDirectionSwitch)
            autoPauseToggle.SetIsOnWithoutNotify(autoPauseOnDirectionSwitch);

        if (releaseDirectionToggle.isOn != showReleaseDirection)
            releaseDirectionToggle.SetIsOnWithoutNotify(showReleaseDirection);

        if (releaseDirectionLine != null)
        {
            releaseDirectionLine.enabled = showReleaseDirection;
            releaseDirectionLine.widthMultiplier = releaseDirectionLineWidth;
            if (showReleaseDirection)
            {
                Vector3 origin = releaseDirectionLine.GetPosition(0);
                releaseDirectionLine.SetPosition(1, origin + releaseDirectionWorld * releaseDirectionLineLength);
            }
        }
        if (releaseMarker.enabled)
        {
            releaseMarker.transform.localPosition = timeline[releaseSampleIndex].Value * drawnScale;
            releaseMarker.transform.localScale = Vector3.one * (ballDiameter * 1.35f);
        }
        if (visibleCount == 0 || accelerationBySample == null)
        {
            HideArrow();
            return;
        }

        var sample = accelerationBySample[visibleCount - 1];
        Vector3 direction = sample.Direction;
        float magnitude = sample.Magnitude;
        if (direction.sqrMagnitude == 0f || magnitude <= 0f)
        {
            HideArrow();
            return;
        }

        if (accelerationArrow == null)
            CreateArrow();

        accelerationArrow.localRotation = Quaternion.FromToRotation(Vector3.right, direction.normalized);
        accelerationArrow.localScale = Vector3.one * (arrowLength * magnitude);
        accelerationArrow.gameObject.SetActive(true);
    }

    private void CreateArrow()
    {
        var arrow = new GameObject("Acceleration Arrow", typeof(MeshFilter), typeof(MeshRenderer));
        accelerationArrow = arrow.transform;
        accelerationArrow.SetParent(transform, false);

        arrowMesh = new Mesh { name = "Acceleration Arrow" };
        arrowMesh.vertices = new[]
        {
            new Vector3(0f, -0.07f, 0f),
            new Vector3(0f, 0.07f, 0f),
            new Vector3(0.7f, 0.07f, 0f),
            new Vector3(0.7f, -0.07f, 0f),
            new Vector3(0.7f, 0.21f, 0f),
            new Vector3(1f, 0f, 0f),
            new Vector3(0.7f, -0.21f, 0f)
        };
        arrowMesh.colors = Enumerable.Repeat(Color.white, arrowMesh.vertexCount).ToArray();
        arrowMesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6 };
        arrowMesh.RecalculateBounds();
        arrow.GetComponent<MeshFilter>().sharedMesh = arrowMesh;

        var renderer = arrow.GetComponent<MeshRenderer>();
        var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
        if (shader != null)
        {
            arrowMaterial = new Material(shader);
            renderer.sharedMaterial = arrowMaterial;
        }

    }

    private void HideArrow()
    {
        if (accelerationArrow != null)
            accelerationArrow.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        DestroyReleasedBall();
        ClearAveragePoints();
        Destroy(ballMarkerMaterial);
        Destroy(releaseMarkerMaterial);
        Destroy(averagePointMaterial);
        Destroy(releasedBallMaterial);
        if (ballMarker != null)
            Destroy(ballMarker.gameObject);
        if (releaseMarker != null)
            Destroy(releaseMarker.gameObject);
        if (ownedEventSystem != null)
            Destroy(ownedEventSystem);

        Destroy(arrowMesh);
        Destroy(arrowMaterial);
        if (accelerationArrow != null)
            Destroy(accelerationArrow.gameObject);
    }

    private void RefreshPath()
    {
        ResetXVelocity();
        ClearPlaybackEvents();
        drawnSamples = samples;
        drawnScale = pathScale;
        positionLine.positionCount = 0;
        drawnCatchId = catchId;
        if (catchNumberText != null)
            catchNumberText.text = $"Catch {catchId}";

        visibleCount = 0;
        elapsedMs = 0;
        isPlaying = false;
        loadedTeleportDistanceAllowance = teleportDistanceAllowance;
        loadedTeleportMaxSpeed = teleportMaxSpeed;
        var unfiltered = drawnSamples != null
            ? ReadTimeline(drawnSamples)
            : System.Array.Empty<(double Time, Vector3 Value, float Magnitude)>();
        unfilteredTimes = unfiltered.Select(sample => sample.Time).ToArray();
        retainedSampleIndices = FindRetainedSamples(unfiltered);
        timeline = retainedSampleIndices.Select(index => unfiltered[index]).ToArray();
        FrameCatchIn3D();
        RefreshAcceleration();
        RefreshLowestY();

        if (accelerationArrow != null)
            accelerationArrow.localRotation = Quaternion.identity;
        UpdateVisualization();
    }

    private int[] FindRetainedSamples((double Time, Vector3 Value, float Magnitude)[] positions)
    {
        var retained = new List<int>(positions.Length);
        int previous = -1;
        for (int i = 0; i < positions.Length; i++)
        {
            if (previous >= 0)
            {
                var current = positions[i];
                var last = positions[previous];
                double seconds = (current.Time - last.Time) / 1000.0;
                Vector3 delta = current.Value - last.Value;
                double maxDistance = teleportDistanceAllowance + teleportMaxSpeed * seconds;
                double distanceSquared = (double)delta.x * delta.x +
                    (double)delta.y * delta.y + (double)delta.z * delta.z;
                if (distanceSquared > maxDistance * maxDistance)
                    continue;
            }

            retained.Add(i);
            previous = i;
        }

        return retained.ToArray();
    }

    private void RefreshAcceleration()
    {
        loadedAccelerationSamples = accelerationSamples;
        accelerationBySample = null;
        if (accelerationSamples == null || timeline.Length == 0)
            return;

        var acceleration = ReadTimeline(accelerationSamples, readMagnitude: true);
        if (acceleration.Length != unfilteredTimes.Length ||
            acceleration.Where((sample, index) => sample.Time != unfilteredTimes[index]).Any())
        {
            Debug.LogWarning($"Catch {catchId}: position and acceleration samples do not share the same timestamps.", this);
            return;
        }

        accelerationBySample = retainedSampleIndices
            .Select(index =>
            {
                var sample = acceleration[index];
                return (sample.Value, sample.Magnitude);
            }).ToArray();
    }

    private (double Time, Vector3 Value, float Magnitude)[] ReadTimeline(TextAsset source, bool readMagnitude = false)
    {
        var catchSamples = new List<(double Time, Vector3 Value, float Magnitude)>();
        foreach (string row in source.text.Split('\n'))
        {
            string[] fields = row.TrimEnd('\r').Split(',');
            if ((fields.Length != 5 && (!readMagnitude || fields.Length != 6)) ||
                !int.TryParse(fields[0], out int id) ||
                id != catchId)
                continue;

            double time = double.Parse(fields[1], CultureInfo.InvariantCulture);
            var position = new Vector3(
                float.Parse(fields[2], CultureInfo.InvariantCulture),
                float.Parse(fields[3], CultureInfo.InvariantCulture),
                float.Parse(fields[4], CultureInfo.InvariantCulture));
            float magnitude = 0f;
            if (readMagnitude)
            {
                if (fields.Length == 6)
                    magnitude = float.Parse(fields[5], CultureInfo.InvariantCulture);
                else
                    magnitude = position.magnitude;
            }

            catchSamples.Add((time, position, magnitude));
        }

        return catchSamples.OrderBy(sample => sample.Time).ToArray();
    }
}
