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
    [SerializeField, Min(0.01f)] private float arrowLength = 0.25f;
    public int catchId = 1;
    [SerializeField, Min(0f), Tooltip("Seconds per point. Zero uses the recorded timestamps. Applied when playback starts from the beginning.")]
    private float stepTime = 0f;

    [SerializeField] private TMP_Text catchNumberText;

    [SerializeField, Min(0.01f)] private float ballDiameter = 0.15f;
    [SerializeField, Min(0.01f)] private float ballFollowSpeed = 20f;

    private LineRenderer positionLine;
    private SpriteRenderer ballMarker;
    private Sprite ballSprite;
    private Texture2D ballTexture;
    private GameObject ownedEventSystem;
    private float drawnScale;
    private Transform accelerationArrow;
    private Mesh arrowMesh;
    private Material arrowMaterial;
    private int[] catchIds = System.Array.Empty<int>();
    private int drawnCatchId;
    private (double Time, Vector2 Value)[] timeline = System.Array.Empty<(double, Vector2)>();
    private TextAsset drawnSamples;
    private TextAsset loadedAccelerationSamples;
    private Vector2[] accelerationBySample;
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

        if (samples != drawnSamples || catchId != drawnCatchId)
            RefreshPath();
        else if (accelerationSamples != loadedAccelerationSamples)
            RefreshAcceleration();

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
            }

            if (visibleCount == 0)
                playbackStepMs = stepTime * 1000.0;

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
        }

        if (visibleCount == timeline.Length)
            isPlaying = false;
    }

    private void UpdatePositionLine(int startIndex)
    {
        positionLine.positionCount = visibleCount;
        for (int i = startIndex; i < visibleCount; i++)
            positionLine.SetPosition(i, (Vector3)timeline[i].Value * drawnScale);
    }

    private void UpdateVisualization()
    {
        UpdateBallMarker();
        if (visibleCount == 0 || accelerationBySample == null)
        {
            HideArrow();
            return;
        }

        Vector2 acceleration = accelerationBySample[visibleCount - 1];
        if (acceleration.sqrMagnitude == 0f)
        {
            HideArrow();
            return;
        }

        if (accelerationArrow == null)
            CreateArrow();

        float angle = Mathf.Atan2(acceleration.y, acceleration.x) * Mathf.Rad2Deg;
        accelerationArrow.localRotation = Quaternion.Euler(0f, 0f, angle);
        accelerationArrow.localScale = Vector3.one * arrowLength;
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
        if (ownedEventSystem != null)
            Destroy(ownedEventSystem);

        Destroy(arrowMesh);
        Destroy(arrowMaterial);
        if (accelerationArrow != null)
            Destroy(accelerationArrow.gameObject);
    }

    private void RefreshPath()
    {
        drawnSamples = samples;
        drawnScale = pathScale;
        positionLine.positionCount = 0;
        drawnCatchId = catchId;
        if (catchNumberText != null)
            catchNumberText.text = $"Catch {catchId}";

        visibleCount = 0;
        elapsedMs = 0;
        isPlaying = false;
        timeline = drawnSamples != null
            ? ReadTimeline(drawnSamples)
            : System.Array.Empty<(double, Vector2)>();
        RefreshAcceleration();

        if (accelerationArrow != null)
            accelerationArrow.localRotation = Quaternion.identity;
        UpdateVisualization();
    }

    private void RefreshAcceleration()
    {
        loadedAccelerationSamples = accelerationSamples;
        accelerationBySample = null;
        if (accelerationSamples == null || timeline.Length == 0)
            return;

        var acceleration = ReadTimeline(accelerationSamples);
        if (acceleration.Length != timeline.Length ||
            acceleration.Where((sample, index) => sample.Time != timeline[index].Time).Any())
        {
            Debug.LogWarning($"Catch {catchId}: position and acceleration samples do not share the same timestamps.", this);
            return;
        }

        accelerationBySample = acceleration.Select(sample => sample.Value).ToArray();
    }

    private (double Time, Vector2 Value)[] ReadTimeline(TextAsset source)
    {
        var catchSamples = new List<(double Time, Vector2 Value)>();
        foreach (string row in source.text.Split('\n'))
        {
            string[] fields = row.TrimEnd('\r').Split(',');
            if (fields.Length != 5 ||
                !int.TryParse(fields[0], out int id) ||
                id != catchId)
                continue;

            double time = double.Parse(fields[1], CultureInfo.InvariantCulture);
            var position = new Vector2(
                float.Parse(fields[2], CultureInfo.InvariantCulture),
                float.Parse(fields[3], CultureInfo.InvariantCulture));
            catchSamples.Add((time, position));
        }

        return catchSamples.OrderBy(sample => sample.Time).ToArray();
    }
}
