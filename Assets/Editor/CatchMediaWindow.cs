using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Video;

public sealed class CatchMediaWindow : EditorWindow
{
    private const string ImportFolder = "Assets/Catch Imports";
    private static readonly Regex CatchFilename = new Regex(
        @"^(?:catch[\s_-]*)?(\d+)(?:[\s_.-].*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [SerializeField] private CatchPath target;
    [SerializeField] private TextAsset positions;
    [SerializeField] private TextAsset acceleration;
    [SerializeField] private List<VideoClip> incomingVideos = new List<VideoClip>();
    [SerializeField] private List<VideoClip> linkedVideos = new List<VideoClip>();
    [SerializeField] private List<int> catchIds = new List<int>();
    private Vector2 scroll;
    private string validation;
    private string feedback;

    [MenuItem("Window/Cricket/Catch Data and Videos")]
    private static void Open()
    {
        GetWindow<CatchMediaWindow>("Catch Data and Videos").minSize = new Vector2(420f, 460f);
    }

    private void OnEnable()
    {
        if (target == null)
        {
            var selected = Selection.activeGameObject;
            LoadTarget(selected != null && selected.TryGetComponent<CatchPath>(out var selectedPath)
                ? selectedPath
                : FindAnyObjectByType<CatchPath>());
        }
        else
        {
            ValidateCsvs();
        }
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Catch Data and Videos", EditorStyles.boldLabel);
        var sceneTarget = (CatchPath)EditorGUILayout.ObjectField("Playback object", target, typeof(CatchPath), true);
        if (sceneTarget != target)
            LoadTarget(sceneTarget);

        using (new EditorGUI.DisabledScope(target == null || EditorUtility.IsPersistent(target) ||
            EditorApplication.isPlayingOrWillChangePlaymode))
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.Space();
            DrawCsvField("Position CSV", false);
            DrawCsvField("Acceleration CSV (optional)", true);
            EditorGUILayout.Space();
            DrawVideoDrop();
            if (incomingVideos.Count > 0)
            {
                using (new EditorGUI.DisabledScope(catchIds.Count == 0))
                {
                    if (GUILayout.Button("Match unmatched catches by filename"))
                        MatchVideos();
                }

                EditorGUILayout.LabelField("Video pool", EditorStyles.boldLabel);
                EditorGUILayout.LabelField(string.Join(", ", incomingVideos.Where(video => video != null)
                    .Select(video => video.name)), EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("Clear video pool"))
                    incomingVideos.Clear();
            }

            EditorGUILayout.Space();
            int linked = linkedVideos.Count(video => video != null);
            EditorGUILayout.LabelField($"Catch links · {linked} of {catchIds.Count} linked", EditorStyles.boldLabel);
            if (incomingVideos.Count > 0)
                EditorGUILayout.LabelField("Choose a video from the pool or drop one on its catch row.",
                    EditorStyles.wordWrappedMiniLabel);

            for (int i = 0; i < catchIds.Count; i++)
                DrawCatchRow(i);

            EditorGUILayout.EndScrollView();
            if (!string.IsNullOrEmpty(validation))
                EditorGUILayout.HelpBox(validation, MessageType.Warning);
            if (!string.IsNullOrEmpty(feedback))
                EditorGUILayout.HelpBox(feedback, MessageType.Info);

            using (new EditorGUI.DisabledScope(catchIds.Count == 0 || !string.IsNullOrEmpty(validation)))
            {
                if (GUILayout.Button("Apply to Scene", GUILayout.Height(30)))
                    ApplyToScene();
            }
        }

        if (target == null || EditorUtility.IsPersistent(target))
            EditorGUILayout.HelpBox("Open the playback scene and select its CatchPath object.", MessageType.Info);
        else if (EditorApplication.isPlayingOrWillChangePlaymode)
            EditorGUILayout.HelpBox("Exit Play Mode to edit catch links.", MessageType.Info);
    }

    private void LoadTarget(CatchPath sceneTarget)
    {
        target = sceneTarget;
        incomingVideos.Clear();
        catchIds.Clear();
        linkedVideos.Clear();
        feedback = null;
        positions = target != null ? target.samples : null;
        acceleration = target != null ? target.accelerationSamples : null;
        ValidateCsvs();
    }

    private void DrawCsvField(string label, bool isAcceleration)
    {
        EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
        TextAsset current = isAcceleration ? acceleration : positions;
        var selected = (TextAsset)EditorGUILayout.ObjectField(current, typeof(TextAsset), false);
        if (selected != current)
            SetCsv(selected, isAcceleration);

        string[] dropped = DropFiles("Drop a CSV here from Explorer or the Project window", IsCsv);
        if (dropped.Length == 0)
            return;

        if (dropped.Length != 1)
        {
            feedback = "Drop one CSV in each CSV box.";
            return;
        }

        var asset = ImportAsset<TextAsset>(dropped[0]);
        if (asset != null)
            SetCsv(asset, isAcceleration);
    }

    private void SetCsv(TextAsset asset, bool isAcceleration)
    {
        if (isAcceleration)
            acceleration = asset;
        else
            positions = asset;
        feedback = null;
        ValidateCsvs();
        if (!isAcceleration && catchIds.Count > 0 && incomingVideos.Count > 0)
            MatchVideos();
    }

    private void ValidateCsvs()
    {
        var previous = new Dictionary<int, VideoClip>();
        for (int i = 0; i < catchIds.Count && i < linkedVideos.Count; i++)
            previous[catchIds[i]] = linkedVideos[i];

        catchIds.Clear();
        linkedVideos.Clear();
        if (!TryReadCsv(positions, false, out var positionTimes, out validation))
            return;

        var savedLinks = new Dictionary<int, VideoClip>();
        if (target != null)
        {
            var property = new SerializedObject(target).FindProperty("catchVideos");
            for (int i = 0; i < property.arraySize; i++)
            {
                var link = property.GetArrayElementAtIndex(i);
                savedLinks[link.FindPropertyRelative("catchId").intValue] =
                    link.FindPropertyRelative("video").objectReferenceValue as VideoClip;
            }
        }

        foreach (int id in positionTimes.Keys.OrderBy(id => id))
        {
            catchIds.Add(id);
            if (previous.TryGetValue(id, out var clip) || savedLinks.TryGetValue(id, out clip))
                linkedVideos.Add(clip);
            else
                linkedVideos.Add(AssetDatabase.LoadAssetAtPath<VideoClip>(
                    $"Assets/Videos Catches/catch_{id:00}_iphone15.mp4"));
        }

        if (acceleration == null || !TryReadCsv(acceleration, true, out var accelerationTimes, out validation))
            return;

        foreach (var entry in positionTimes)
        {
            if (!accelerationTimes.TryGetValue(entry.Key, out var times) || !entry.Value.SequenceEqual(times))
            {
                validation = $"Catch {entry.Key} has different position and acceleration timestamps. " +
                    "Choose its matching acceleration CSV or clear the optional field.";
                return;
            }
        }
    }

    private static bool TryReadCsv(TextAsset asset, bool isAcceleration,
        out Dictionary<int, List<double>> times, out string error)
    {
        times = new Dictionary<int, List<double>>();
        error = null;
        if (asset == null)
        {
            error = "Add a position CSV to list its catches.";
            return false;
        }

        int rowNumber = 0;
        foreach (string line in asset.text.Split('\n'))
        {
            rowNumber++;
            string row = line.Trim().TrimStart('\uFEFF');
            if (row.Length == 0)
                continue;

            string[] fields = row.Split(',');
            if (rowNumber == 1 && string.Equals(fields[0], "catch", StringComparison.OrdinalIgnoreCase))
            {
                string xColumn = isAcceleration ? "ax" : "x";
                if (fields.Length >= 5 && fields[2].Trim().Equals(xColumn, StringComparison.OrdinalIgnoreCase))
                    continue;
                error = $"{asset.name} has an unexpected CSV header. Expected {xColumn} in column 3.";
                return false;
            }

            if ((fields.Length != 5 && !(isAcceleration && fields.Length == 6)) ||
                !int.TryParse(fields[0], out int id) ||
                !double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double time) ||
                !double.IsFinite(time) || !fields.Skip(2).All(IsFiniteNumber))
            {
                error = $"{asset.name}, row {rowNumber} is invalid. Expected catch ID, timestamp, and numeric XYZ values.";
                return false;
            }

            if (!times.TryGetValue(id, out var catchTimes))
                times.Add(id, catchTimes = new List<double>());
            catchTimes.Add(time);
        }

        if (times.Count == 0)
        {
            error = $"{asset.name} contains no catch samples.";
            return false;
        }

        foreach (var catchTimes in times.Values)
            catchTimes.Sort();

        return true;
    }

    private static bool IsFiniteNumber(string value)
    {
        return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
            && float.IsFinite(number);
    }

    private void DrawVideoDrop()
    {
        EditorGUILayout.LabelField("Videos", EditorStyles.boldLabel);
        string[] dropped = DropFiles("Drop one or more videos here (e.g. catch_32_iphone15.mp4)", IsVideo);
        if (dropped.Length == 0)
            return;

        feedback = null;
        foreach (string path in dropped)
        {
            var clip = ImportAsset<VideoClip>(path);
            if (clip != null && !incomingVideos.Contains(clip))
                incomingVideos.Add(clip);
        }

        if (catchIds.Count > 0 && string.IsNullOrEmpty(feedback))
            MatchVideos();
    }

    private void MatchVideos()
    {
        int matched = 0;
        for (int i = 0; i < catchIds.Count; i++)
        {
            if (linkedVideos[i] != null)
                continue;

            var candidates = incomingVideos.Where(video => video != null &&
                TryGetFilenameCatchId(video.name, out int id) && id == catchIds[i]).ToArray();
            if (candidates.Length == 1)
            {
                linkedVideos[i] = candidates[0];
                matched++;
            }
        }

        feedback = $"Matched {matched} by filename. Use the catch rows for missing or ambiguous matches.";
    }

    private static bool TryGetFilenameCatchId(string filename, out int id)
    {
        var match = CatchFilename.Match(filename);
        id = 0;
        return match.Success && int.TryParse(match.Groups[1].Value, out id);
    }

    private void DrawCatchRow(int index)
    {
        Rect rect = EditorGUILayout.GetControlRect();
        if (rect.Contains(Event.current.mousePosition))
        {
            string[] dropped = HandleDrop(rect, IsVideo);
            if (dropped.Length == 1)
            {
                var clip = ImportAsset<VideoClip>(dropped[0]);
                if (clip != null)
                    linkedVideos[index] = clip;
            }
            else if (dropped.Length > 1)
            {
                feedback = "Drop one video on a catch row.";
            }
        }

        var label = new Rect(rect.x, rect.y, 84f, rect.height);
        EditorGUI.LabelField(label, $"Catch {catchIds[index]}");
        var field = new Rect(label.xMax, rect.y, Mathf.Max(0f, rect.width - 145f), rect.height);
        linkedVideos[index] = (VideoClip)EditorGUI.ObjectField(field, linkedVideos[index], typeof(VideoClip), false);
        if (GUI.Button(new Rect(field.xMax + 4f, rect.y, 57f, rect.height), "Choose"))
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("No video"), linkedVideos[index] == null, () => SelectVideo(index, null));
            foreach (var video in incomingVideos.Where(video => video != null))
            {
                var clip = video;
                menu.AddItem(new GUIContent(clip.name.Replace('/', '∕')), linkedVideos[index] == clip,
                    () => SelectVideo(index, clip));
            }

            menu.DropDown(rect);
        }
    }

    private void SelectVideo(int index, VideoClip clip)
    {
        linkedVideos[index] = clip;
        Repaint();
    }

    private void ApplyToScene()
    {
        var serialized = new SerializedObject(target);
        serialized.FindProperty(nameof(CatchPath.samples)).objectReferenceValue = positions;
        serialized.FindProperty(nameof(CatchPath.accelerationSamples)).objectReferenceValue = acceleration;
        var links = serialized.FindProperty("catchVideos");
        links.arraySize = catchIds.Count;
        for (int i = 0; i < catchIds.Count; i++)
        {
            var link = links.GetArrayElementAtIndex(i);
            link.FindPropertyRelative("catchId").intValue = catchIds[i];
            link.FindPropertyRelative("video").objectReferenceValue = linkedVideos[i];
        }

        serialized.ApplyModifiedProperties();
        EditorSceneManager.MarkSceneDirty(target.gameObject.scene);
        feedback = "Applied to the playback object. Save the scene to keep these links.";
    }

    private static string[] DropFiles(string label, Func<string, bool> accepts)
    {
        Rect rect = GUILayoutUtility.GetRect(0f, 42f, GUILayout.ExpandWidth(true));
        GUI.Box(rect, label, EditorStyles.helpBox);
        return HandleDrop(rect, accepts);
    }

    private static string[] HandleDrop(Rect rect, Func<string, bool> accepts)
    {
        var current = Event.current;
        if ((current.type != EventType.DragUpdated && current.type != EventType.DragPerform) ||
            !rect.Contains(current.mousePosition))
            return Array.Empty<string>();

        string[] paths = DragAndDrop.paths.Concat(DragAndDrop.objectReferences.Select(asset => AssetDatabase.GetAssetPath(asset)))
            .Where(path => !string.IsNullOrEmpty(path) && accepts(path))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        DragAndDrop.visualMode = paths.Length > 0 ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
        bool perform = current.type == EventType.DragPerform && paths.Length > 0;
        if (perform)
            DragAndDrop.AcceptDrag();
        current.Use();
        return perform ? paths : Array.Empty<string>();
    }

    private static bool IsCsv(string path) => Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase);

    private static bool IsVideo(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return extension == ".mp4" || extension == ".mov" || extension == ".m4v" ||
            extension == ".webm" || extension == ".avi" || extension == ".mpg" || extension == ".mpeg";
    }

    private T ImportAsset<T>(string path) where T : UnityEngine.Object
    {
        try
        {
            string assetPath = path.Replace('\\', '/');
            string absolutePath = Path.GetFullPath(path).Replace('\\', '/');
            string assetsPath = Application.dataPath.Replace('\\', '/') + "/";
            if (absolutePath.StartsWith(assetsPath, StringComparison.OrdinalIgnoreCase))
                assetPath = "Assets/" + absolutePath.Substring(assetsPath.Length);

            var existing = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (existing != null)
                return existing;

            if (!File.Exists(absolutePath))
                throw new IOException("The dropped file could not be found.");

            if (!assetPath.StartsWith("Assets/", StringComparison.Ordinal))
            {
                if (!AssetDatabase.IsValidFolder(ImportFolder))
                    AssetDatabase.CreateFolder("Assets", "Catch Imports");

                assetPath = AssetDatabase.GenerateUniqueAssetPath($"{ImportFolder}/{Path.GetFileName(path)}");
                File.Copy(absolutePath, assetPath);
            }

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var imported = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (imported == null)
                throw new IOException("Unity did not recognize the imported file.");

            return imported;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
            error is ArgumentException)
        {
            feedback = $"Could not import {Path.GetFileName(path)}. {error.Message}";
            return null;
        }
    }
}

