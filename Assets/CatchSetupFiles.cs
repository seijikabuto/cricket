using System;
using System.Collections.Generic;
using System.IO;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

internal static class CatchSetupFiles
{
    internal static bool IsCsv(string path)
    {
        return Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsVideo(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return extension == ".mp4" || extension == ".mov" || extension == ".m4v" ||
            extension == ".webm" || extension == ".avi" || extension == ".mpg" || extension == ".mpeg";
    }

    internal static string[] Browse(bool video)
    {
#if UNITY_EDITOR
        string path = UnityEditor.EditorUtility.OpenFilePanelWithFilters(video ? "Add a video" : "Open CSV", "",
            video ? new[] { "Video files", "mp4,mov,m4v,webm,avi,mpg,mpeg" } : new[] { "CSV files", "csv" });
        return string.IsNullOrEmpty(path) ? Array.Empty<string>() : new[] { path };
#elif UNITY_STANDALONE_WIN
        return BrowseWindows(video);
#else
        return Array.Empty<string>();
#endif
    }

    internal static void EnableDrops()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (dropWindow != IntPtr.Zero)
            return;

        IntPtr window = GetActiveWindow();
        if (window != IntPtr.Zero && SetWindowSubclass(window, DropCallback, new UIntPtr(1), UIntPtr.Zero))
        {
            dropWindow = window;
            DragAcceptFiles(dropWindow, true);
        }
#endif
    }

    internal static void DisableDrops()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (dropWindow == IntPtr.Zero)
            return;

        DragAcceptFiles(dropWindow, false);
        RemoveWindowSubclass(dropWindow, DropCallback, new UIntPtr(1));
        dropWindow = IntPtr.Zero;
        DroppedFiles.Clear();
#endif
    }

    internal static IEnumerable<string[]> TakeDrops()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        while (DroppedFiles.Count > 0)
            yield return DroppedFiles.Dequeue();
#endif
        yield break;
    }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    private const uint DropFilesMessage = 0x0233;
    private const uint DestroyWindowMessage = 0x0082;
    private static readonly Queue<string[]> DroppedFiles = new Queue<string[]>();
    private static readonly WindowSubclass DropCallback = OnWindowMessage;
    private static IntPtr dropWindow;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr WindowSubclass(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
        UIntPtr id, UIntPtr data);

    [AOT.MonoPInvokeCallback(typeof(WindowSubclass))]
    private static IntPtr OnWindowMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
        UIntPtr id, UIntPtr data)
    {
        if (message == DropFilesMessage)
        {
            try
            {
                uint count = DragQueryFile(wParam, uint.MaxValue, null, 0);
                var paths = new string[count];
                for (uint i = 0; i < count; i++)
                {
                    uint length = DragQueryFile(wParam, i, null, 0);
                    var path = new System.Text.StringBuilder((int)length + 1);
                    DragQueryFile(wParam, i, path, (uint)path.Capacity);
                    paths[i] = path.ToString();
                }
                DroppedFiles.Enqueue(paths);
            }
            finally
            {
                DragFinish(wParam);
            }
            return IntPtr.Zero;
        }

        if (message == DestroyWindowMessage)
        {
            RemoveWindowSubclass(window, DropCallback, id);
            if (dropWindow == window)
                dropWindow = IntPtr.Zero;
        }

        return DefSubclassProc(window, message, wParam, lParam);
    }

    private static string[] BrowseWindows(bool video)
    {
        const int capacity = 32768;
        IntPtr buffer = Marshal.AllocHGlobal(capacity * sizeof(char));
        try
        {
            Marshal.Copy(new byte[capacity * sizeof(char)], 0, buffer, capacity * sizeof(char));
            var dialog = new OpenFileName
            {
                size = Marshal.SizeOf<OpenFileName>(),
                owner = GetActiveWindow(),
                filter = video
                    ? "Video files\0*.mp4;*.mov;*.m4v;*.webm;*.avi;*.mpg;*.mpeg\0\0"
                    : "CSV files\0*.csv\0\0",
                filterIndex = 1,
                file = buffer,
                maxFile = capacity,
                title = video ? "Add videos" : "Open CSV",
                flags = 0x00080000 | 0x00001000 | 0x00000800 | 0x00000008 | (video ? 0x00000200 : 0u)
            };
            if (!GetOpenFileName(ref dialog))
                return Array.Empty<string>();

            var paths = new List<string>();
            int offset = 0;
            while (offset < capacity)
            {
                string part = Marshal.PtrToStringUni(IntPtr.Add(buffer, offset * sizeof(char)));
                if (string.IsNullOrEmpty(part))
                    break;
                paths.Add(part);
                offset += part.Length + 1;
                if (!video)
                    break;
            }

            if (paths.Count <= 1)
                return paths.ToArray();

            string folder = paths[0];
            paths.RemoveAt(0);
            return paths.ConvertAll(name => Path.Combine(folder, name)).ToArray();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int size;
        public IntPtr owner;
        public IntPtr instance;
        public string filter;
        public IntPtr customFilter;
        public int maxCustomFilter;
        public int filterIndex;
        public IntPtr file;
        public int maxFile;
        public IntPtr fileTitle;
        public int maxFileTitle;
        public string initialDirectory;
        public string title;
        public uint flags;
        public ushort fileOffset;
        public ushort extensionOffset;
        public string defaultExtension;
        public IntPtr customData;
        public IntPtr hook;
        public IntPtr templateName;
        public IntPtr reserved;
        public int reservedValue;
        public int extendedFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();
    [DllImport("comdlg32.dll", EntryPoint = "GetOpenFileNameW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOpenFileName(ref OpenFileName dialog);
    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr window, WindowSubclass callback, UIntPtr id, UIntPtr data);
    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(IntPtr window, WindowSubclass callback, UIntPtr id);
    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool accept);
    [DllImport("shell32.dll", EntryPoint = "DragQueryFileW", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr drop, uint index, System.Text.StringBuilder path, uint capacity);
    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr drop);
#endif
}

