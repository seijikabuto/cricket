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
    private readonly List<(Transform Marker, Vector3 Position, int SampleIndex)> averagePoints =
        new List<(Transform, Vector3, int)>();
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
    private TMP_Text impactMagnitudeText;
    private TMP_Text contactOutcomeText;
    private int catchContactSampleIndex = -1;
    [SerializeField] private bool showPredictedPath = true;
    [SerializeField, Tooltip("Assumed ground height in recorded metres for the predicted path.")]
    private float predictionGroundY;

    private LineRenderer predictionLine;
    private LineRenderer incomingBounceLine;
    private LineRenderer averageBounceLine;
    private Vector3 averageBounceDirection;
    private Vector3 incomingBounceDirection;
    [SerializeField, Min(0.01f)] private float incomingBounceLineLength = 1f;
    private Vector3[] predictedPositions = System.Array.Empty<Vector3>();
    private int renderedPredictionBounce = -1;
    private int reboundSampleIndex = -1;
    [SerializeField, Range(0.05f, 0.95f), Tooltip("Maximum outgoing speed divided by incoming speed to count as a catch.")]
    private float catchSpeedRetention = 0.25f;
    private int displayedImpactSample = -2;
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

    [SerializeField, Min(0f), Tooltip("Minimum rise above the preceding acceleration magnitude average, in sensor units.")]
    private float releaseMinimumAccelerationRise = 0.2f;
    [SerializeField, Min(0.1f)] private float releaseSearchSeconds = 2f;
    [SerializeField, Range(0.05f, 1f), Tooltip("Minimum sustained XZ speed as a fraction of the arc's reference speed.")]
    private float releaseRelativeSpeed = 0.65f;
    [SerializeField, Range(0.05f, 1f), Tooltip("Minimum increase in XZ speed as a fraction of the arc's reference speed.")]
    private float releaseRelativeSpeedIncrease = 0.3f;
    [SerializeField, Min(1f), Tooltip("Maximum recorded milliseconds after confirmed XZ motion onset to look for a release magnitude peak.")]
    private float releasePeakWindowMs = 120f;
    [SerializeField, Min(1f), Tooltip("Maximum recorded milliseconds before confirmed XZ motion onset to look for a release magnitude peak.")]
    private float releasePeakLookbackMs = 250f;
    [SerializeField, Range(0f, 1f), Tooltip("Minimum prominence relative to the strongest motion-qualified release peak.")]
    private float releasePeakRelativeProminence = 0.35f;
    [SerializeField, Min(0f), Tooltip("Minimum magnitude rise above the previous five retained samples.")]
    private float bounceMinimumMagnitudeRise = 0.2f;
    [SerializeField, Min(0f), Tooltip("Recorded milliseconds to ignore after the release pulse.")]
    private float bounceReleaseIgnoreMs = 75f;

    private MeshRenderer ballMarker;
    private TMP_Text ballMagnitudeText;
    private RectTransform ballMagnitudeCanvas;
    private Camera ballMagnitudeCamera;
    [UnityEngine.Serialization.FormerlySerializedAs("ballSpeedFollowSpeed")]
    [SerializeField, Min(0.01f)] private float ballMagnitudeFollowSpeed = 8f;
    private float? displayedBallMagnitude;
    private MeshRenderer releaseMarker;
    private MeshRenderer bounceMarker;
    private int releaseSampleIndex = -1;
    private int releaseAccelerationSampleIndex = -1;
    private TMP_Text releaseMagnitudeText;
    private LineRenderer releaseDirectionLine;
    private Vector3 releaseDirectionWorld;
    [SerializeField] private bool showReleaseDirection = true;
    private Toggle releaseDirectionToggle;
    [SerializeField] private bool autoPauseOnDirectionSwitch = true;
    private Toggle autoPauseToggle;
    [SerializeField] private bool autoPauseAtContact = true;
    private Toggle contactPauseToggle;
    [SerializeField, Min(0.01f)] private float releaseDirectionLineLength = 2f;
    [SerializeField, Min(0.01f)] private float releaseDirectionLineWidth = 0.16f;



    private Material ballMarkerMaterial;
    private Material releaseMarkerMaterial;
    private Material averagePointMaterial;
    [SerializeField] private bool autoFrame3D = true;
    private GameObject ownedEventSystem;
    private float drawnScale;
    private Transform accelerationArrow;
    private Mesh arrowMesh;
    private Material arrowMaterial;
    private int[] catchIds = System.Array.Empty<int>();

    [SerializeField, Min(0.01f), Tooltip("Hard limit on distance between retained samples, in metres.")]
    private float teleportMaximumJump = 2f;
    [SerializeField, Min(0.01f), Tooltip("Hard limit on implied speed between retained samples, in m/s.")]
    private float teleportSpeedLimit = 60f;

    private int drawnCatchId;
    private float loadedTeleportMaximumJump;
    private float loadedTeleportSpeedLimit;
    private double[] unfilteredTimes = System.Array.Empty<double>();
    private int[] retainedSampleIndices = System.Array.Empty<int>();
    private (double Time, Vector3 Value, float Magnitude)[] timeline = System.Array.Empty<(double Time, Vector3 Value, float Magnitude)>();
    private TextAsset drawnSamples;
    private TextAsset loadedAccelerationSamples;
    private (Vector3 Direction, float Magnitude)[] accelerationBySample;
    private Texture2D accelerationGraphTexture;
    private RawImage accelerationGraphPlot;
    private RectTransform accelerationGraphCursor;
    private RectTransform accelerationGraphRelease;
    private TMP_Text accelerationGraphDuration;
    private TMP_Text accelerationGraphStatus;
    private TMP_Text accelerationGraphScale;
    private int lastGraphSample = -2;
    private int lastGraphRelease = -2;
    private const int GraphWidth = 640;
    private const int GraphHeight = 220;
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
        scaler.referenceResolution = new Vector2(1000f, 720f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        if (catchNumberText == null)
            catchNumberText = CreateCatchNumberText(canvas.transform);

        var trailToggle = CreateVisibilityToggle(canvas.transform, "Show trail",
            new Vector2(20f, -65f), 144f, positionLine.enabled);
        trailToggle.onValueChanged.AddListener(show => positionLine.enabled = show);
        releaseDirectionToggle = CreateVisibilityToggle(canvas.transform, "Show release line",
            new Vector2(218f, -110f), 175f, showReleaseDirection);
        releaseDirectionToggle.onValueChanged.AddListener(show => showReleaseDirection = show);
        autoPauseToggle = CreateVisibilityToggle(canvas.transform, "Auto pause",
            new Vector2(395f, -110f), 140f, autoPauseOnDirectionSwitch);
        autoPauseToggle.onValueChanged.AddListener(pause => autoPauseOnDirectionSwitch = pause);
        contactPauseToggle = CreateVisibilityToggle(canvas.transform, "Pause at contact",
            new Vector2(395f, -150f), 152f, autoPauseAtContact);
        contactPauseToggle.onValueChanged.AddListener(pause => autoPauseAtContact = pause);
        CreateReleaseMagnitudeText(canvas.transform);
        CreateSmoothedXVelocityText(canvas.transform);
        CreateLowestYText(canvas.transform);
        impactMagnitudeText = CreateGraphText(canvas.transform, "", 20f, 225f, 360f, 300f, 16f);
        impactMagnitudeText.gameObject.name = "Magnitude Before Spike";
        contactOutcomeText = CreateGraphText(canvas.transform, "", 20f, 535f, 425f, 34f, 20f);
        contactOutcomeText.gameObject.name = "Contact Outcome";
        contactOutcomeText.fontStyle = FontStyles.Bold;
        playbackEventEntries = CreatePlaybackList(canvas.transform, "Playback events", -20f);
        xVelocityEntries = CreatePlaybackList(canvas.transform, "X velocity (units/s)", -220f);
        CreateAccelerationGraph(canvas.transform);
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

    private void CreateReleaseMagnitudeText(Transform canvas)
    {
        var labelObject = new GameObject("Release Magnitude", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObject.transform.SetParent(canvas, false);
        releaseMagnitudeText = labelObject.GetComponent<TextMeshProUGUI>();
        var rect = releaseMagnitudeText.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(176f, -65f);
        rect.sizeDelta = new Vector2(210f, 34f);
        releaseMagnitudeText.fontSize = 16f;
        releaseMagnitudeText.alignment = TextAlignmentOptions.MidlineLeft;
        releaseMagnitudeText.raycastTarget = false;
        releaseMagnitudeText.text = "Release magnitude: —";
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
    }

    private void RefreshLowestY()
    {
        displayedMinimumDistance = minimumDirectionSwitchDistance;
        float traveled = 0f;
        int lowestIndex = -1;
        for (int i = 0; i < timeline.Length; i++)
        {
            if (i > 0)
                traveled += Vector3.Distance(timeline[i - 1].Value, timeline[i].Value);

            if (traveled < displayedMinimumDistance)
                continue;

            if (lowestIndex < 0 || timeline[i].Value.y < timeline[lowestIndex].Value.y)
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
        }
        else
        {
            var lowest = timeline[lowestIndex];
            double seconds = (lowest.Time - timeline[0].Time) / 1000.0;
            lowestYText.text = System.FormattableString.Invariant(
                $"Lowest Y after minimum distance\n{lowest.Value.y:0.00000} m at {seconds:0.000} s");
        }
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
        bounceSampleIndex = -1;
        catchContactSampleIndex = -1;
        reboundSampleIndex = -1;
        ClearPrediction();
        releaseAccelerationSampleIndex = -1;
        ClearReleaseDiagnostics();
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

    private void CreateAccelerationGraph(Transform canvas)
    {
        var panel = new GameObject("Acceleration Timeline", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvas, false);
        var rect = (RectTransform)panel.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0f);
        rect.anchoredPosition = new Vector2(-20f, 20f);
        rect.sizeDelta = new Vector2(430f, 270f);
        var background = panel.GetComponent<Image>();
        background.color = new Color(0.08f, 0.11f, 0.15f, 0.96f);
        background.raycastTarget = false;

        CreateGraphText(rect, "Acceleration and magnitude", 12f, 10f, 260f, 20f, 16f);
        accelerationGraphStatus = CreateGraphText(rect, "", 273f, 10f, 145f, 20f, 14f);
        accelerationGraphStatus.alignment = TextAlignmentOptions.TopRight;
        CreateGraphText(rect,
            "<color=#FFC857>Magnitude</color>   <color=#FF747D>AX</color>   <color=#72E0AC>AY</color>   <color=#72B7FF>AZ</color>   <color=#F787CE>Release</color>",
            12f, 35f, 405f, 20f, 14f);
        accelerationGraphScale = CreateGraphText(rect, "", 12f, 246f, 170f, 18f, 12f);
        accelerationGraphDuration = CreateGraphText(rect, "", 204f, 246f, 214f, 18f, 12f);
        accelerationGraphDuration.alignment = TextAlignmentOptions.TopRight;

        var plot = new GameObject("Recorded Samples", typeof(RectTransform), typeof(RawImage));
        plot.transform.SetParent(rect, false);
        accelerationGraphPlot = plot.GetComponent<RawImage>();
        accelerationGraphPlot.raycastTarget = false;
        var plotRect = accelerationGraphPlot.rectTransform;
        plotRect.anchorMin = Vector2.zero;
        plotRect.anchorMax = Vector2.one;
        plotRect.offsetMin = new Vector2(12f, 28f);
        plotRect.offsetMax = new Vector2(-12f, -58f);

        accelerationGraphTexture = new Texture2D(GraphWidth, GraphHeight, TextureFormat.RGBA32, false)
        {
            name = "Acceleration Graph",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        accelerationGraphPlot.texture = accelerationGraphTexture;
        accelerationGraphRelease = CreateGraphMarker(plotRect, "Release", new Color(0.97f, 0.53f, 0.81f));
        accelerationGraphCursor = CreateGraphMarker(plotRect, "Playback Cursor", Color.white);
    }

    private TMP_Text CreateGraphText(Transform panel, string caption, float left, float top, float width,
        float height, float fontSize)
    {
        var obj = new GameObject("Graph Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        obj.transform.SetParent(panel, false);
        var text = obj.GetComponent<TextMeshProUGUI>();
        var rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(left, -top);
        rect.sizeDelta = new Vector2(width, height);
        text.fontSize = fontSize;
        text.text = caption;
        text.raycastTarget = false;
        return text;
    }

    private RectTransform CreateGraphMarker(Transform parent, string label, Color color)
    {
        var obj = new GameObject(label, typeof(RectTransform), typeof(Image));
        obj.transform.SetParent(parent, false);
        var image = obj.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        var rect = image.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.up;
        rect.sizeDelta = new Vector2(2f, 0f);
        rect.anchoredPosition = Vector2.zero;
        obj.SetActive(false);
        return rect;
    }

    private void DrawAccelerationGraph()
    {
        lastGraphSample = lastGraphRelease = -2;
        displayedImpactSample = -2;
        bool hasData = accelerationBySample != null && accelerationBySample.Length > 0;
        accelerationGraphPlot.enabled = hasData;
        accelerationGraphScale.text = string.Empty;
        accelerationGraphDuration.text = string.Empty;
        if (!hasData)
            return;

        float range = 0.1f;
        foreach (var sample in accelerationBySample)
        {
            range = Mathf.Max(range, Mathf.Abs(sample.Direction.x), Mathf.Abs(sample.Direction.y),
                Mathf.Abs(sample.Direction.z), sample.Magnitude);
        }

        var pixels = new Color32[GraphWidth * GraphHeight];
        Color32 surface = new Color32(19, 27, 38, 255);
        Color32 grid = new Color32(43, 55, 71, 255);
        for (int y = 0; y < GraphHeight; y++)
        {
            for (int x = 0; x < GraphWidth; x++)
            {
                bool isGrid = y == GraphHeight / 4 || y == GraphHeight / 2 || y == GraphHeight * 3 / 4 ||
                    x % (GraphWidth / 4) == 0;
                pixels[y * GraphWidth + x] = isGrid ? grid : surface;
            }
        }

        Color32[] colors =
        {
            new Color32(255, 116, 125, 255), new Color32(114, 224, 172, 255),
            new Color32(114, 183, 255, 255), new Color32(255, 200, 87, 255)
        };
        for (int channel = 0; channel < colors.Length; channel++)
        {
            int previousX = 0;
            int previousY = GraphY(0, channel, range);
            pixels[previousY * GraphWidth] = colors[channel];
            for (int i = 1; i < accelerationBySample.Length; i++)
            {
                int x = Mathf.RoundToInt(GraphTimeFraction(i) * (GraphWidth - 1));
                int y = GraphY(i, channel, range);
                DrawGraphSegment(pixels, previousX, previousY, x, y, colors[channel]);
                previousX = x;
                previousY = y;
            }
        }

        accelerationGraphTexture.SetPixels32(pixels);
        accelerationGraphTexture.Apply();
        double duration = (timeline[timeline.Length - 1].Time - timeline[0].Time) / 1000.0;
        accelerationGraphScale.text = System.FormattableString.Invariant($"Scale ±{range:0.00} sensor units");
        accelerationGraphDuration.text = System.FormattableString.Invariant($"0 to {duration:0.000} s recorded");
    }

    private int GraphY(int index, int channel, float range)
    {
        var sample = accelerationBySample[index];
        float value = channel == 3 ? sample.Magnitude : sample.Direction[channel];
        return Mathf.RoundToInt((0.5f + 0.5f * Mathf.Clamp(value / range, -1f, 1f)) * (GraphHeight - 1));
    }

    private void DrawGraphSegment(Color32[] pixels, int x0, int y0, int x1, int y1, Color32 color)
    {
        int steps = Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0));
        for (int i = 0; i <= steps; i++)
        {
            float t = steps > 0 ? (float)i / steps : 0f;
            int x = Mathf.RoundToInt(Mathf.Lerp(x0, x1, t));
            int y = Mathf.RoundToInt(Mathf.Lerp(y0, y1, t));
            pixels[y * GraphWidth + x] = color;
        }
    }

    private float GraphTimeFraction(int index)
    {
        double first = timeline[0].Time;
        double duration = timeline[timeline.Length - 1].Time - first;
        return duration > 0 ? Mathf.Clamp01((float)((timeline[index].Time - first) / duration)) : 0f;
    }

    private void UpdateAccelerationGraphMarkers()
    {
        bool hasData = accelerationGraphPlot.enabled;
        int sample = hasData ? visibleCount - 1 : -1;
        int release = hasData ? releaseSampleIndex : -1;
        if (sample != lastGraphSample)
        {
            SetGraphMarker(accelerationGraphCursor, sample);
            accelerationGraphStatus.text = !hasData ? "No aligned data" : sample < 0 ? "Ready" :
                System.FormattableString.Invariant($"At {(timeline[sample].Time - timeline[0].Time) / 1000.0:0.000} s");
            lastGraphSample = sample;
        }

        if (release != lastGraphRelease)
        {
            SetGraphMarker(accelerationGraphRelease, release);
            lastGraphRelease = release;
        }
    }

    private void SetGraphMarker(RectTransform marker, int index)
    {
        marker.gameObject.SetActive(index >= 0);
        if (index < 0)
            return;

        float x = GraphTimeFraction(index);
        marker.anchorMin = new Vector2(x, 0f);
        marker.anchorMax = new Vector2(x, 1f);
        marker.anchoredPosition = Vector2.zero;
    }

    private void CreateBallMarker()
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        ballMarkerMaterial = new Material(shader) { color = Color.white };
        releaseMarkerMaterial = new Material(shader) { color = Color.red };
        averagePointMaterial = new Material(shader) { color = new Color(0.8f, 0.45f, 1f) };

        ballMarker = CreateSphere("Ball", ballMarkerMaterial).GetComponent<MeshRenderer>();
        releaseMarker = CreateSphere("Estimated Release Marker", releaseMarkerMaterial)
            .GetComponent<MeshRenderer>();
        bounceMarker = CreateSphere("Magnitude Bounce Marker", releaseMarkerMaterial)
            .GetComponent<MeshRenderer>();
        bounceMarker.enabled = false;
        ballMarker.enabled = false;
        releaseMarker.enabled = false;
    }

    private GameObject CreateSphere(string label, Material material)
    {
        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = label;
        sphere.layer = gameObject.layer;
        sphere.transform.SetParent(transform, false);
        sphere.GetComponent<MeshRenderer>().sharedMaterial = material;
        var collider = sphere.GetComponent<SphereCollider>();
        collider.enabled = false;
        Destroy(collider);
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

        if (showPredictedPath)
        {
            foreach (Vector3 predicted in predictedPositions)
                bounds.Encapsulate(transform.TransformPoint(predicted * drawnScale));

            if (renderedPredictionBounce >= 0)
            {
                if (incomingBounceDirection != Vector3.zero)
                    bounds.Encapsulate(transform.TransformPoint(GetBounceArrowStart(incomingBounceDirection) * drawnScale));
                if (averageBounceDirection != Vector3.zero)
                    bounds.Encapsulate(transform.TransformPoint(GetBounceArrowStart(averageBounceDirection) * drawnScale));
            }
        }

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
            teleportMaximumJump != loadedTeleportMaximumJump || teleportSpeedLimit != loadedTeleportSpeedLimit)
            RefreshPath();
        else if (accelerationSamples != loadedAccelerationSamples)
        {
            RefreshAcceleration();
            DrawAccelerationGraph();
            RefreshContactClassification();
        }

        if (displayedMinimumDistance != minimumDirectionSwitchDistance)
            RefreshLowestY();

        positionLine.widthMultiplier = lineWidth;
        if (drawnPurplePointSpacing != minimumPurplePointSpacing)
            RebuildAveragePoints();

        if (drawnScale != pathScale)
        {
            drawnScale = pathScale;
            UpdatePredictionLinePositions();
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
                RefreshContactClassification();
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
        int nextCount = visibleCount;
        int end = autoPauseAtContact && bounceSampleIndex >= visibleCount
            ? bounceSampleIndex + 1 : timeline.Length;
        while (nextCount < end && PlaybackSampleTimeMs(nextCount) <= elapsedMs)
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
                ShowReleaseDiagnostics(releaseSampleIndex);
            }

            if (bounceSampleIndex >= previousCount && bounceSampleIndex < nextCount)
            {
                string contact = catchContactSampleIndex == bounceSampleIndex ? "Caught" :
                    reboundSampleIndex == bounceSampleIndex ? "Bounce" : "Contact";
                AddPlaybackEvent(bounceSampleIndex, contact);
                if (autoPauseAtContact)
                {
                    elapsedMs = PlaybackSampleTimeMs(bounceSampleIndex);
                    isPlaying = false;
                }
            }

            if (reboundSampleIndex != bounceSampleIndex &&
                reboundSampleIndex >= previousCount && reboundSampleIndex < nextCount)
                AddPlaybackEvent(reboundSampleIndex, "Bounce");

            if (catchContactSampleIndex != bounceSampleIndex &&
                catchContactSampleIndex >= previousCount && catchContactSampleIndex < nextCount)
                AddPlaybackEvent(catchContactSampleIndex, reboundSampleIndex >= 0 ? "Bounced then caught" : "Caught");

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

    private double PlaybackSampleTimeMs(int index)
    {
        return playbackStepMs > 0
            ? retainedSampleIndices[index] * playbackStepMs
            : timeline[index].Time - timeline[0].Time;
    }

    private void AddAveragePoint(int lastIndex)
    {
        Vector3 position = GetAveragePointPosition(lastIndex);
        foreach (var point in averagePoints)
        {
            if (PurplePointsTooClose(position, point.Position))
                return;
        }
        var marker = CreateSphere("Average Position", averagePointMaterial);
        marker.transform.localPosition = position * drawnScale;
        marker.transform.localScale = Vector3.one * averagePointDiameter;
        averagePoints.Add((marker.transform, position, lastIndex));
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

    private void RefreshContactClassification()
    {
        bounceSampleIndex = FindBounceMagnitudePeak();
        catchContactSampleIndex = -1;
        reboundSampleIndex = -1;
        ClearPrediction();
        if (bounceSampleIndex < 0)
            return;

        if (LooksLikeCatch(bounceSampleIndex))
        {
            catchContactSampleIndex = bounceSampleIndex;
            return;
        }

        if (LooksLikeRebound(bounceSampleIndex))
            reboundSampleIndex = bounceSampleIndex;

        double nextContactTime = timeline[bounceSampleIndex].Time + 100.0;
        for (int i = bounceSampleIndex + 1; i + 1 < timeline.Length; i++)
        {
            if (timeline[i].Time < nextContactTime || !IsContactMagnitudePeak(i))
                continue;

            if (LooksLikeCatch(i))
            {
                catchContactSampleIndex = i;
                return;
            }

            if (reboundSampleIndex < 0 && LooksLikeRebound(i))
            {
                reboundSampleIndex = i;
                nextContactTime = timeline[i].Time + 100.0;
            }
        }
    }

    private bool LooksLikeRebound(int sample)
    {
        if (!TryFitContactVelocities(sample, 5, out var before5, out var after5) ||
            !TryFitContactVelocities(sample, 10, out var before10, out var after10))
            return false;

        const float minimumVerticalSpeed = 0.5f;
        bool shortReversal = before5.y < -minimumVerticalSpeed && after5.y > minimumVerticalSpeed;
        bool longReversal = before10.y < -minimumVerticalSpeed && after10.y > minimumVerticalSpeed;
        return (shortReversal && after10.y >= -minimumVerticalSpeed ||
                longReversal && after5.y >= -minimumVerticalSpeed) &&
            after10.magnitude > before10.magnitude * catchSpeedRetention;
    }

    private bool LooksLikeCatch(int sample)
    {
        return HasMajorSpeedDrop(sample, 5) && HasMajorSpeedDrop(sample, 10);
    }

    private bool HasMajorSpeedDrop(int sample, int count)
    {
        if (!TryFitContactVelocities(sample, count, out var before, out var after))
            return false;

        const float minimumIncomingSpeed = 2f;
        float incomingSpeed = before.magnitude;
        return incomingSpeed >= minimumIncomingSpeed && after.magnitude <= incomingSpeed * catchSpeedRetention;
    }

    private bool TryFitContactVelocities(int sample, int count, out Vector3 incoming, out Vector3 outgoing)
    {
        bool hasIncoming = TryFitImpactVelocity(Mathf.Max(0, sample - count), sample - 1, out incoming);
        bool hasOutgoing = TryFitImpactVelocity(sample + 1, Mathf.Min(timeline.Length - 1, sample + count), out outgoing);
        return hasIncoming && hasOutgoing;
    }

    private bool IsContactMagnitudePeak(int index)
    {
        const int baselineSamples = 5;
        if (index < baselineSamples)
            return false;

        float magnitude = accelerationBySample[index].Magnitude;
        if (magnitude <= accelerationBySample[index - 1].Magnitude ||
            magnitude < accelerationBySample[index + 1].Magnitude)
            return false;

        float baseline = 0f;
        for (int i = index - baselineSamples; i < index; i++)
            baseline += accelerationBySample[i].Magnitude;

        return magnitude - baseline / baselineSamples >= bounceMinimumMagnitudeRise;
    }

    private int FindBounceMagnitudePeak()
    {
        if (releaseSampleIndex < 0 || accelerationBySample == null)
            return -1;

        const int baselineSamples = 5;
        int releasePulse = releaseAccelerationSampleIndex;
        int skipThrough = Mathf.Max(releaseSampleIndex, releasePulse);
        double earliestBounce = timeline[skipThrough].Time + bounceReleaseIgnoreMs;

        float settledLevel = 0f;
        bool releaseSettled = releasePulse < 0;
        if (!releaseSettled)
        {
            float releaseBaseline = 0f;
            for (int i = releasePulse - baselineSamples; i < releasePulse; i++)
                releaseBaseline += accelerationBySample[i].Magnitude;

            settledLevel = Mathf.Lerp(releaseBaseline / baselineSamples,
                accelerationBySample[releasePulse].Magnitude, 0.5f);
        }
        for (int i = skipThrough + 1; i + 1 < accelerationBySample.Length; i++)
        {
            float magnitude = accelerationBySample[i].Magnitude;
            if (!releaseSettled)
            {
                releaseSettled = magnitude <= settledLevel;
                continue;
            }

            if (timeline[i].Time >= earliestBounce && IsContactMagnitudePeak(i))
                return i;
        }

        return -1;
    }

    private int FindReleaseSample()
    {
        releaseAccelerationSampleIndex = -1;
        if (timeline.Length < 4 || accelerationBySample == null)
            return -1;

        const double windowMs = 35;
        int arcEnd = lowestYSampleIndex > 0 ? lowestYSampleIndex : timeline.Length - 1;
        var arcSpeeds = new List<float>();
        for (int i = 0; i < arcEnd; i++)
        {
            int end = FindSampleAfterWindow(i, windowMs, arcEnd);
            if (end >= 0)
                arcSpeeds.Add(HorizontalSpeed(i, end));
        }

        if (arcSpeeds.Count == 0)
            return -1;

        arcSpeeds.Sort();
        float referenceSpeed = arcSpeeds[Mathf.FloorToInt((arcSpeeds.Count - 1) * 0.75f)];
        if (referenceSpeed <= 0.01f)
            return -1;

        double searchEnd = timeline[0].Time + releaseSearchSeconds * 1000.0;
        var candidatePeaks = new Dictionary<int, float>();
        float strongestProminence = 0f;
        for (int i = 1; i < arcEnd && timeline[i].Time <= searchEnd; i++)
        {
            int middle = FindSampleAfterWindow(i, windowMs, arcEnd);
            int end = middle >= 0 ? FindSampleAfterWindow(middle, windowMs, arcEnd) : -1;
            if (end < 0)
                continue;

            float speed = Mathf.Min(HorizontalSpeed(i, middle), HorizontalSpeed(middle, end));
            if (speed < referenceSpeed * releaseRelativeSpeed ||
                Vector2.Dot(HorizontalDisplacement(i, middle).normalized,
                    HorizontalDisplacement(middle, end).normalized) < 0.5f)
                continue;

            int before = i - 1;
            while (before > 0 && timeline[i].Time - timeline[before].Time < windowMs)
                before--;
            double priorDuration = timeline[i].Time - timeline[before].Time;
            if (priorDuration < windowMs || priorDuration > windowMs * 2 ||
                speed - HorizontalSpeed(before, i) < referenceSpeed * releaseRelativeSpeedIncrease)
                continue;

            int peak = FindNearbyReleasePeak(i, arcEnd, searchEnd, out float prominence);
            if (peak < 0)
                continue;

            candidatePeaks[peak] = prominence;
            strongestProminence = Mathf.Max(strongestProminence, prominence);
        }

        int release = -1;
        float requiredProminence = strongestProminence * releasePeakRelativeProminence;
        foreach (var peak in candidatePeaks)
        {
            if (peak.Value >= requiredProminence && (release < 0 || peak.Key < release))
                release = peak.Key;
        }

        releaseAccelerationSampleIndex = release;
        return release;
    }

    private Vector2 HorizontalDisplacement(int start, int end)
    {
        Vector3 delta = timeline[end].Value - timeline[start].Value;
        return new Vector2(delta.x, delta.z);
    }

    private float HorizontalSpeed(int start, int end)
    {
        return HorizontalDisplacement(start, end).magnitude * 1000f /
            (float)(timeline[end].Time - timeline[start].Time);
    }

    private int FindSampleAfterWindow(int start, double windowMs, int limit)
    {
        double startTime = timeline[start].Time;
        for (int i = start + 1; i <= limit; i++)
        {
            double elapsed = timeline[i].Time - startTime;
            if (elapsed >= windowMs)
                return elapsed <= windowMs * 2.0 ? i : -1;
        }

        return -1;
    }

    private int FindNearbyReleasePeak(int motionStart, int arcEnd, double searchEnd, out float prominence)
    {
        const int baselineSamples = 5;
        const double baselineWindowMs = 100;
        double motionTime = timeline[motionStart].Time;
        int first = motionStart;
        while (first > baselineSamples && motionTime - timeline[first - 1].Time <= releasePeakLookbackMs)
            first--;

        int peak = -1;
        float highest = float.NegativeInfinity;
        prominence = 0f;
        for (int i = Mathf.Max(first, baselineSamples);
             i < arcEnd && i + 1 < timeline.Length && timeline[i].Time <= searchEnd &&
             timeline[i].Time - motionTime <= releasePeakWindowMs; i++)
        {
            float magnitude = accelerationBySample[i].Magnitude;
            if (magnitude <= highest || magnitude <= accelerationBySample[i - 1].Magnitude ||
                magnitude < accelerationBySample[i + 1].Magnitude)
                continue;

            float baseline = float.PositiveInfinity;
            for (int anchor = i; anchor >= baselineSamples && timeline[i].Time - timeline[anchor].Time <= baselineWindowMs;
                 anchor--)
            {
                float sum = 0f;
                for (int j = anchor - baselineSamples; j < anchor; j++)
                    sum += accelerationBySample[j].Magnitude;

                baseline = Mathf.Min(baseline, sum / baselineSamples);
            }

            if (magnitude <= baseline || magnitude - baseline < releaseMinimumAccelerationRise)
                continue;

            peak = i;
            highest = magnitude;
            prominence = magnitude - baseline;
        }

        return peak;
    }

    private void ShowReleaseDiagnostics(int index)
    {
        ClearReleaseDiagnostics();
        releaseMarker.transform.localPosition = timeline[index].Value * drawnScale;
        DrawReleaseDirection(releaseMarker.transform.position, EstimateReleaseDirection(index));

        if (accelerationBySample != null)
        {
            float magnitude = accelerationBySample[index].Magnitude;
            releaseMagnitudeText.text = System.FormattableString.Invariant($"Release magnitude: {magnitude:0.000}");
        }
    }

    private void DrawReleaseDirection(Vector3 origin, Vector3 direction)
    {
        if (direction.sqrMagnitude <= 0f)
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
        releaseDirectionWorld = transform.TransformDirection(direction).normalized;
        releaseDirectionLine.SetPosition(1, origin + releaseDirectionWorld * releaseDirectionLineLength);
        releaseDirectionLine.enabled = showReleaseDirection;
    }

    private Vector3 EstimateReleaseDirection(int index)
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

    private void ClearReleaseDiagnostics()
    {
        if (releaseMagnitudeText != null)
            releaseMagnitudeText.text = "Release magnitude: —";
        if (releaseDirectionLine != null)
            Destroy(releaseDirectionLine.gameObject);

        releaseDirectionLine = null;
    }

    private void UpdateVisualization()
    {
        UpdateSmoothedXVelocity();
        UpdateBallMarker();
        UpdateAccelerationGraphMarkers();
        UpdateTurnMarker(bounceMarker, bounceSampleIndex);
        UpdateImpactMagnitudeText();
        UpdateContactOutcome();
        UpdatePredictionTrail();
        UpdateBallMagnitudeText();
        if (contactPauseToggle.isOn != autoPauseAtContact)
            contactPauseToggle.SetIsOnWithoutNotify(autoPauseAtContact);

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

    private void UpdateImpactMagnitudeText()
    {
        const string heading = "Magnitude before spike (sensor units)";
        int sample = accelerationBySample != null && bounceSampleIndex >= 0 && bounceSampleIndex < visibleCount
            ? bounceSampleIndex
            : -1;
        if (sample == displayedImpactSample)
            return;

        displayedImpactSample = sample;
        if (sample < 0)
        {
            impactMagnitudeText.text = heading + "\n—";
            return;
        }

        var text = new System.Text.StringBuilder(heading);
        text.Append("\nOffset (ms)<pos=120px>Magnitude");
        double impactTime = timeline[sample].Time;
        int firstBefore = Mathf.Max(0, sample - 5);
        for (int i = firstBefore; i <= sample; i++)
        {
            double offset = timeline[i].Time - impactTime;
            float magnitude = accelerationBySample[i].Magnitude;
            text.AppendLine();
            if (i == sample)
                text.Append("<b>Spike ");

            text.Append(System.FormattableString.Invariant($"{offset:0.0}<pos=120px>{magnitude:0.000}"));
            if (i == sample)
                text.Append("</b>");
        }

        text.Append("\n<b>5-point velocity fits</b>\nIncoming: ")
            .Append(FormatImpactSpeed(firstBefore, sample - 1));
        text.Append("\nOutgoing: ")
            .Append(FormatImpactSpeed(sample + 1, Mathf.Min(timeline.Length - 1, sample + 5)));

        text.Append("\n<b>10-point velocity fits</b>\nIncoming: ")
            .Append(FormatImpactSpeed(Mathf.Max(0, sample - 10), sample - 1));
        text.Append("\nOutgoing: ")
            .Append(FormatImpactSpeed(sample + 1, Mathf.Min(timeline.Length - 1, sample + 10)));
        impactMagnitudeText.text = text.ToString();
    }

    private void UpdatePredictionTrail()
    {
        int bounce = reboundSampleIndex >= 0 && reboundSampleIndex < visibleCount
            ? reboundSampleIndex : -1;
        Vector3 direction = GetAverageBounceDirection(bounce);
        if (bounce != renderedPredictionBounce || direction != averageBounceDirection)
        {
            renderedPredictionBounce = bounce;
            averageBounceDirection = direction;
            predictedPositions = bounce >= 0 ? PredictBouncePath(bounce) : System.Array.Empty<Vector3>();
            if (bounce >= 0 && predictionLine == null)
            {
                predictionLine = CreateBounceDebugLine("Predicted Bounce Path", new Color(0.20f, 0.93f, 1f));
                incomingBounceLine = CreateBounceDebugLine("Incoming Bounce Vector", new Color(1f, 0.55f, 0.12f));
                averageBounceLine = CreateBounceDebugLine("Average Points Bounce Vector", new Color(0.86f, 0.48f, 1f));
            }

            UpdatePredictionLinePositions();
            FrameCatchIn3D();
        }

        if (predictionLine != null)
        {
            bool arrowsVisible = showPredictedPath && bounce >= 0;
            bool showOrange = arrowsVisible && incomingBounceDirection != Vector3.zero;
            bool showPurple = arrowsVisible && averageBounceDirection != Vector3.zero;
            bool showArc = arrowsVisible && predictedPositions.Length > 1;
            if (predictionLine.enabled != showArc || incomingBounceLine.enabled != showOrange ||
                averageBounceLine.enabled != showPurple)
            {
                predictionLine.enabled = showArc;
                incomingBounceLine.enabled = showOrange;
                averageBounceLine.enabled = showPurple;
                FrameCatchIn3D();
            }
        }
    }

    private Vector3[] PredictBouncePath(int bounce)
    {
        incomingBounceDirection = Vector3.zero;
        int last = bounce - 1;
        int first = Mathf.Max(0, bounce - 5);
        if (!TryFitImpactVelocity(first, last, out Vector3 incoming) || incoming.y >= 0f)
        {
            first = Mathf.Max(0, bounce - 10);
            if (!TryFitImpactVelocity(first, last, out incoming) || incoming.y >= 0f)
                return System.Array.Empty<Vector3>();
        }

        incomingBounceDirection = incoming.normalized;
        if (averageBounceDirection == Vector3.zero || averageBounceDirection.y >= 0f)
            return System.Array.Empty<Vector3>();

        Vector3 reflected = Vector3.Reflect(averageBounceDirection * incoming.magnitude, Vector3.up);
        const float gravity = 9.81f;
        Vector3 origin = timeline[bounce].Value;
        float landingHeight = Mathf.Min(predictionGroundY, origin.y);
        float height = origin.y - landingHeight;
        float duration = (reflected.y + Mathf.Sqrt(reflected.y * reflected.y + 2f * gravity * height)) / gravity;

        const int segments = 40;
        var points = new Vector3[segments + 1];
        points[0] = origin;
        for (int i = 1; i <= segments; i++)
        {
            float seconds = duration * i / segments;
            Vector3 position = origin + reflected * seconds;
            position.y = i == segments ? landingHeight : position.y - 0.5f * gravity * seconds * seconds;
            points[i] = position;
        }

        return points;
    }

    private Vector3 GetAverageBounceDirection(int bounce)
    {
        if (bounce < 0)
            return Vector3.zero;

        Vector3 latest = Vector3.zero;
        Vector3 earliest = Vector3.zero;
        int count = 0;
        for (int i = averagePoints.Count - 1; i >= 0 && count < 3; i--)
        {
            var point = averagePoints[i];
            if (point.SampleIndex >= bounce)
                continue;

            if (count == 0)
                latest = point.Position;

            earliest = point.Position;
            count++;
        }

        return count >= 2 ? (latest - earliest).normalized : Vector3.zero;
    }

    private Vector3 GetBounceArrowStart(Vector3 direction)
    {
        return timeline[renderedPredictionBounce].Value - direction * incomingBounceLineLength;
    }

    private LineRenderer CreateBounceDebugLine(string name, Color color)
    {
        var lineObject = new GameObject(name, typeof(LineRenderer));
        lineObject.transform.SetParent(transform, false);
        var line = lineObject.GetComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.sharedMaterial = positionLine.sharedMaterial;
        line.startColor = line.endColor = color;
        line.widthMultiplier = Mathf.Max(0.04f, lineWidth * 0.40f);
        line.sortingLayerID = positionLine.sortingLayerID;
        line.sortingOrder = positionLine.sortingOrder + 1;
        return line;
    }

    private void UpdatePredictionLinePositions()
    {
        if (predictionLine == null)
            return;

        predictionLine.positionCount = predictedPositions.Length;
        for (int i = 0; i < predictedPositions.Length; i++)
            predictionLine.SetPosition(i, predictedPositions[i] * drawnScale);
        bool hasPath = predictedPositions.Length > 1;
        predictionLine.enabled = showPredictedPath && hasPath;
        bool hasBounce = renderedPredictionBounce >= 0;
        SetBounceArrow(incomingBounceLine, hasBounce ? incomingBounceDirection : Vector3.zero);
        SetBounceArrow(averageBounceLine, hasBounce ? averageBounceDirection : Vector3.zero);
    }

    private void SetBounceArrow(LineRenderer line, Vector3 direction)
    {
        bool hasDirection = direction != Vector3.zero;
        line.enabled = showPredictedPath && hasDirection;
        line.positionCount = hasDirection ? 5 : 0;
        if (!hasDirection)
            return;

        Vector3 tip = timeline[renderedPredictionBounce].Value;
        Vector3 viewForward = ballMagnitudeCamera != null
            ? transform.InverseTransformDirection(ballMagnitudeCamera.transform.forward)
            : Vector3.forward;
        Vector3 side = Vector3.Cross(direction, viewForward);
        if (side.sqrMagnitude < 0.0001f)
            side = Vector3.Cross(direction, Vector3.right);
        if (side.sqrMagnitude < 0.0001f)
            side = Vector3.Cross(direction, Vector3.up);

        float headLength = incomingBounceLineLength * 0.28f;
        Vector3 headBase = tip - direction * headLength;
        Vector3 wing = side.normalized * (headLength * 0.55f);
        line.SetPosition(0, GetBounceArrowStart(direction) * drawnScale);
        line.SetPosition(1, tip * drawnScale);
        line.SetPosition(2, (headBase + wing) * drawnScale);
        line.SetPosition(3, tip * drawnScale);
        line.SetPosition(4, (headBase - wing) * drawnScale);
    }

    private void ClearPrediction()
    {
        renderedPredictionBounce = -1;
        incomingBounceDirection = Vector3.zero;
        averageBounceDirection = Vector3.zero;
        predictedPositions = System.Array.Empty<Vector3>();
        if (predictionLine != null)
        {
            predictionLine.positionCount = 0;
            predictionLine.enabled = false;
            incomingBounceLine.positionCount = 0;
            incomingBounceLine.enabled = false;
            averageBounceLine.positionCount = 0;
            averageBounceLine.enabled = false;
        }
    }

    private void UpdateContactOutcome()
    {
        if (catchContactSampleIndex >= 0 && catchContactSampleIndex < visibleCount)
        {
            contactOutcomeText.text = reboundSampleIndex >= 0 ? "Bounced then caught" :
                catchContactSampleIndex == bounceSampleIndex ? "Caught" : "Caught (earlier contact uncertain)";
        }
        else if (reboundSampleIndex >= 0 && reboundSampleIndex < visibleCount)
            contactOutcomeText.text = "Bounce detected";
        else if (bounceSampleIndex >= 0 && bounceSampleIndex < visibleCount)
            contactOutcomeText.text = visibleCount < timeline.Length ? "Contact uncertain — checking later spikes" : "Contact uncertain";
        else
            contactOutcomeText.text = string.Empty;
    }

    private string FormatImpactSpeed(int first, int last)
    {
        if (!TryFitImpactVelocity(first, last, out var velocity))
            return "—";

        int count = last - first + 1;
        return System.FormattableString.Invariant($"{velocity.magnitude:0.00} m/s   |   Y {velocity.y:+0.00;-0.00;0.00} m/s   ({count})");
    }

    private bool TryFitImpactVelocity(int first, int last, out Vector3 velocity)
    {
        velocity = Vector3.zero;
        if (first < 0 || last <= first)
            return false;

        var origin = timeline[first];
        int count = last - first + 1;
        double timeSum = 0, timeSquaredSum = 0;
        Vector3 positionSum = Vector3.zero;
        Vector3 timePositionSum = Vector3.zero;
        for (int i = first; i <= last; i++)
        {
            double seconds = (timeline[i].Time - origin.Time) / 1000.0;
            Vector3 displacement = timeline[i].Value - origin.Value;
            timeSum += seconds;
            timeSquaredSum += seconds * seconds;
            positionSum += displacement;
            timePositionSum += (float)seconds * displacement;
        }

        double timeVariance = timeSquaredSum - timeSum * timeSum / count;
        if (timeVariance <= 0)
            return false;

        velocity = (timePositionSum - (float)(timeSum / count) * positionSum) / (float)timeVariance;
        return true;
    }

    private void UpdateTurnMarker(MeshRenderer marker, int sampleIndex)
    {
        bool reached = sampleIndex >= 0 && sampleIndex < visibleCount;
        marker.enabled = reached;
        if (!reached)
            return;

        marker.transform.localPosition = timeline[sampleIndex].Value * drawnScale;
        marker.transform.localScale = Vector3.one * (ballDiameter * 0.8f);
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
        ClearReleaseDiagnostics();
        ClearAveragePoints();
        if (predictionLine != null)
            Destroy(predictionLine.gameObject);
        if (incomingBounceLine != null)
            Destroy(incomingBounceLine.gameObject);
        if (averageBounceLine != null)
            Destroy(averageBounceLine.gameObject);
        Destroy(accelerationGraphTexture);
        Destroy(ballMarkerMaterial);
        Destroy(releaseMarkerMaterial);
        Destroy(averagePointMaterial);
        if (ballMarker != null)
            Destroy(ballMarker.gameObject);
        if (releaseMarker != null)
            Destroy(releaseMarker.gameObject);
        if (bounceMarker != null)
            Destroy(bounceMarker.gameObject);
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
        loadedTeleportMaximumJump = teleportMaximumJump;
        loadedTeleportSpeedLimit = teleportSpeedLimit;
        var unfiltered = drawnSamples != null
            ? ReadTimeline(drawnSamples)
            : System.Array.Empty<(double Time, Vector3 Value, float Magnitude)>();
        unfilteredTimes = unfiltered.Select(sample => sample.Time).ToArray();
        retainedSampleIndices = FindRetainedSamples(unfiltered);
        timeline = retainedSampleIndices.Select(index => unfiltered[index]).ToArray();
        FrameCatchIn3D();
        RefreshAcceleration();
        DrawAccelerationGraph();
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
                if (seconds <= 0)
                    continue;

                Vector3 delta = current.Value - last.Value;
                double maxDistance = System.Math.Min(teleportMaximumJump, teleportSpeedLimit * seconds);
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
