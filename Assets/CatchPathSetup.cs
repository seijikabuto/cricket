using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

public partial class CatchPath
{
    [Serializable]
    private sealed class LocalCatchSetup
    {
        public string positionsPath;
        public string accelerationPath;
        public bool accelerationOverridden;
        public List<LocalVideoLink> videos = new List<LocalVideoLink>();
    }

    [Serializable]
    private struct LocalVideoLink
    {
        public int catchId;
        public string path;
    }

    private static readonly Regex SetupVideoName = new Regex(
        @"^(?:catch[\s_-]*)?(\d+)(?:[\s_.-].*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly Dictionary<int, string> setupVideoPaths = new Dictionary<int, string>();
    private readonly List<string> setupVideoPool = new List<string>();
    private LocalCatchSetup localSetup = new LocalCatchSetup();
    private TextAsset setupPositions;
    private TextAsset setupAcceleration;
    private TextAsset importedPositions;
    private TextAsset importedAcceleration;
    private GameObject playbackCanvas;
    private bool setupOpen;
    private Vector2 setupScroll;
    private Vector2 setupVideoScroll;
    private int[] setupCatchIds = Array.Empty<int>();
    private int? setupLinkTarget;
    private string setupError;
    private string setupFeedback;
    private string SetupPreferenceKey => "Cricket.CatchSetup." + gameObject.scene.path;

    private void InitializeCatchSetup(GameObject canvas)
    {
        playbackCanvas = canvas;
        setupPositions = samples;
        setupAcceleration = accelerationSamples;

        string saved = PlayerPrefs.GetString(SetupPreferenceKey);
        if (!string.IsNullOrEmpty(saved))
        {
            try
            {
                var stored = JsonUtility.FromJson<LocalCatchSetup>(saved);
                if (stored != null)
                {
                    if (!string.IsNullOrEmpty(stored.positionsPath))
                        LoadSetupCsv(stored.positionsPath, false);
                    if (stored.accelerationOverridden)
                    {
                        if (string.IsNullOrEmpty(stored.accelerationPath))
                            ClearSetupAcceleration();
                        else
                            LoadSetupCsv(stored.accelerationPath, true);
                    }

                    foreach (var link in stored.videos ?? new List<LocalVideoLink>())
                    {
                        setupVideoPaths[link.catchId] = link.path;
                        if (!string.IsNullOrEmpty(link.path) && !setupVideoPool.Contains(link.path))
                            setupVideoPool.Add(link.path);
                    }
                }
            }
            catch (ArgumentException)
            {
                setupFeedback = "Saved setup could not be read. Choose the files again.";
            }
        }

        ValidateSetup();
        OpenCatchSetup();
    }

    private void OpenCatchSetup()
    {
        setupOpen = true;
        isPlaying = false;
        catchVideoPlayer.Pause();
        playbackCanvas.SetActive(false);
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        CatchSetupFiles.EnableDrops();
    }

    private void DisposeCatchSetup()
    {
        CatchSetupFiles.DisableDrops();
        Destroy(importedPositions);
        Destroy(importedAcceleration);
    }

    private void BeginCatchPlayback()
    {
        localSetup.videos = setupVideoPaths.Select(pair =>
            new LocalVideoLink { catchId = pair.Key, path = pair.Value }).ToList();
        PlayerPrefs.SetString(SetupPreferenceKey, JsonUtility.ToJson(localSetup));
        PlayerPrefs.Save();

        samples = setupPositions;
        accelerationSamples = setupAcceleration;
        setupOpen = false;
        CatchSetupFiles.DisableDrops();
        playbackCanvas.SetActive(true);
        RefreshCatchIds();
        RefreshPath();
    }

    private void OnGUI()
    {
        if (!setupOpen)
        {
            if (playbackCanvas != null && GUI.Button(new Rect(Screen.width - 146f, 8f, 138f, 30f), "Catch setup"))
                OpenCatchSetup();
            return;
        }

        const float logicalWidth = 1120f;
        const float logicalHeight = 700f;
        float scale = Mathf.Min(Screen.width / logicalWidth, Screen.height / logicalHeight);
        Matrix4x4 previous = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(
            new Vector3((Screen.width - logicalWidth * scale) * 0.5f,
                (Screen.height - logicalHeight * scale) * 0.5f, 0f),
            Quaternion.identity, new Vector3(scale, scale, 1f));

        var area = new Rect(0f, 0f, logicalWidth, logicalHeight);
        Color previousColor = GUI.color;
        GUI.color = new Color(0.09f, 0.07f, 0.13f);
        GUI.DrawTexture(area, Texture2D.whiteTexture);
        GUI.color = previousColor;

        GUILayout.BeginArea(new Rect(24f, 16f, logicalWidth - 48f, logicalHeight - 32f));
        GUILayout.Label("<size=29><b>Catch data and videos</b></size>", new GUIStyle(GUI.skin.label) { richText = true });
        GUILayout.Label("Add your recordings, check the video beside each catch, then open playback.");
        GUILayout.Space(12f);
        DrawSetupCsv("Position CSV", setupPositions, false);
        DrawSetupCsv("Acceleration CSV (optional)", setupAcceleration, true);
        GUILayout.Space(8f);
        Rect videoDrop = GUILayoutUtility.GetRect(0f, 44f, GUILayout.ExpandWidth(true));
        GUI.Box(videoDrop, "Drop videos here · Filenames like catch_32_iphone15.mp4 match Catch 32");
        HandleEditorSetupDrop(videoDrop, null);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Add videos…", GUILayout.Width(125f)))
            AddSetupVideos(CatchSetupFiles.Browse(true));
        if (GUILayout.Button("Match by filename", GUILayout.Width(145f)))
            MatchSetupVideos();
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();

        GUILayout.Space(10f);
        GUILayout.BeginHorizontal();
        DrawSetupCatchRows();
        DrawSetupVideoPool();
        GUILayout.EndHorizontal();
        GUILayout.FlexibleSpace();

        if (!string.IsNullOrEmpty(setupError))
            GUILayout.Label(setupError);
        if (!string.IsNullOrEmpty(setupFeedback))
            GUILayout.Label(setupFeedback);
        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        bool enabled = GUI.enabled;
        GUI.enabled = setupCatchIds.Length > 0 && string.IsNullOrEmpty(setupError);
        if (GUILayout.Button("Open playback", GUILayout.Width(180f), GUILayout.Height(38f)))
            BeginCatchPlayback();
        GUI.enabled = enabled;
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
        GUI.matrix = previous;
    }

    private void DrawSetupCsv(string label, TextAsset asset, bool isAcceleration)
    {
        GUILayout.BeginHorizontal();
        Rect drop = GUILayoutUtility.GetRect(0f, 34f, GUILayout.ExpandWidth(true));
        GUI.Box(drop, $"{label}   ·   {(asset == null ? "Drop CSV here" : asset.name + ".csv")}");
        HandleEditorSetupDrop(drop, isAcceleration);
        if (GUILayout.Button("Browse…", GUILayout.Width(100f), GUILayout.Height(34f)))
        {
            string[] files = CatchSetupFiles.Browse(false);
            if (files.Length > 0)
                LoadSetupCsv(files[0], isAcceleration);
        }

        if (isAcceleration && GUILayout.Button("Clear", GUILayout.Width(60f), GUILayout.Height(34f)))
        {
            ClearSetupAcceleration();
            ValidateSetup();
        }

        GUILayout.EndHorizontal();
    }

    private void DrawSetupCatchRows()
    {
        GUILayout.BeginVertical(GUILayout.Width(600f));
        int linked = setupCatchIds.Count(id => !string.IsNullOrEmpty(GetSetupVideoName(id)));
        GUILayout.Label($"<b>Catch links · {linked} / {setupCatchIds.Length}</b>",
            new GUIStyle(GUI.skin.label) { richText = true });
        setupScroll = GUILayout.BeginScrollView(setupScroll, GUILayout.Height(290f));
        foreach (int id in setupCatchIds)
        {
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.Label($"Catch {id}", GUILayout.Width(72f));
            string video = GetSetupVideoName(id);
            GUILayout.Label(string.IsNullOrEmpty(video) ? "No video linked" : video, GUILayout.Width(306f));
            if (GUILayout.Button(setupLinkTarget == id ? "Selecting…" : "Link video", GUILayout.Width(92f)))
                setupLinkTarget = id;
            if (!string.IsNullOrEmpty(video) && GUILayout.Button("Clear", GUILayout.Width(50f)))
                setupVideoPaths[id] = null;
            GUILayout.EndHorizontal();
        }

        GUILayout.EndScrollView();
        GUILayout.EndVertical();
    }

    private void DrawSetupVideoPool()
    {
        GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
        GUILayout.Label(setupLinkTarget.HasValue ? $"Choose a video for Catch {setupLinkTarget}" : "Video pool");
        setupVideoScroll = GUILayout.BeginScrollView(setupVideoScroll, GUILayout.Height(290f));
        foreach (string path in setupVideoPool)
        {
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.Label(Path.GetFileName(path), GUILayout.ExpandWidth(true));
            if (setupLinkTarget.HasValue && File.Exists(path) && GUILayout.Button("Use", GUILayout.Width(50f)))
            {
                int id = setupLinkTarget.Value;
                setupVideoPaths[id] = path;
                setupLinkTarget = null;
                setupFeedback = $"Linked Catch {id} to {Path.GetFileName(path)}.";
            }
            GUILayout.EndHorizontal();
        }

        if (setupVideoPool.Count == 0)
            GUILayout.Label("Add videos to make them available for manual linking.");

        GUILayout.EndScrollView();
        GUILayout.EndVertical();
    }

    private string GetSetupVideoName(int id)
    {
        if (setupVideoPaths.TryGetValue(id, out string path))
            return !string.IsNullOrEmpty(path) && File.Exists(path) ? Path.GetFileName(path) : null;

        int link = catchVideos.FindIndex(entry => entry.catchId == id);
        if (link >= 0)
            return catchVideos[link].video != null ? catchVideos[link].video.name : null;

        string folder = Application.isEditor ? Application.dataPath : Application.streamingAssetsPath;
        string name = $"catch_{id:00}_iphone15.mp4";
        return File.Exists(Path.Combine(folder, "Videos Catches", name)) ? name : null;
    }

    private void ValidateSetup()
    {
        setupCatchIds = Array.Empty<int>();
        if (!CatchCsvImport.TryReadCsv(setupPositions, false, out var positionsByCatch, out setupError))
            return;

        setupCatchIds = positionsByCatch.Keys.OrderBy(id => id).ToArray();
        if (setupLinkTarget.HasValue && !positionsByCatch.ContainsKey(setupLinkTarget.Value))
            setupLinkTarget = null;
        if (setupAcceleration == null ||
            !CatchCsvImport.TryReadCsv(setupAcceleration, true, out var accelerationByCatch, out setupError))
            return;

        foreach (var entry in positionsByCatch)
        {
            if (!accelerationByCatch.TryGetValue(entry.Key, out var timestamps) || !entry.Value.SequenceEqual(timestamps))
            {
                setupError = $"Catch {entry.Key} has different timestamps. Add the matching acceleration CSV or clear that field.";
                return;
            }
        }
    }

    private void LoadSetupCsv(string path, bool isAcceleration)
    {
        TextAsset candidate = null;
        try
        {
            path = Path.GetFullPath(path);
            candidate = new TextAsset(File.ReadAllText(path)) { name = Path.GetFileNameWithoutExtension(path) };
            if (!CatchCsvImport.TryReadCsv(candidate, isAcceleration, out _, out string validation))
            {
                setupFeedback = validation;
                Destroy(candidate);
                return;
            }

            if (isAcceleration)
            {
                Destroy(importedAcceleration);
                setupAcceleration = importedAcceleration = candidate;
                localSetup.accelerationOverridden = true;
                localSetup.accelerationPath = path;
            }
            else
            {
                Destroy(importedPositions);
                setupPositions = importedPositions = candidate;
                localSetup.positionsPath = path;
            }

            setupFeedback = $"Loaded {Path.GetFileName(path)}.";
            ValidateSetup();
            if (!isAcceleration && setupVideoPool.Count > 0)
                MatchSetupVideos();
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
        {
            Destroy(candidate);
            setupFeedback = $"Could not read {Path.GetFileName(path)}. {error.Message}";
        }
    }

    private void ClearSetupAcceleration()
    {
        Destroy(importedAcceleration);
        importedAcceleration = null;
        setupAcceleration = null;
        localSetup.accelerationOverridden = true;
        localSetup.accelerationPath = null;
    }

    private void AddSetupVideos(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (string file in paths)
        {
            if (!CatchSetupFiles.IsVideo(file) || !File.Exists(file))
                continue;

            string path = Path.GetFullPath(file);
            if (!setupVideoPool.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                setupVideoPool.Add(path);
                added++;
            }
        }

        if (added > 0)
            MatchSetupVideos();
    }

    private void MatchSetupVideos()
    {
        int linked = 0;
        foreach (int id in setupCatchIds)
        {
            if (!string.IsNullOrEmpty(GetSetupVideoName(id)))
                continue;

            string[] matches = setupVideoPool.Where(path => File.Exists(path) && VideoMatchesCatch(path, id)).ToArray();
            if (matches.Length == 1)
            {
                setupVideoPaths[id] = matches[0];
                linked++;
            }
        }

        setupFeedback = $"Matched {linked} by filename. Use Link video to choose a file manually.";
    }

    private static bool VideoMatchesCatch(string path, int catchNumber)
    {
        Match match = SetupVideoName.Match(Path.GetFileNameWithoutExtension(path));
        return match.Success && int.TryParse(match.Groups[1].Value, out int id) && id == catchNumber;
    }

    private void ReceiveSetupFileDrops()
    {
        CatchSetupFiles.EnableDrops();
        foreach (string[] paths in CatchSetupFiles.TakeDrops())
        {
            foreach (string path in paths.Where(CatchSetupFiles.IsCsv))
            {
                try
                {
                    using var reader = File.OpenText(path);
                    string header = reader.ReadLine();
                    string[] columns = header?.Split(',');
                    bool isAcceleration = columns != null && columns.Length >= 5 &&
                        columns[2].Trim().Equals("ax", StringComparison.OrdinalIgnoreCase);
                    LoadSetupCsv(path, isAcceleration);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    setupFeedback = error.Message;
                }
            }
            AddSetupVideos(paths);
        }
    }

    private void HandleEditorSetupDrop(Rect area, bool? isAcceleration)
    {
#if UNITY_EDITOR
        Event current = Event.current;
        if ((current.type != EventType.DragUpdated && current.type != EventType.DragPerform) ||
            !area.Contains(current.mousePosition))
            return;

        string[] paths = UnityEditor.DragAndDrop.paths.Where(path => isAcceleration.HasValue
            ? CatchSetupFiles.IsCsv(path) : CatchSetupFiles.IsVideo(path)).ToArray();
        bool accepts = isAcceleration.HasValue ? paths.Length == 1 : paths.Length > 0;
        UnityEditor.DragAndDrop.visualMode = accepts
            ? UnityEditor.DragAndDropVisualMode.Copy : UnityEditor.DragAndDropVisualMode.Rejected;
        if (accepts && current.type == EventType.DragPerform)
        {
            UnityEditor.DragAndDrop.AcceptDrag();
            if (isAcceleration.HasValue)
                LoadSetupCsv(paths[0], isAcceleration.Value);
            else
                AddSetupVideos(paths);
        }
        current.Use();
#endif
    }
}

