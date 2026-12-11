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
    [SerializeField, Min(0.01f)] private float ballFollowSpeed = 20f;

    [SerializeField, Min(0.01f), Tooltip("Larger values require a longer change in smoothed X velocity direction.")]
    private float velocitySignAveragingTime = 0.35f;
    [SerializeField, Min(0f), Tooltip("Cumulative distance along the recorded XY trail before direction detection starts. Independent of Path Scale.")]
    private float minimumDirectionSwitchDistance = 0.1f;

    private RectTransform playbackEventEntries;
    private int previousVelocitySampleIndex;
    [SerializeField, Min(0.01f)] private float xVelocityFollowSpeed = 8f;
    private float displayedMinimumDistance;
    private int bounceSampleIndex = -1;
    private int playedBounceSampleIndex = -1;
    private float smoothedXVelocity;
    private float? targetXVelocity;
    private float averageVelocitySign;
    private int establishedVelocitySign;
    private float distanceTraveled;
    private LineRenderer positionLine;
    [SerializeField, Min(0.01f)] private float simulatedBounceGravity = 9.81f;
    [SerializeField, Min(0f), Tooltip("Upward launch boost in m/s per recorded acceleration magnitude unit.")]
    private float bounceMagnitudeBoost = 0.5f;

    private SpriteRenderer ballMarker;
    private SpriteRenderer simulatedBounceBall;

    [SerializeField, Min(0.01f), Tooltip("Maximum RMS positional error allowed for a flight arc, in metres.")]
    private float releaseArcFitTolerance = 0.12f;
    [SerializeField, Min(0.05f), Tooltip("Minimum recorded duration used to fit each candidate arc.")]
    private float releaseArcWindowSeconds = 0.2f;
    [SerializeField, Min(0.1f), Tooltip("Seconds of recorded motion to search from the start of the catch.")]
    private float releaseSearchSeconds = 2f;

    private SpriteRenderer releaseMarker;
    private int releaseSampleIndex = -1;
    private Vector2 simulatedBounceOrigin;
    private Vector2 simulatedBounceVelocity;
    private double simulatedBounceStartMs;
    private Sprite ballSprite;
    private Texture2D ballTexture;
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
    private (double Time, Vector2 Value, float Z, float Magnitude)[] timeline = System.Array.Empty<(double Time, Vector2 Value, float Z, float Magnitude)>();
    private TextAsset drawnSamples;
    private TextAsset loadedAccelerationSamples;
    private (Vector2 Direction, float Magnitude)[] accelerationBySample;
    private int visibleCount;
    private bool isPlaying;
    private double elapsedMs;
    private double playbackStepMs;
    private double playbackStartedAt;

    private void Start()
    {
        positionLine = GetComponent<LineRenderer>();
        var canvas = new GameObject("Catch Playback UI", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        canvas.transform.SetParent(transform, false);
        canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

        if (catchNumberText == null)
            catchNumberText = CreateCatchNumberText(canvas.transform);

        CreateTrailToggle(canvas.transform);
        playbackEventEntries = CreatePlaybackList(canvas.transform, "Playback events", -20f);
        CreateBallMarker();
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

    private void CreateTrailToggle(Transform canvas)
    {
        if (EventSystem.current == null)
        {
            ownedEventSystem = new GameObject("Catch Playback Event System",
                typeof(EventSystem), typeof(InputSystemUIInputModule));
        }

        var toggleObject = new GameObject("Show Trail", typeof(RectTransform), typeof(Image), typeof(Toggle));
        toggleObject.transform.SetParent(canvas, false);
        var rect = (RectTransform)toggleObject.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(20f, -65f);
        rect.sizeDelta = new Vector2(144f, 34f);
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
        label.text = "Show trail";
        label.fontSize = 18f;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.raycastTarget = false;

        var toggle = toggleObject.GetComponent<Toggle>();
        toggle.targetGraphic = background;
        toggle.graphic = indicator;
        toggle.navigation = new Navigation { mode = Navigation.Mode.None };
        toggle.SetIsOnWithoutNotify(positionLine.enabled);
        toggle.onValueChanged.AddListener(show => positionLine.enabled = show);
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
        for (int i = playbackEventEntries.childCount - 1; i >= 0; i--)
        {
            var entry = playbackEventEntries.GetChild(i).gameObject;
            entry.SetActive(false);
            Destroy(entry);
        }

        playbackEventEntries.anchoredPosition = Vector2.zero;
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
                traveled += Vector2.Distance(timeline[i - 1].Value, timeline[i].Value);

            if (traveled >= displayedMinimumDistance &&
                (lowestIndex < 0 || timeline[i].Value.y < timeline[lowestIndex].Value.y))
                lowestIndex = i;
        }

        if (lowestIndex < 0)
            return;

        const int samplesOnEachSide = 5;
        int first = Mathf.Max(0, lowestIndex - samplesOnEachSide);
        int last = Mathf.Min(timeline.Length - 1, lowestIndex + samplesOnEachSide);
        int previous = Mathf.Max(0, first - 1);
        while (previous > 0 && timeline[previous - 1].Time == timeline[previous].Time)
            previous--;

        double beforeSum = 0, afterSum = 0;
        int beforeCount = 0, afterCount = 0;
        for (int i = first; i <= last; i++)
        {
            if (!TryGetAxisVelocity(i, previous, vertical: true, out double velocity))
                continue;

            previous = i;
            if (i < lowestIndex)
            {
                beforeSum += velocity;
                beforeCount++;
            }
            else if (i > lowestIndex)
            {
                afterSum += velocity;
                afterCount++;
            }
        }

        if (beforeCount > 0 && afterCount > 0 && beforeSum < afterSum)
            bounceSampleIndex = lowestIndex;
    }

    private bool TryGetAxisVelocity(int index, int previousIndex, bool vertical, out double velocity)
    {
        var current = timeline[index];
        var previous = timeline[previousIndex];
        double seconds = (current.Time - previous.Time) / 1000.0;
        Vector2 displacement = current.Value - previous.Value;
        velocity = seconds > 0 ? (vertical ? displacement.y : displacement.x) / seconds : 0;
        return seconds > 0;
    }



    private bool UpdateVelocityDirectionEvent(int index, double stepSeconds)
    {
        if (stepSeconds <= 0 || !targetXVelocity.HasValue)
            return false;

        float smoothing = 1f - Mathf.Exp(-xVelocityFollowSpeed * (float)stepSeconds);
        smoothedXVelocity = Mathf.Lerp(smoothedXVelocity, targetXVelocity.Value, smoothing);
        if (distanceTraveled < minimumDirectionSwitchDistance)
            return false;

        const float velocityDeadZone = 0.001f;
        float sign = Mathf.Abs(smoothedXVelocity) < velocityDeadZone ? 0f : Mathf.Sign(smoothedXVelocity);
        float blend = 1f - Mathf.Exp(-(float)stepSeconds / velocitySignAveragingTime);
        averageVelocitySign = Mathf.Lerp(averageVelocitySign, sign, blend);

        const float dominanceThreshold = 0.6f;
        if (Mathf.Abs(averageVelocitySign) < dominanceThreshold)
            return false;

        int direction = averageVelocitySign > 0f ? 1 : -1;
        bool switched = establishedVelocitySign != 0 && direction != establishedVelocitySign;
        establishedVelocitySign = direction;
        if (switched)
            AddPlaybackEvent(index, direction > 0 ? "Direction switch to +X" : "Direction switch to −X");

        return switched;
    }

    private void RecordXVelocity(int index)
    {
        var current = timeline[index];
        if (index == 0)
        {
            previousVelocitySampleIndex = index;
            return;
        }

        distanceTraveled += Vector2.Distance(timeline[index - 1].Value, current.Value);
        if (!TryGetAxisVelocity(index, previousVelocitySampleIndex, vertical: false, out double vx))
            return;

        targetXVelocity = (float)vx;
        previousVelocitySampleIndex = index;
    }

    private void ResetXVelocity()
    {
        playedBounceSampleIndex = -1;
        simulatedBounceBall.enabled = false;
        releaseSampleIndex = -1;
        releaseMarker.enabled = false;
        distanceTraveled = 0f;
        targetXVelocity = null;
        smoothedXVelocity = 0f;
        previousVelocitySampleIndex = 0;
    }

    private void CreateBallMarker()
    {
        const int size = 64;
        ballTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color32[size * size];
        var center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), center);
                byte alpha = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(size * 0.5f - 1f - distance));
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
        }

        ballTexture.SetPixels32(pixels);
        ballTexture.Apply();
        ballSprite = Sprite.Create(ballTexture, new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f), size);

        var marker = new GameObject("Ball", typeof(SpriteRenderer));
        marker.transform.SetParent(transform, false);
        ballMarker = marker.GetComponent<SpriteRenderer>();
        ballMarker.sprite = ballSprite;
        ballMarker.sortingLayerID = positionLine.sortingLayerID;
        ballMarker.sortingOrder = positionLine.sortingOrder + 1;
        ballMarker.enabled = false;

        var simulated = new GameObject("Simulated Bounce Ball", typeof(SpriteRenderer));
        simulated.transform.SetParent(transform, false);
        simulatedBounceBall = simulated.GetComponent<SpriteRenderer>();
        simulatedBounceBall.sprite = ballSprite;
        simulatedBounceBall.color = Color.red;
        simulatedBounceBall.sortingLayerID = ballMarker.sortingLayerID;
        simulatedBounceBall.sortingOrder = ballMarker.sortingOrder + 1;
        simulatedBounceBall.enabled = false;

        var release = new GameObject("Estimated Release Marker", typeof(SpriteRenderer));
        release.transform.SetParent(transform, false);
        releaseMarker = release.GetComponent<SpriteRenderer>();
        releaseMarker.sprite = ballSprite;
        releaseMarker.color = Color.red;
        releaseMarker.sortingLayerID = ballMarker.sortingLayerID;
        releaseMarker.sortingOrder = ballMarker.sortingOrder + 2;
        releaseMarker.enabled = false;
    }

    private void UpdateBallMarker()
    {
        if (visibleCount == 0)
        {
            ballMarker.enabled = false;
            return;
        }

        Vector3 target = (Vector3)timeline[visibleCount - 1].Value * drawnScale;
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
            RefreshAcceleration();

        if (displayedMinimumDistance != minimumDirectionSwitchDistance)
            RefreshLowestY();

        positionLine.widthMultiplier = lineWidth;
        if (drawnScale != pathScale)
        {
            drawnScale = pathScale;
            UpdatePositionLine(0);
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
        int previousCount = visibleCount;

        while (visibleCount < timeline.Length)
        {
            int index = visibleCount;
            double sampleMs = GetPlaybackSampleTime(index);
            if (sampleMs > elapsedMs)
                break;

            visibleCount++;
            if (index == releaseSampleIndex)
            {
                releaseMarker.enabled = true;
                AddPlaybackEvent(index, "Estimated release");
            }

            if (playedBounceSampleIndex < 0 && index == bounceSampleIndex)
            {
                playedBounceSampleIndex = index;
                AddPlaybackEvent(index, "Bounce");
                LaunchSimulatedBounce(index, sampleMs);
            }

            RecordXVelocity(index);
            double stepSeconds = index > 0 ? (sampleMs - GetPlaybackSampleTime(index - 1)) / 1000.0 : 0;
            if (UpdateVelocityDirectionEvent(index, stepSeconds))
            {
                elapsedMs = sampleMs;
                isPlaying = false;
                break;
            }
        }

        if (previousCount != visibleCount)
            UpdatePositionLine(previousCount);
        if (visibleCount == timeline.Length)
            isPlaying = false;
    }

    private double GetPlaybackSampleTime(int index)
    {
        return playbackStepMs > 0 ? index * playbackStepMs : timeline[index].Time - timeline[0].Time;
    }

    private void UpdatePositionLine(int startIndex)
    {
        positionLine.positionCount = visibleCount;
        for (int i = startIndex; i < visibleCount; i++)
            positionLine.SetPosition(i, (Vector3)timeline[i].Value * drawnScale);
    }

    private int FindReleaseSample()
    {
        if (timeline.Length < 12)
            return -1;

        const double confirmationMs = 60;
        double windowMs = releaseArcWindowSeconds * 1000.0;
        double searchEnd = timeline[0].Time + releaseSearchSeconds * 1000.0;
        int limit = bounceSampleIndex >= 0 ? bounceSampleIndex : timeline.Length - 1;
        int end = 1;
        int alignedStart = -1;

        for (int start = 0; start < limit && timeline[start].Time <= searchEnd; start++)
        {
            end = Mathf.Max(end, start + 1);
            while (end <= limit && timeline[end].Time - timeline[start].Time < windowMs)
                end++;
            if (end > limit)
                break;

            if (!TryFitFlightArc(start, end, out var fittedStart, out var fittedVelocity))
            {
                alignedStart = -1;
                continue;
            }

            if (alignedStart < 0)
                alignedStart = start;
            if (timeline[start].Time - timeline[alignedStart].Time >= confirmationMs)
                return TraceReleaseBackward(alignedStart, start, fittedStart, fittedVelocity);
        }

        return -1;
    }

    private int TraceReleaseBackward(int alignedStart, int fitStart, Vector2 fittedStart, Vector2 fittedVelocity)
    {
        const float gravity = 9.81f;
        const int toleratedOutliers = 2;
        double fitTime = timeline[fitStart].Time;
        double earliest = timeline[alignedStart].Time - releaseArcWindowSeconds * 1000.0;
        int release = alignedStart;
        int consecutiveOutliers = 0;
        for (int index = alignedStart - 1; index >= 0 && timeline[index].Time >= earliest; index--)
        {
            float t = (float)((timeline[index].Time - fitTime) / 1000.0);
            Vector2 predicted = fittedStart + fittedVelocity * t;
            predicted.y -= 0.5f * gravity * t * t;

            if (Vector2.Distance(predicted, timeline[index].Value) <= releaseArcFitTolerance)
            {
                release = index;
                consecutiveOutliers = 0;
            }
            else if (++consecutiveOutliers > toleratedOutliers)
            {
                break;
            }
        }

        return release;
    }

    private bool TryFitFlightArc(int start, int end, out Vector2 fittedStart, out Vector2 fittedVelocity)
    {
        fittedStart = Vector2.zero;
        fittedVelocity = Vector2.zero;
        const int minimumSamples = 12;
        const double gravity = 9.81;
        const double minimumHorizontalSpeed = 4.0;
        int count = end - start + 1;
        if (count < minimumSamples)
            return false;

        // Removing the gravitational drop makes both axes linear in recorded time.
        var origin = timeline[start];
        double sumTime = 0, sumTimeSquared = 0;
        double sumX = 0, sumY = 0, sumXSquared = 0, sumYSquared = 0;
        double sumTimeX = 0, sumTimeY = 0;
        for (int i = start; i <= end; i++)
        {
            double t = (timeline[i].Time - origin.Time) / 1000.0;
            double x = timeline[i].Value.x - origin.Value.x;
            double y = timeline[i].Value.y - origin.Value.y + 0.5 * gravity * t * t;
            sumTime += t;
            sumTimeSquared += t * t;
            sumX += x;
            sumY += y;
            sumXSquared += x * x;
            sumYSquared += y * y;
            sumTimeX += t * x;
            sumTimeY += t * y;
        }

        double timeVariance = sumTimeSquared - sumTime * sumTime / count;
        if (timeVariance <= 0)
            return false;

        double timeXCovariance = sumTimeX - sumTime * sumX / count;
        double timeYCovariance = sumTimeY - sumTime * sumY / count;
        if (System.Math.Abs(timeXCovariance / timeVariance) < minimumHorizontalSpeed)
            return false;

        double variation = sumXSquared - sumX * sumX / count + sumYSquared - sumY * sumY / count;
        double explained = (timeXCovariance * timeXCovariance + timeYCovariance * timeYCovariance) / timeVariance;
        double meanSquaredError = System.Math.Max(0, variation - explained) / count;
        if (meanSquaredError > releaseArcFitTolerance * releaseArcFitTolerance)
            return false;

        double vx = timeXCovariance / timeVariance;
        double vy = timeYCovariance / timeVariance;
        fittedVelocity = new Vector2((float)vx, (float)vy);
        fittedStart = origin.Value + new Vector2((float)((sumX - vx * sumTime) / count),
            (float)((sumY - vy * sumTime) / count));
        return true;
    }

    private void LaunchSimulatedBounce(int index, double sampleMs)
    {
        var bounce = timeline[index];
        simulatedBounceOrigin = bounce.Value;
        simulatedBounceStartMs = sampleMs;
        simulatedBounceVelocity = Vector2.zero;

        const int launchSamples = 5;
        int last = Mathf.Min(timeline.Length - 1, index + launchSamples);
        double seconds = (timeline[last].Time - bounce.Time) / 1000.0;
        if (seconds > 0)
            simulatedBounceVelocity = (timeline[last].Value - bounce.Value) / (float)seconds;

        float magnitude = accelerationBySample != null ? accelerationBySample[index].Magnitude : 0f;
        simulatedBounceVelocity.y = Mathf.Max(0f, simulatedBounceVelocity.y) + magnitude * bounceMagnitudeBoost;
        simulatedBounceBall.enabled = true;
        UpdateSimulatedBounceBall();
    }

    private void UpdateSimulatedBounceBall()
    {
        if (!simulatedBounceBall.enabled)
            return;

        float gravity = Mathf.Max(0.01f, simulatedBounceGravity);
        float flightTime = 2f * simulatedBounceVelocity.y / gravity;
        float seconds = Mathf.Clamp((float)((elapsedMs - simulatedBounceStartMs) / 1000.0), 0f, flightTime);
        Vector2 position = simulatedBounceOrigin + simulatedBounceVelocity * seconds;
        position.y -= 0.5f * gravity * seconds * seconds;
        simulatedBounceBall.transform.localPosition = (Vector3)position * pathScale;
        simulatedBounceBall.transform.localScale = Vector3.one * ballDiameter;
    }

    private void UpdateVisualization()
    {
        UpdateBallMarker();
        UpdateSimulatedBounceBall();
        if (releaseMarker.enabled)
        {
            releaseMarker.transform.localPosition = (Vector3)timeline[releaseSampleIndex].Value * pathScale;
            releaseMarker.transform.localScale = Vector3.one * (ballDiameter * 1.35f);
        }

        if (visibleCount == 0 || accelerationBySample == null)
        {
            HideArrow();
            return;
        }

        var (direction, magnitude) = accelerationBySample[visibleCount - 1];
        if (direction.sqrMagnitude == 0f || magnitude <= 0f)
        {
            HideArrow();
            return;
        }

        if (accelerationArrow == null)
            CreateArrow();

        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        accelerationArrow.localRotation = Quaternion.Euler(0f, 0f, angle);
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
        Destroy(ballSprite);
        Destroy(ballTexture);
        if (ballMarker != null)
            Destroy(ballMarker.gameObject);
        if (simulatedBounceBall != null)
            Destroy(simulatedBounceBall.gameObject);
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
            : System.Array.Empty<(double Time, Vector2 Value, float Z, float Magnitude)>();
        unfilteredTimes = unfiltered.Select(sample => sample.Time).ToArray();
        retainedSampleIndices = FindRetainedSamples(unfiltered);
        timeline = retainedSampleIndices.Select(index => unfiltered[index]).ToArray();
        RefreshLowestY();
        RefreshAcceleration();

        if (accelerationArrow != null)
            accelerationArrow.localRotation = Quaternion.identity;
        UpdateVisualization();
    }

    private int[] FindRetainedSamples((double Time, Vector2 Value, float Z, float Magnitude)[] positions)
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
                Vector2 delta = current.Value - last.Value;
                float dz = current.Z - last.Z;
                double maxDistance = teleportDistanceAllowance + teleportMaxSpeed * seconds;
                double distanceSquared = (double)delta.x * delta.x + (double)delta.y * delta.y + (double)dz * dz;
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
            .Select(index => (acceleration[index].Value, acceleration[index].Magnitude)).ToArray();
    }

    private (double Time, Vector2 Value, float Z, float Magnitude)[] ReadTimeline(TextAsset source, bool readMagnitude = false)
    {
        var catchSamples = new List<(double Time, Vector2 Value, float Z, float Magnitude)>();
        foreach (string row in source.text.Split('\n'))
        {
            string[] fields = row.TrimEnd('\r').Split(',');
            if ((fields.Length != 5 && (!readMagnitude || fields.Length != 6)) ||
                !int.TryParse(fields[0], out int id) ||
                id != catchId)
                continue;

            double time = double.Parse(fields[1], CultureInfo.InvariantCulture);
            var position = new Vector2(
                float.Parse(fields[2], CultureInfo.InvariantCulture),
                float.Parse(fields[3], CultureInfo.InvariantCulture));
            float z = float.Parse(fields[4], CultureInfo.InvariantCulture);
            float magnitude = 0f;
            if (readMagnitude)
            {
                if (fields.Length == 6)
                    magnitude = float.Parse(fields[5], CultureInfo.InvariantCulture);
                else
                    magnitude = Mathf.Sqrt(position.sqrMagnitude + z * z);
            }

            catchSamples.Add((time, position, z, magnitude));
        }

        return catchSamples.OrderBy(sample => sample.Time).ToArray();
    }
}
