using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.Video;

[RequireComponent(typeof(LineRenderer))]
public partial class CatchPath : MonoBehaviour
{
    public TextAsset samples;
    public TextAsset accelerationSamples;
    public float lineWidth = 0.02f;
    [SerializeField, Min(0.01f)] private float pathScale = 1f;
    [SerializeField, Min(0.01f), Tooltip("Arrow length at an acceleration magnitude of 1.")] private float arrowLength = 0.25f;
    public int catchId = 1;
    [SerializeField, Min(0f), Tooltip("Seconds per point for catches without a video. Zero uses the recorded timestamps.")]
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
    private TMP_Text peakClassificationTitle;
    private TMP_Text peakClassificationDetail;
    private int displayedPeakClassification = -3;
    private int preCatchGroundDipIndex = -1;
    private int displayedImpactSample = -2;
    private float displayedMinimumDistance;
    private readonly HashSet<int> spikeSamples = new HashSet<int>();
    private int secondMagnitudeSpikeIndex = -1;
    private int preSpikeLowIndex = -1;
    private int throwBackSampleIndex = -1;
    [SerializeField] private GameObject standingModel;
    [SerializeField] private GameObject crouchModelPrefab;
    [SerializeField, Min(0.01f)] private float crouchDurationSeconds = 0.35f;
    private GameObject crouchModel;
    private double crouchUntil;
    private readonly Dictionary<int, float> bounceAverageHeights = new Dictionary<int, float>();
    private int spikeSampleIndex = -1;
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
    [UnityEngine.Serialization.FormerlySerializedAs("bounceMinimumMagnitudeRise")] private float spikeMinimumMagnitudeRise = 0.2f;
    [SerializeField, Min(0f), Tooltip("Recorded milliseconds to ignore after the release pulse.")]
    [UnityEngine.Serialization.FormerlySerializedAs("bounceReleaseIgnoreMs")] private float spikeReleaseIgnoreMs = 75f;

    private MeshRenderer ballMarker;
    private TMP_Text ballMagnitudeText;
    private RectTransform ballMagnitudeCanvas;
    private Camera ballMagnitudeCamera;
    [UnityEngine.Serialization.FormerlySerializedAs("ballSpeedFollowSpeed")]
    [SerializeField, Min(0.01f)] private float ballMagnitudeFollowSpeed = 8f;
    private float? displayedBallMagnitude;
    private MeshRenderer releaseMarker;
    private MeshRenderer spikeMarker;
    [SerializeField, Range(0f, 1f), Tooltip("Fraction of the incoming vertical speed retained after the bounce.")]
    private float bounceRestitution = 0.65f;
    [SerializeField, Range(0f, 1f), Tooltip("Fraction of the incoming horizontal speed retained after the bounce.")]
    private float bounceHorizontalRetention = 0.9f;
    [SerializeField, Min(0f), Tooltip("Maximum distance from Y = 0 for the average of the spike point and the next four recorded points, in metres.")]
    private float bounceGroundTolerance = 0.5f;
    private const int BounceGroundSampleCount = 5;
    private LineRenderer incomingVelocityLine;
    private LineRenderer predictedBounceLine;
    private int releaseSampleIndex = -1;
    private int releaseAccelerationSampleIndex = -1;
    private TMP_Text releaseMagnitudeText;
    private LineRenderer releaseDirectionLine;
    private Vector3 releaseDirectionWorld;
    [SerializeField] private bool showReleaseDirection = true;
    private Toggle releaseDirectionToggle;
    [SerializeField] private bool autoPauseOnDirectionSwitch = true;
    private Toggle autoPauseToggle;
    [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("autoPauseAtContact")] private bool autoPauseAtSpike = true;
    private Toggle spikePauseToggle;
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
    private RectTransform accelerationGraphSecondPeak;
    private RectTransform accelerationGraphPreSpikeLow;
    private RectTransform accelerationGraphThrowBack;
    private static readonly Color32 ThrowBackMarkerColor = new Color32(255, 155, 221, 255);
    private RectTransform accelerationGraphSelection;
    private TMP_Text accelerationGraphYReading;
    private TMP_Text accelerationGraphDuration;
    private TMP_Text accelerationGraphStatus;
    private TMP_Text accelerationGraphScale;
    private int lastGraphSample = -2;
    private int lastGraphRelease = -2;
    private const int GraphWidth = 640;
    private const int GraphHeight = 220;
    private int visibleCount;
    [SerializeField, Tooltip("Video seconds at the first recorded tracking sample.")]
    private float catchVideoOffsetSeconds;
    [System.Serializable]
    private struct CatchVideoLink
    {
        public int catchId;
        public VideoClip video;
    }

    [SerializeField] private List<CatchVideoLink> catchVideos = new List<CatchVideoLink>();
    private VideoPlayer catchVideoPlayer;
    private RawImage catchVideoImage;
    private TMP_Text catchVideoStatus;
    private bool hasCatchVideo;
    private double pausedVideoTime = double.NaN;
    private bool isPlaying;
    private double elapsedMs;
    private double playbackStepMs;
    private double playbackStartedAt;

    private void Start()
    {
        positionLine = GetComponent<LineRenderer>();
        ApplyScenePalette();
        var canvas = new GameObject("Catch Playback UI", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas.transform.SetParent(transform, false);
        canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1360f, 720f);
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
        spikePauseToggle = CreateVisibilityToggle(canvas.transform, "Pause at bounce",
            new Vector2(395f, -150f), 152f, autoPauseAtSpike);
        spikePauseToggle.onValueChanged.AddListener(pause => autoPauseAtSpike = pause);
        CreateReleaseMagnitudeText(canvas.transform);
        CreateSmoothedXVelocityText(canvas.transform);
        CreateLowestYText(canvas.transform);
        impactMagnitudeText = CreateGraphText(canvas.transform, "", 20f, 225f, 360f, 300f, 16f);
        impactMagnitudeText.gameObject.name = "Magnitude Before Spike";
        playbackEventEntries = CreatePlaybackList(canvas.transform, "Playback events", -20f);
        xVelocityEntries = CreatePlaybackList(canvas.transform, "X velocity (units/s)", -220f);
        CreateAccelerationGraph(canvas.transform);
        CreateCatchVideoPanel(canvas.transform);
        CreateBallMarker();
        CreateBallMagnitudeText((RectTransform)canvas.transform);
        positionLine.useWorldSpace = false;
        var gradient = positionLine.colorGradient;
        gradient.mode = GradientMode.Blend;
        gradient.SetKeys(new[]
        {
            new GradientColorKey(new Color(0.53f, 0.26f, 0.92f), 0f),
            new GradientColorKey(new Color(0.88f, 0.68f, 1f), 1f)
        }, new[]
        {
            new GradientAlphaKey(0f, 0f),
            new GradientAlphaKey(1f, 1f)
        });
        positionLine.colorGradient = gradient;
        RefreshCatchIds();
        RefreshPath();
        InitializeCatchSetup(canvas.gameObject);
    }

    private void ApplyScenePalette()
    {
        var camera = Camera.main;
        if (camera != null)
            camera.backgroundColor = new Color(0.023f, 0.012f, 0.037f);

        var ground = GameObject.Find("Ground Plane");
        if (ground != null && ground.TryGetComponent<Renderer>(out var renderer))
        {
            var properties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            properties.SetColor("_BaseColor", new Color(0.115f, 0.058f, 0.175f));
            renderer.SetPropertyBlock(properties);
        }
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
        background.color = new Color(0.105f, 0.055f, 0.16f, 0.97f);

        var indicatorObject = new GameObject("Checked", typeof(RectTransform), typeof(Image));
        indicatorObject.transform.SetParent(rect, false);
        var indicatorRect = (RectTransform)indicatorObject.transform;
        indicatorRect.anchorMin = indicatorRect.anchorMax = new Vector2(0f, 0.5f);
        indicatorRect.anchoredPosition = new Vector2(17f, 0f);
        indicatorRect.sizeDelta = new Vector2(14f, 14f);
        var indicator = indicatorObject.GetComponent<Image>();
        indicator.color = new Color(0.68f, 0.37f, 1f);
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
        panel.GetComponent<Image>().color = new Color(0.105f, 0.055f, 0.16f, 0.97f);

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
        crouchUntil = 0;
        ClearAveragePoints();
        distanceTraveled = 0f;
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

    private void CreateCatchVideoPanel(Transform canvas)
    {
        var panel = new GameObject("Catch Video", typeof(RectTransform), typeof(Image), typeof(VideoPlayer));
        panel.transform.SetParent(canvas, false);
        var rect = (RectTransform)panel.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(-10f, 20f);
        rect.sizeDelta = new Vector2(450f, 258f);
        var background = panel.GetComponent<Image>();
        background.color = new Color(0.064f, 0.035f, 0.098f, 0.98f);
        background.raycastTarget = false;
        catchVideoStatus = CreateGraphText(rect, "", 12f, 8f, 426f, 24f, 16f);

        var viewport = new GameObject("Video Surface", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
        catchVideoImage = viewport.GetComponent<RawImage>();
        catchVideoImage.raycastTarget = false;
        catchVideoImage.enabled = false;
        var frame = new GameObject("Video Frame", typeof(RectTransform));
        frame.transform.SetParent(rect, false);
        var frameRect = (RectTransform)frame.transform;
        frameRect.anchorMin = Vector2.zero;
        frameRect.anchorMax = Vector2.one;
        frameRect.offsetMin = new Vector2(10f, 10f);
        frameRect.offsetMax = new Vector2(-10f, -34f);
        viewport.transform.SetParent(frameRect, false);
        catchVideoImage.rectTransform.anchoredPosition = Vector2.zero;
        var aspect = viewport.GetComponent<AspectRatioFitter>();
        aspect.aspectRatio = 16f / 9f;
        aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;

        catchVideoPlayer = panel.GetComponent<VideoPlayer>();
        catchVideoPlayer.playOnAwake = false;
        catchVideoPlayer.source = VideoSource.Url;
        catchVideoPlayer.renderMode = VideoRenderMode.APIOnly;
        catchVideoPlayer.audioOutputMode = VideoAudioOutputMode.None;
        catchVideoPlayer.timeReference = VideoTimeReference.ExternalTime;
        catchVideoPlayer.skipOnDrop = true;
        catchVideoPlayer.errorReceived += (_, message) =>
        {
            catchVideoImage.enabled = false;
            catchVideoStatus.text = $"Video unavailable for catch {catchId}";
            Debug.LogWarning(message, this);
        };
    }

    private void LoadCatchVideo()
    {
        catchVideoPlayer.Stop();
        catchVideoImage.texture = null;
        catchVideoImage.enabled = false;
        pausedVideoTime = double.NaN;
        catchVideoPlayer.externalReferenceTime = 0;

        if (setupVideoPaths.TryGetValue(catchId, out string importedVideo))
        {
            catchVideoPlayer.source = VideoSource.Url;
            catchVideoPlayer.clip = null;
            hasCatchVideo = !string.IsNullOrEmpty(importedVideo) && System.IO.File.Exists(importedVideo);
            catchVideoStatus.text = hasCatchVideo
                ? $"Catch {catchId} · Loading {System.IO.Path.GetFileName(importedVideo)}"
                : $"Catch {catchId} · No video";
            if (hasCatchVideo)
            {
                catchVideoPlayer.url = new System.Uri(importedVideo).AbsoluteUri;
                catchVideoPlayer.Prepare();
            }

            return;
        }

        int linkIndex = catchVideos.FindIndex(link => link.catchId == catchId);
        if (linkIndex >= 0)
        {
            var clip = catchVideos[linkIndex].video;
            hasCatchVideo = clip != null;
            if (!hasCatchVideo)
            {
                catchVideoStatus.text = $"Catch {catchId} · No video";
                return;
            }

            catchVideoStatus.text = $"Catch {catchId} · Loading {clip.name}";
            catchVideoPlayer.source = VideoSource.VideoClip;
            catchVideoPlayer.clip = clip;
            catchVideoPlayer.Prepare();
            return;
        }

        catchVideoPlayer.source = VideoSource.Url;
        catchVideoPlayer.clip = null;
        string folder = Application.isEditor ? Application.dataPath : Application.streamingAssetsPath;
        string file = System.IO.Path.Combine(folder, "Videos Catches", $"catch_{catchId:00}_iphone15.mp4");
        hasCatchVideo = System.IO.File.Exists(file);
        if (!hasCatchVideo)
        {
            catchVideoStatus.text = $"Catch {catchId} · No video";
            return;
        }

        catchVideoStatus.text = $"Catch {catchId} · iPhone 15 · Loading";
        catchVideoPlayer.url = new System.Uri(file).AbsoluteUri;
        catchVideoPlayer.Prepare();
    }

    private void UpdateCatchVideo()
    {
        if (!catchVideoPlayer.isPrepared || timeline.Length == 0)
            return;

        double seconds = elapsedMs / 1000.0 + catchVideoOffsetSeconds;
        double frameDuration = 1.0 / System.Math.Max(1.0, catchVideoPlayer.frameRate);
        double lastFrameTime = System.Math.Max(0, catchVideoPlayer.length - frameDuration);
        double targetTime = System.Math.Clamp(seconds, 0, lastFrameTime);
        catchVideoPlayer.externalReferenceTime = targetTime;

        // Start the decoder even if the tracking timeline is paused on the first sample.
        if (!catchVideoImage.enabled)
        {
            if (!catchVideoPlayer.isPlaying)
                catchVideoPlayer.Play();

            var texture = catchVideoPlayer.texture;
            if (texture == null || catchVideoPlayer.frame < 0)
                return;

            catchVideoImage.texture = texture;
            var fit = catchVideoImage.GetComponent<AspectRatioFitter>();
            fit.aspectRatio = (float)texture.width / texture.height;
            catchVideoImage.enabled = true;
        }

        if (isPlaying && seconds >= 0 && seconds < lastFrameTime)
        {
            pausedVideoTime = double.NaN;
            if (!catchVideoPlayer.isPlaying)
                catchVideoPlayer.Play();
        }
        else
        {
            if (catchVideoPlayer.isPlaying)
                catchVideoPlayer.Pause();

            if (catchVideoPlayer.canSetTime && pausedVideoTime != targetTime)
            {
                pausedVideoTime = targetTime;
                catchVideoPlayer.time = targetTime;
            }
        }

        long displayed = catchVideoPlayer.frame;
        string frameLabel = displayed >= 0 ? (displayed + 1).ToString(CultureInfo.InvariantCulture) : "—";
        catchVideoStatus.text = $"Step {visibleCount}/{timeline.Length} · Video frame {frameLabel}";
    }

    private void CreateAccelerationGraph(Transform canvas)
    {
        var panel = new GameObject("Acceleration Timeline", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvas, false);
        var rect = (RectTransform)panel.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0f);
        rect.anchoredPosition = new Vector2(-20f, 20f);
        rect.sizeDelta = new Vector2(430f, 294f);
        var background = panel.GetComponent<Image>();
        background.color = new Color(0.064f, 0.035f, 0.098f, 0.98f);
        background.raycastTarget = false;

        CreateGraphText(rect, "Acceleration and magnitude", 12f, 10f, 260f, 20f, 16f);
        accelerationGraphStatus = CreateGraphText(rect, "", 273f, 10f, 145f, 20f, 14f);
        accelerationGraphStatus.alignment = TextAlignmentOptions.TopRight;
        CreateGraphText(rect,
            "<color=#E8CCFF>Magnitude</color>   <color=#F58AD5>AX</color>   <color=#AA83FF>AY</color>   <color=#8F9EFF>AZ</color>   <color=#FF55C8>Release</color>   <color=#58F2B0>Pre-spike low</color>   <color=#FF9BDD>Throw back</color>",
            12f, 35f, 405f, 20f, 14f);
        accelerationGraphScale = CreateGraphText(rect, "", 12f, 246f, 170f, 18f, 12f);
        accelerationGraphDuration = CreateGraphText(rect, "", 204f, 246f, 214f, 18f, 12f);
        accelerationGraphDuration.alignment = TextAlignmentOptions.TopRight;
        accelerationGraphYReading = CreateGraphText(rect, "", 12f, 266f, 406f, 20f, 14f);

        var plot = new GameObject("Recorded Samples", typeof(RectTransform), typeof(RawImage), typeof(EventTrigger));
        plot.transform.SetParent(rect, false);
        accelerationGraphPlot = plot.GetComponent<RawImage>();
        var trigger = plot.GetComponent<EventTrigger>();
        var beginScrub = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
        beginScrub.callback.AddListener(data =>
        {
            var pointer = (PointerEventData)data;
            if (pointer.button != PointerEventData.InputButton.Left)
                return;

            pointer.useDragThreshold = false;
            ScrubGraph(pointer);
        });
        trigger.triggers.Add(beginScrub);

        var scrub = new EventTrigger.Entry { eventID = EventTriggerType.Drag };
        scrub.callback.AddListener(data => ScrubGraph((PointerEventData)data));
        trigger.triggers.Add(scrub);
        var endScrub = new EventTrigger.Entry { eventID = EventTriggerType.EndDrag };
        endScrub.callback.AddListener(data => ScrubGraph((PointerEventData)data));
        trigger.triggers.Add(endScrub);
        var plotRect = accelerationGraphPlot.rectTransform;
        plotRect.anchorMin = Vector2.zero;
        plotRect.anchorMax = Vector2.one;
        plotRect.offsetMin = new Vector2(12f, 52f);
        plotRect.offsetMax = new Vector2(-12f, -58f);

        accelerationGraphTexture = new Texture2D(GraphWidth, GraphHeight, TextureFormat.RGBA32, false)
        {
            name = "Acceleration Graph",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        accelerationGraphPlot.texture = accelerationGraphTexture;
        accelerationGraphRelease = CreateGraphMarker(plotRect, "Release", new Color(1f, 0.33f, 0.78f));
        accelerationGraphSecondPeak = CreateGraphMarker(plotRect, "Second Magnitude Peak", new Color(1f, 0.72f, 0.18f));
        accelerationGraphSecondPeak.sizeDelta = new Vector2(4f, 0f);
        accelerationGraphPreSpikeLow = CreateGraphMarker(plotRect, "Pre-spike Low", new Color32(88, 242, 176, 255));
        accelerationGraphThrowBack = CreateGraphMarker(plotRect, "Estimated Throw Back", ThrowBackMarkerColor);
        accelerationGraphThrowBack.sizeDelta = new Vector2(3f, 0f);
        accelerationGraphSelection = CreateGraphMarker(plotRect, "Selected Sample", new Color(0.4f, 0.86f, 1f));
        accelerationGraphCursor = CreateGraphMarker(plotRect, "Playback Cursor", Color.white);
        SetUpGraphZoom();
        CreatePeakClassificationPanel(rect);
        CreatePositionGraph(rect);
    }

    private void CreatePeakClassificationPanel(RectTransform timelinePanel)
    {
        var panel = new GameObject("Second Peak Classification", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(timelinePanel, false);
        var rect = panel.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = Vector2.zero;
        rect.anchoredPosition = new Vector2(0f, 8f);
        rect.sizeDelta = new Vector2(timelinePanel.sizeDelta.x, 124f);
        var background = panel.GetComponent<Image>();
        background.color = timelinePanel.GetComponent<Image>().color;
        background.raycastTarget = false;

        peakClassificationTitle = CreateGraphText(rect, "", 12f, 4f, 406f, 46f, 36f);
        peakClassificationTitle.fontStyle = FontStyles.Bold;
        peakClassificationDetail = CreateGraphText(rect, "", 12f, 51f, 406f, 65f, 15f);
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

    private float GraphTimeFraction(int index)
    {
        double first = timeline[0].Time;
        double duration = timeline[timeline.Length - 1].Time - first;
        return duration > 0 ? Mathf.Clamp01((float)((timeline[index].Time - first) / duration)) : 0f;
    }

    private void CreateBallMarker()
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        ballMarkerMaterial = new Material(shader) { color = new Color(0.90f, 0.82f, 1f) };
        releaseMarkerMaterial = new Material(shader) { color = new Color(1f, 0.22f, 0.71f) };
        averagePointMaterial = new Material(shader) { color = new Color(0.8f, 0.45f, 1f) };

        ballMarker = CreateSphere("Ball", ballMarkerMaterial).GetComponent<MeshRenderer>();
        releaseMarker = CreateSphere("Estimated Release Marker", releaseMarkerMaterial)
            .GetComponent<MeshRenderer>();
        spikeMarker = CreateSphere("Magnitude Spike Marker", releaseMarkerMaterial)
            .GetComponent<MeshRenderer>();
        spikeMarker.enabled = false;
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
        if (catchIds.Length > 0 && !ids.Contains(catchId))
            catchId = catchIds[0];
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
        if (setupOpen)
        {
            ReceiveSetupFileDrops();
            return;
        }

        if (Keyboard.current?.escapeKey.wasPressedThisFrame == true)
        {
            OpenCatchSetup();
            return;
        }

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
            RefreshTimelineEvents();
        }

        if (displayedMinimumDistance != minimumDirectionSwitchDistance)
        {
            RefreshLowestY();
            RefreshTimelineEvents();
        }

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
                playbackStepMs = hasCatchVideo ? 0 : stepTime * 1000.0;
                RefreshTimelineEvents();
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
        int end = autoPauseAtSpike && spikeSampleIndex >= visibleCount
            ? spikeSampleIndex + 1 : timeline.Length;
        while (nextCount < end && PlaybackSampleTimeMs(nextCount) <= elapsedMs)
            nextCount++;

        ApplyPlaybackSamples(nextCount);

        if (visibleCount == timeline.Length)
        {
            elapsedMs = PlaybackSampleTimeMs(timeline.Length - 1);
            isPlaying = false;
        }
        else if (autoPauseAtSpike && nextCount == end && end == spikeSampleIndex + 1)
        {
            elapsedMs = PlaybackSampleTimeMs(spikeSampleIndex);
            isPlaying = false;
        }
    }

    private void SeekPlayback(int index)
    {
        isPlaying = false;
        if (index + 1 < visibleCount)
        {
            visibleCount = 0;
            ClearPlaybackEvents();
            ResetXVelocity();
        }

        if (visibleCount == 0)
        {
            playbackStepMs = hasCatchVideo ? 0 : stepTime * 1000.0;
            RefreshTimelineEvents();
        }

        elapsedMs = PlaybackSampleTimeMs(index);
        lastVelocityEventElapsedMs = elapsedMs;
        averageVelocitySign = 0f;
        establishedVelocitySign = 0;
        ApplyPlaybackSamples(index + 1);
        ballMarker.transform.localPosition = timeline[index].Value * drawnScale;
        UpdateVisualization();
    }

    private void ApplyPlaybackSamples(int nextCount)
    {
        if (nextCount == visibleCount)
            return;

        int previousCount = visibleCount;
        visibleCount = nextCount;
        UpdatePositionLine(previousCount);
        if (secondMagnitudeSpikeIndex >= previousCount && secondMagnitudeSpikeIndex < nextCount &&
            (isPlaying || elapsedMs - PlaybackSampleTimeMs(secondMagnitudeSpikeIndex) < crouchDurationSeconds * 1000.0))
            crouchUntil = Time.unscaledTimeAsDouble + crouchDurationSeconds;

        if (releaseSampleIndex >= previousCount && releaseSampleIndex < nextCount)
        {
            releaseMarker.enabled = true;
            AddPlaybackEvent(releaseSampleIndex, "Estimated release");
            ShowReleaseDiagnostics(releaseSampleIndex);
        }

        for (int index = previousCount; index < nextCount; index++)
        {
            if (bounceAverageHeights.TryGetValue(index, out float averageHeight))
                AddPlaybackEvent(index, System.FormattableString.Invariant($"Magnitude spike · bounce (mean Y {averageHeight:0.000} m)"));
            else if (spikeSamples.Contains(index))
                AddPlaybackEvent(index, System.FormattableString.Invariant($"Magnitude spike · Y {timeline[index].Value.y:0.00000} m"));

            RecordXVelocity(index);
            if (releaseSampleIndex >= 0 && index >= releaseSampleIndex && index <= lowestYSampleIndex &&
                (index - releaseSampleIndex + 1) % SamplesPerAveragePoint == 0)
                AddAveragePoint(index);
        }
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

    private bool IsMagnitudePeak(int index)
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

        return magnitude - baseline / baselineSamples >= spikeMinimumMagnitudeRise;
    }

    private void RefreshTimelineEvents()
    {
        int previousRelease = releaseSampleIndex;
        releaseSampleIndex = FindReleaseSample();
        RefreshPostReleaseMagnitudePeaks();
        preCatchGroundDipIndex = FindPreCatchGroundDip();

        if (previousRelease != releaseSampleIndex)
        {
            RebuildAveragePoints();
            ClearReleaseDiagnostics();
            releaseMarker.enabled = releaseSampleIndex >= 0 && releaseSampleIndex < visibleCount;
            if (releaseMarker.enabled)
                ShowReleaseDiagnostics(releaseSampleIndex);
        }
    }

    private void RefreshPostReleaseMagnitudePeaks()
    {
        displayedPeakClassification = -3;
        spikeSamples.Clear();
        secondMagnitudeSpikeIndex = -1;
        preSpikeLowIndex = -1;
        throwBackSampleIndex = -1;
        bounceAverageHeights.Clear();
        spikeSampleIndex = -1;
        if (releaseSampleIndex < 0 || accelerationBySample == null)
            return;

        const int baselineSamples = 5;
        int releasePulse = releaseAccelerationSampleIndex;
        int skipThrough = Mathf.Max(releaseSampleIndex, releasePulse);
        double earliestSpike = timeline[skipThrough].Time + spikeReleaseIgnoreMs;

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

            if (timeline[i].Time < earliestSpike || !IsMagnitudePeak(i))
                continue;

            spikeSamples.Add(i);
            // The release pulse is the first magnitude peak.
            if (spikeSamples.Count == 1)
            {
                secondMagnitudeSpikeIndex = i;
                preSpikeLowIndex = FindPreSpikeLow(i);
            }
            else if (throwBackSampleIndex < 0 && IsThrowBackPeak(i))
            {
                throwBackSampleIndex = i;
            }

            if (!TryGetPeakAverageHeight(i, out float averageHeight) ||
                Mathf.Abs(averageHeight) > bounceGroundTolerance)
                continue;

            bounceAverageHeights.Add(i, averageHeight);
            if (spikeSampleIndex < 0)
                spikeSampleIndex = i;
        }
    }

    private bool IsThrowBackPeak(int index)
    {
        const double minimumDelayMs = 100;
        const double motionWindowMs = 35;
        const float minimumReturnSpeed = 0.5f;
        if (timeline[index].Time - timeline[secondMagnitudeSpikeIndex].Time < minimumDelayMs)
            return false;

        int end = FindSampleAfterWindow(index, motionWindowMs, timeline.Length - 1);
        if (end < 0)
            return false;

        Vector2 returnDirection = HorizontalDisplacement(secondMagnitudeSpikeIndex, releaseSampleIndex).normalized;
        Vector2 motion = HorizontalDisplacement(index, end);
        float seconds = (float)((timeline[end].Time - timeline[index].Time) / 1000.0);
        return Vector2.Dot(motion, returnDirection) >= minimumReturnSpeed * seconds &&
            Vector2.Dot(motion.normalized, returnDirection) >= 0.5f;
    }

    private bool TryGetPeakAverageHeight(int spikeIndex, out float averageHeight)
    {
        averageHeight = 0f;
        int end = spikeIndex + BounceGroundSampleCount;
        if (end > timeline.Length)
            return false;

        for (int i = spikeIndex; i < end; i++)
            averageHeight += timeline[i].Value.y;

        averageHeight /= BounceGroundSampleCount;
        return float.IsFinite(averageHeight);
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
        releaseDirectionLine.startColor = new Color(0.97f, 0.68f, 1f);
        releaseDirectionLine.endColor = new Color(0.97f, 0.68f, 1f);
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
        UpdateCatchVideo();
        UpdateAccelerationGraphMarkers();
        UpdateTurnMarker(spikeMarker, spikeSampleIndex);
        UpdateBouncePrediction();
        UpdateCrouchPose();
        UpdatePeakClassification();
        UpdateImpactMagnitudeText();
        UpdateBallMagnitudeText();
        if (spikePauseToggle.isOn != autoPauseAtSpike)
            spikePauseToggle.SetIsOnWithoutNotify(autoPauseAtSpike);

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

    private void UpdateCrouchPose()
    {
        if (standingModel == null || crouchModelPrefab == null)
            return;

        bool showCrouch = Time.unscaledTimeAsDouble < crouchUntil;
        if (showCrouch && crouchModel == null)
        {
            Transform standing = standingModel.transform;
            crouchModel = Instantiate(crouchModelPrefab, standing.parent);
            crouchModel.transform.SetLocalPositionAndRotation(standing.localPosition, standing.localRotation);
            crouchModel.transform.localScale = standing.localScale;
        }

        if (crouchModel == null || (crouchModel.activeSelf == showCrouch && standingModel.activeSelf != showCrouch))
            return;

        standingModel.SetActive(!showCrouch);
        crouchModel.SetActive(showCrouch);
    }

    private void OnDisable()
    {
        crouchUntil = 0;
        UpdateCrouchPose();
    }

    private void UpdateBouncePrediction()
    {
        const int fitSamples = 10;
        const int arcSegments = 32;
        const float gravity = 9.81f;
        int impact = spikeSampleIndex;
        if (impact < 0 || impact >= visibleCount ||
            !TryFitImpactVelocity(Mathf.Max(0, impact - fitSamples), impact - 1, out Vector3 incoming) ||
            incoming.sqrMagnitude <= 0f)
        {
            if (incomingVelocityLine != null)
                incomingVelocityLine.enabled = false;
            if (predictedBounceLine != null)
                predictedBounceLine.enabled = false;
            return;
        }

        Vector3 origin = timeline[impact].Value * drawnScale;
        if (incomingVelocityLine == null)
            incomingVelocityLine = CreateBounceLine("VECTOR in", new Color(0.8f, 0.45f, 1f), 5);

        Vector3 direction = incoming.normalized;
        Vector3 tail = origin - incoming * (0.15f * drawnScale);
        Vector3 headBase = Vector3.Lerp(origin, tail, 0.25f);
        Vector3 wing = Vector3.Cross(direction,
            Mathf.Abs(direction.y) > 0.95f ? Vector3.right : Vector3.up).normalized *
            (Vector3.Distance(origin, headBase) * 0.55f);
        incomingVelocityLine.SetPosition(0, tail);
        incomingVelocityLine.SetPosition(1, origin);
        incomingVelocityLine.SetPosition(2, headBase + wing);
        incomingVelocityLine.SetPosition(3, origin);
        incomingVelocityLine.SetPosition(4, headBase - wing);
        incomingVelocityLine.enabled = true;

        float reboundSpeed = -incoming.y * bounceRestitution;
        if (reboundSpeed <= 0f)
        {
            if (predictedBounceLine != null)
                predictedBounceLine.enabled = false;
            return;
        }

        if (predictedBounceLine == null)
            predictedBounceLine = CreateBounceLine("Predicted Bounce Arc", new Color(1f, 0.75f, 0.2f), arcSegments + 1);

        var outgoing = new Vector3(incoming.x * bounceHorizontalRetention, reboundSpeed,
            incoming.z * bounceHorizontalRetention);
        float flightSeconds = 2f * reboundSpeed / gravity;
        for (int i = 0; i <= arcSegments; i++)
        {
            float time = flightSeconds * i / arcSegments;
            Vector3 displacement = outgoing * time + Vector3.down * (0.5f * gravity * time * time);
            predictedBounceLine.SetPosition(i, origin + displacement * drawnScale);
        }

        predictedBounceLine.enabled = true;
    }

    private LineRenderer CreateBounceLine(string objectName, Color color, int points)
    {
        var lineObject = new GameObject(objectName, typeof(LineRenderer));
        lineObject.transform.SetParent(transform, false);
        var line = lineObject.GetComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.sharedMaterial = positionLine.sharedMaterial;
        line.startColor = line.endColor = color;
        line.widthMultiplier = Mathf.Max(lineWidth, 0.03f);
        line.sortingLayerID = spikeMarker.sortingLayerID;
        line.sortingOrder = spikeMarker.sortingOrder + 1;
        line.positionCount = points;
        return line;
    }

    private int FindPreCatchGroundDip()
    {
        if (releaseAccelerationSampleIndex < 0 || secondMagnitudeSpikeIndex < 0)
            return -1;

        for (int i = releaseAccelerationSampleIndex + 1; i < secondMagnitudeSpikeIndex; i++)
        {
            float lower = timeline[i].Value.y;
            float before = timeline[i - 1].Value.y;
            float after = timeline[i + 1].Value.y;
            if (Mathf.Abs(lower) <= bounceGroundTolerance &&
                lower <= before && lower <= after && (lower < before || lower < after))
                return i;
        }

        return -1;
    }

    private void UpdatePeakClassification()
    {
        int peak = secondMagnitudeSpikeIndex;
        bool playbackComplete = timeline.Length > 0 && visibleCount == timeline.Length;
        int sample = peak >= 0 && peak < visibleCount ? peak : playbackComplete ? -2 : -1;
        if (sample == displayedPeakClassification)
            return;

        displayedPeakClassification = sample;
        peakClassificationTitle.color = new Color(0.88f, 0.82f, 0.95f);
        if (sample == -1)
        {
            peakClassificationTitle.text = "WAITING";
            peakClassificationDetail.text = "Classification checks for a dip between throw and catch";
            return;
        }

        if (sample == -2)
        {
            peakClassificationTitle.text = "UNCLASSIFIED";
            peakClassificationDetail.text = releaseAccelerationSampleIndex < 0
                ? "No initial throw spike detected"
                : "No catch spike detected";
            return;
        }

        bool isBounce = preCatchGroundDipIndex >= 0;
        peakClassificationTitle.text = isBounce ? "BOUNCE CATCH" : "REGULAR CATCH";
        peakClassificationTitle.color = isBounce
            ? new Color(1f, 0.76f, 0.27f)
            : new Color(0.47f, 0.95f, 0.83f);
        string groundReading = System.FormattableString.Invariant(
            $"No pre-catch dip within ±{bounceGroundTolerance:0.00} m of Y = 0");
        if (isBounce)
        {
            var dip = timeline[preCatchGroundDipIndex];
            double seconds = (dip.Time - timeline[0].Time) / 1000.0;
            groundReading = System.FormattableString.Invariant(
                $"Ground dip Y {dip.Value.y:0.000} m at {seconds:0.000} s · band ±{bounceGroundTolerance:0.00} m");
        }


        float spikeY = timeline[peak].Value.y;
        float meanAroundSpike = (timeline[peak - 1].Value.y + spikeY + timeline[peak + 1].Value.y) / 3f;
        string threePointReading = float.IsFinite(meanAroundSpike)
            ? System.FormattableString.Invariant($"{meanAroundSpike:0.000} m")
            : "unavailable";
        string dipReading = FormatPreSpikeDip(peak);
        peakClassificationDetail.text = System.FormattableString.Invariant(
            $"Spike Y {spikeY:0.000} m · 3-point mean Y {threePointReading}\n{dipReading}\n{groundReading}");
    }

    private int FindPreSpikeLow(int spikeIndex)
    {
        const double lookbackMs = 200;
        double spikeTime = timeline[spikeIndex].Time;
        int lowestIndex = -1;
        for (int i = spikeIndex - 1; i >= 0 && spikeTime - timeline[i].Time <= lookbackMs; i--)
        {
            float height = timeline[i].Value.y;
            if (float.IsFinite(height) && (lowestIndex < 0 || height < timeline[lowestIndex].Value.y))
                lowestIndex = i;
        }

        return lowestIndex;
    }

    private string FormatPreSpikeDip(int spikeIndex)
    {
        if (preSpikeLowIndex < 0)
            return "Pre-spike low Y unavailable (200 ms window)";

        var lowest = timeline[preSpikeLowIndex];
        double leadTime = timeline[spikeIndex].Time - lowest.Time;
        return System.FormattableString.Invariant(
            $"Pre-spike low Y {lowest.Value.y:0.000} m · {leadTime:0} ms before spike");
    }

    private void UpdateImpactMagnitudeText()
    {
        const string heading = "Magnitude before bounce (sensor units)";
        int sample = accelerationBySample != null && spikeSampleIndex >= 0 && spikeSampleIndex < visibleCount
            ? spikeSampleIndex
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

        text.Append(System.FormattableString.Invariant($"\n<b>Y at spike:</b> {timeline[sample].Value.y:0.00000} m"));

        text.Append(System.FormattableString.Invariant(
            $"\n<b>Mean Y at and after spike:</b> {bounceAverageHeights[sample]:0.00000} m"));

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
        arrowMesh.colors = Enumerable.Repeat(new Color(0.91f, 0.74f, 1f), arrowMesh.vertexCount).ToArray();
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
        DisposeCatchSetup();
        ClearReleaseDiagnostics();
        ClearAveragePoints();
        if (crouchModel != null)
            Destroy(crouchModel);
        if (incomingVelocityLine != null)
            Destroy(incomingVelocityLine.gameObject);
        if (predictedBounceLine != null)
            Destroy(predictedBounceLine.gameObject);
        Destroy(accelerationGraphTexture);
        Destroy(positionGraphTexture);
        Destroy(ballMarkerMaterial);
        Destroy(releaseMarkerMaterial);
        Destroy(averagePointMaterial);
        if (ballMarker != null)
            Destroy(ballMarker.gameObject);
        if (releaseMarker != null)
            Destroy(releaseMarker.gameObject);
        if (spikeMarker != null)
            Destroy(spikeMarker.gameObject);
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
        LoadCatchVideo();
        FrameCatchIn3D();
        RefreshAcceleration();
        DrawAccelerationGraph();
        RefreshLowestY();
        RefreshTimelineEvents();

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