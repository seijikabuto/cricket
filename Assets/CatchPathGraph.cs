using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public partial class CatchPath
{
    private float graphViewStart;
    private float graphViewSpan = 1f;
    private int graphSelectedSample = -1;
    private int graphFollowedSample = -1;
    private int lastGraphSecondPeak = -2;
    private int lastGraphPreSpikeLow = -2;
    private int lastGraphThrowBack = -2;

    private RawImage positionGraphPlot;
    private Texture2D positionGraphTexture;
    private TMP_Text positionGraphReading;
    private TMP_Text positionGraphRange;
    private RectTransform positionGraphCursor;
    private RectTransform positionGraphRelease;
    private RectTransform positionGraphSecondPeak;
    private RectTransform positionGraphPreSpikeLow;
    private RectTransform positionGraphThrowBack;
    private RectTransform positionGraphSelection;

    private void CreatePositionGraph(RectTransform accelerationPanel)
    {
        var panel = new GameObject("Y Position Over Time", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(accelerationPanel, false);
        var rect = panel.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = Vector2.zero;
        rect.anchoredPosition = new Vector2(0f, 140f);
        rect.sizeDelta = new Vector2(accelerationPanel.sizeDelta.x, 186f);
        var background = panel.GetComponent<Image>();
        background.color = accelerationPanel.GetComponent<Image>().color;
        background.raycastTarget = false;

        CreateGraphText(rect, "Y Position Over Time", 12f, 8f, 200f, 22f, 16f);
        positionGraphReading = CreateGraphText(rect, "", 218f, 8f, 200f, 22f, 14f);
        positionGraphReading.alignment = TextAlignmentOptions.TopRight;
        positionGraphRange = CreateGraphText(rect, "", 12f, 162f, 406f, 20f, 13f);
        var plot = new GameObject("Recorded Y Positions", typeof(RectTransform), typeof(RawImage));
        plot.transform.SetParent(rect, false);
        positionGraphPlot = plot.GetComponent<RawImage>();
        positionGraphPlot.raycastTarget = false;
        var plotRect = positionGraphPlot.rectTransform;
        plotRect.anchorMin = plotRect.anchorMax = plotRect.pivot = new Vector2(0f, 1f);
        plotRect.anchoredPosition = new Vector2(12f, -33f);
        plotRect.sizeDelta = new Vector2(406f, 124f);
        positionGraphTexture = new Texture2D(GraphWidth, GraphHeight, TextureFormat.RGBA32, false)
        {
            name = "Y Position Graph",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        positionGraphPlot.texture = positionGraphTexture;

        positionGraphRelease = CreateGraphMarker(plotRect, "Release", new Color(1f, 0.33f, 0.78f));
        positionGraphSecondPeak = CreateGraphMarker(plotRect, "Second Magnitude Peak", new Color(1f, 0.72f, 0.18f));
        positionGraphSecondPeak.sizeDelta = new Vector2(4f, 0f);
        positionGraphPreSpikeLow = CreateGraphMarker(plotRect, "Pre-spike Low", new Color32(88, 242, 176, 255));
        positionGraphThrowBack = CreateGraphMarker(plotRect, "Estimated Throw Back", ThrowBackMarkerColor);
        positionGraphThrowBack.sizeDelta = new Vector2(3f, 0f);
        positionGraphSelection = CreateGraphMarker(plotRect, "Selected Sample", new Color(0.4f, 0.86f, 1f));
        positionGraphCursor = CreateGraphMarker(plotRect, "Playback Cursor", Color.white);
    }

    private void SetUpGraphZoom()
    {
        var trigger = accelerationGraphPlot.GetComponent<EventTrigger>();

        var scroll = new EventTrigger.Entry { eventID = EventTriggerType.Scroll };
        scroll.callback.AddListener(data => ZoomGraph((PointerEventData)data));
        trigger.triggers.Add(scroll);

        var pan = new EventTrigger.Entry { eventID = EventTriggerType.Drag };
        pan.callback.AddListener(data => PanGraph((PointerEventData)data));
        trigger.triggers.Add(pan);
    }

    private bool TryGetPlotFraction(Vector2 screenPosition, Camera eventCamera, out float fraction)
    {
        fraction = 0f;
        RectTransform plot = accelerationGraphPlot.rectTransform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                plot, screenPosition, eventCamera, out Vector2 local))
            return false;

        fraction = (local.x - plot.rect.xMin) / plot.rect.width;
        return true;
    }

    private void ZoomGraph(PointerEventData pointer)
    {
        if (timeline.Length < 2 || Mathf.Approximately(pointer.scrollDelta.y, 0f) ||
            !TryGetPlotFraction(pointer.position, pointer.enterEventCamera, out float fraction))
            return;

        fraction = Mathf.Clamp01(fraction);
        float minimumSpan = Mathf.Min(1f, 8f / (timeline.Length - 1));
        float anchor = graphViewStart + fraction * graphViewSpan;
        float zoom = pointer.scrollDelta.y > 0f ? 0.8f : 1.25f;
        float span = Mathf.Clamp(graphViewSpan * zoom, minimumSpan, 1f);
        SetGraphView(anchor - fraction * span, span);
    }

    private void PanGraph(PointerEventData pointer)
    {
        if (pointer.button == PointerEventData.InputButton.Left || timeline.Length < 2 ||
            !TryGetPlotFraction(pointer.position, pointer.pressEventCamera, out float current) ||
            !TryGetPlotFraction(pointer.position - pointer.delta, pointer.pressEventCamera, out float previous))
            return;

        SetGraphView(graphViewStart - (current - previous) * graphViewSpan, graphViewSpan);
    }

    private void SetGraphView(float start, float span)
    {
        start = Mathf.Clamp(start, 0f, 1f - span);
        if (start == graphViewStart && span == graphViewSpan)
            return;

        graphViewStart = start;
        graphViewSpan = span;
        RedrawAccelerationGraph();
    }

    private void ScrubGraph(PointerEventData click)
    {
        if (click.button != PointerEventData.InputButton.Left || timeline.Length == 0 ||
            !TryGetPlotFraction(click.position, click.pressEventCamera, out float fraction))
            return;

        float viewFraction = graphViewStart + Mathf.Clamp01(fraction) * graphViewSpan;
        double startTime = timeline[0].Time;
        double targetTime = startTime + viewFraction * (timeline[timeline.Length - 1].Time - startTime);
        int nearest = 0;
        for (int i = 1; i < timeline.Length; i++)
        {
            if (System.Math.Abs(timeline[i].Time - targetTime) < System.Math.Abs(timeline[nearest].Time - targetTime))
                nearest = i;
        }

        SeekPlayback(nearest);
        graphSelectedSample = nearest;
        SetGraphMarker(accelerationGraphSelection, accelerationGraphPlot.enabled ? nearest : -1);
        SetGraphMarker(positionGraphSelection, nearest);
        double seconds = (timeline[nearest].Time - startTime) / 1000.0;
        accelerationGraphYReading.text = System.FormattableString.Invariant(
            $"Selected {seconds:0.000} s   ·   Y position {timeline[nearest].Value.y:0.00000} m");
    }

    private void DrawAccelerationGraph()
    {
        graphViewStart = 0f;
        graphViewSpan = 1f;
        graphSelectedSample = -1;
        graphFollowedSample = -1;
        accelerationGraphYReading.text = "Scroll: zoom · Right-drag: pan · R: reset";
        displayedImpactSample = -2;
        RedrawAccelerationGraph();
    }

    private void RedrawAccelerationGraph()
    {
        RedrawPositionGraph();
        lastGraphSample = lastGraphRelease = -2;
        lastGraphSecondPeak = lastGraphPreSpikeLow = -2;
        lastGraphThrowBack = -2;
        bool hasData = accelerationBySample != null && accelerationBySample.Length > 0;
        accelerationGraphPlot.enabled = hasData;
        accelerationGraphScale.text = string.Empty;
        accelerationGraphDuration.text = string.Empty;
        SetGraphMarker(accelerationGraphSelection, hasData ? graphSelectedSample : -1);
        if (!hasData)
            return;

        float viewEnd = graphViewStart + graphViewSpan;
        bool zoomed = graphViewSpan < 1f;
        var segments = new List<(Vector2 From, Vector2 To, int Channel)>();
        float low = float.PositiveInfinity;
        float high = float.NegativeInfinity;
        for (int channel = 0; channel < 4; channel++)
        {
            for (int i = 1; i < accelerationBySample.Length; i++)
            {
                var from = new Vector2(GraphTimeFraction(i - 1), GraphValue(i - 1, channel));
                var to = new Vector2(GraphTimeFraction(i), GraphValue(i, channel));
                if (to.x < graphViewStart || from.x > viewEnd)
                    continue;

                Vector2 clippedFrom = from.x < graphViewStart
                    ? Vector2.Lerp(from, to, Mathf.InverseLerp(from.x, to.x, graphViewStart))
                    : from;
                Vector2 clippedTo = to.x > viewEnd
                    ? Vector2.Lerp(from, to, Mathf.InverseLerp(from.x, to.x, viewEnd))
                    : to;
                segments.Add((clippedFrom, clippedTo, channel));
                low = Mathf.Min(low, clippedFrom.y, clippedTo.y);
                high = Mathf.Max(high, clippedFrom.y, clippedTo.y);
            }
        }

        if (!zoomed || segments.Count == 0)
        {
            float range = 0.1f;
            foreach (var sample in accelerationBySample)
            {
                range = Mathf.Max(range, Mathf.Abs(sample.Direction.x), Mathf.Abs(sample.Direction.y),
                    Mathf.Abs(sample.Direction.z), sample.Magnitude);
            }

            low = -range;
            high = range;
        }
        else
        {
            float padding = Mathf.Max((high - low) * 0.08f, 0.005f);
            low -= padding;
            high += padding;
        }

        var pixels = CreateGraphGrid();

        if (zoomed && low < 0f && high > 0f)
        {
            int zero = GraphPixel(new Vector2(graphViewStart, 0f), low, high).y;
            DrawGraphSegment(pixels, 0, zero, GraphWidth - 1, zero, new Color32(120, 96, 150, 255));
        }

        Color32[] colors =
        {
            new Color32(245, 138, 213, 255), new Color32(170, 131, 255, 255),
            new Color32(143, 158, 255, 255), new Color32(232, 204, 255, 255)
        };
        foreach (var segment in segments)
        {
            Vector2Int from = GraphPixel(segment.From, low, high);
            Vector2Int to = GraphPixel(segment.To, low, high);
            DrawGraphSegment(pixels, from.x, from.y, to.x, to.y, colors[segment.Channel]);
        }

        DrawGraphSampleDots(pixels, colors, low, high);

        accelerationGraphTexture.SetPixels32(pixels);
        accelerationGraphTexture.Apply();
        double duration = (timeline[timeline.Length - 1].Time - timeline[0].Time) / 1000.0;
        accelerationGraphScale.text = zoomed
            ? System.FormattableString.Invariant($"Y {low:0.000} to {high:0.000}")
            : System.FormattableString.Invariant($"Scale ±{high:0.00} sensor units");
        accelerationGraphDuration.text = zoomed
            ? System.FormattableString.Invariant($"{graphViewStart * duration:0.000} to {viewEnd * duration:0.000} s")
            : System.FormattableString.Invariant($"0 to {duration:0.000} s recorded");
    }

    private void RedrawPositionGraph()
    {
        positionGraphPlot.enabled = timeline.Length > 0;
        SetGraphMarker(positionGraphSelection, graphSelectedSample);
        if (!positionGraphPlot.enabled)
        {
            positionGraphRange.text = "";
            return;
        }

        float viewEnd = graphViewStart + graphViewSpan;
        float low = float.PositiveInfinity;
        float high = float.NegativeInfinity;
        var segments = new List<(Vector2 From, Vector2 To)>();
        for (int i = 0; i < timeline.Length; i++)
        {
            var to = new Vector2(GraphTimeFraction(i), timeline[i].Value.y);
            var from = i == 0 ? to : new Vector2(GraphTimeFraction(i - 1), timeline[i - 1].Value.y);
            if (!float.IsFinite(from.y) || !float.IsFinite(to.y) || to.x < graphViewStart || from.x > viewEnd)
                continue;

            Vector2 clippedFrom = from.x < graphViewStart
                ? Vector2.Lerp(from, to, Mathf.InverseLerp(from.x, to.x, graphViewStart)) : from;
            Vector2 clippedTo = to.x > viewEnd
                ? Vector2.Lerp(from, to, Mathf.InverseLerp(from.x, to.x, viewEnd)) : to;
            segments.Add((clippedFrom, clippedTo));
            low = Mathf.Min(low, clippedFrom.y, clippedTo.y);
            high = Mathf.Max(high, clippedFrom.y, clippedTo.y);
        }

        var pixels = CreateGraphGrid();
        if (segments.Count > 0)
        {
            float padding = Mathf.Max((high - low) * 0.08f, 0.01f);
            low -= padding;
            high += padding;
            var trace = new Color32(232, 204, 255, 255);
            foreach (var segment in segments)
            {
                Vector2Int from = GraphPixel(segment.From, low, high);
                Vector2Int to = GraphPixel(segment.To, low, high);
                DrawGraphSegment(pixels, from.x, from.y, to.x, to.y, trace);
            }
        }

        positionGraphTexture.SetPixels32(pixels);
        positionGraphTexture.Apply();
        double duration = (timeline[timeline.Length - 1].Time - timeline[0].Time) / 1000.0;
        positionGraphRange.text = segments.Count == 0 ? "No Y samples in view" :
            System.FormattableString.Invariant($"Y {low:0.00} to {high:0.00} m   ·   {graphViewStart * duration:0.000} to {viewEnd * duration:0.000} s");
    }

    private static Color32[] CreateGraphGrid()
    {
        var pixels = new Color32[GraphWidth * GraphHeight];
        Color32 surface = new Color32(15, 9, 23, 255);
        Color32 grid = new Color32(54, 35, 77, 255);
        for (int y = 0; y < GraphHeight; y++)
        {
            for (int x = 0; x < GraphWidth; x++)
            {
                bool isGrid = y == GraphHeight / 4 || y == GraphHeight / 2 || y == GraphHeight * 3 / 4 ||
                    x % (GraphWidth / 4) == 0;
                pixels[y * GraphWidth + x] = isGrid ? grid : surface;
            }
        }
        return pixels;
    }

    private float GraphValue(int index, int channel)
    {
        var sample = accelerationBySample[index];
        return channel == 3 ? sample.Magnitude : sample.Direction[channel];
    }

    private Vector2Int GraphPixel(Vector2 point, float low, float high)
    {
        float x = Mathf.Clamp01((point.x - graphViewStart) / graphViewSpan);
        float y = Mathf.InverseLerp(low, high, point.y);
        return new Vector2Int(Mathf.RoundToInt(x * (GraphWidth - 1)), Mathf.RoundToInt(y * (GraphHeight - 1)));
    }

    private void DrawGraphSampleDots(Color32[] pixels, Color32[] colors, float low, float high)
    {
        float viewEnd = graphViewStart + graphViewSpan;
        var visible = new List<int>();
        for (int i = 0; i < accelerationBySample.Length; i++)
        {
            float time = GraphTimeFraction(i);
            if (time >= graphViewStart && time <= viewEnd)
                visible.Add(i);
        }

        if (visible.Count > 60)
            return;

        foreach (int i in visible)
        {
            for (int channel = 0; channel < colors.Length; channel++)
            {
                Vector2Int centre = GraphPixel(new Vector2(GraphTimeFraction(i), GraphValue(i, channel)), low, high);
                for (int y = Mathf.Max(0, centre.y - 2); y <= Mathf.Min(GraphHeight - 1, centre.y + 2); y++)
                {
                    for (int x = Mathf.Max(0, centre.x - 2); x <= Mathf.Min(GraphWidth - 1, centre.x + 2); x++)
                        pixels[y * GraphWidth + x] = colors[channel];
                }
            }
        }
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

    private void UpdateAccelerationGraphMarkers()
    {
        if (Keyboard.current?.rKey.wasPressedThisFrame == true)
            SetGraphView(0f, 1f);

        bool hasData = accelerationGraphPlot.enabled;
        int sample = visibleCount - 1;
        int release = hasData ? releaseSampleIndex : -1;

        if (sample != graphFollowedSample)
        {
            graphFollowedSample = sample;
            if (sample >= 0)
            {
                float time = GraphTimeFraction(sample);
                if (time < graphViewStart || time > graphViewStart + graphViewSpan)
                    SetGraphView(time - graphViewSpan * 0.1f, graphViewSpan);
            }
        }

        if (sample != lastGraphSample)
        {
            SetGraphMarker(accelerationGraphCursor, hasData ? sample : -1);
            SetGraphMarker(positionGraphCursor, sample);
            positionGraphReading.text = sample < 0 ? (timeline.Length == 0 ? "No position data" : "Ready") :
                System.FormattableString.Invariant($"Y {timeline[sample].Value.y:0.000} m");
            accelerationGraphStatus.text = !hasData ? "No aligned data" : sample < 0 ? "Ready" :
                System.FormattableString.Invariant($"At {(timeline[sample].Time - timeline[0].Time) / 1000.0:0.000} s");
            lastGraphSample = sample;
        }

        if (release != lastGraphRelease)
        {
            SetGraphMarker(accelerationGraphRelease, release);
            SetGraphMarker(positionGraphRelease, release);
            lastGraphRelease = release;
        }

        int secondPeak = hasData ? secondMagnitudeSpikeIndex : -1;
        if (secondPeak != lastGraphSecondPeak)
        {
            SetGraphMarker(accelerationGraphSecondPeak, secondPeak);
            SetGraphMarker(positionGraphSecondPeak, secondPeak);
            lastGraphSecondPeak = secondPeak;
        }

        int preSpikeLow = hasData ? preSpikeLowIndex : -1;
        if (preSpikeLow != lastGraphPreSpikeLow)
        {
            SetGraphMarker(accelerationGraphPreSpikeLow, preSpikeLow);
            SetGraphMarker(positionGraphPreSpikeLow, preSpikeLow);
            lastGraphPreSpikeLow = preSpikeLow;
        }

        int throwBack = hasData ? throwBackSampleIndex : -1;
        if (throwBack != lastGraphThrowBack)
        {
            SetGraphMarker(accelerationGraphThrowBack, throwBack);
            SetGraphMarker(positionGraphThrowBack, throwBack);
            lastGraphThrowBack = throwBack;
        }
    }

    private void SetGraphMarker(RectTransform marker, int index)
    {
        float x = index >= 0 ? (GraphTimeFraction(index) - graphViewStart) / graphViewSpan : -1f;
        bool inView = index >= 0 && x >= -0.001f && x <= 1.001f;
        marker.gameObject.SetActive(inView);
        if (!inView)
            return;

        marker.anchorMin = new Vector2(x, 0f);
        marker.anchorMax = new Vector2(x, 1f);
        marker.anchoredPosition = Vector2.zero;
    }
}