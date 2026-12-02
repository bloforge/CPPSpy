using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace CppSpy.App.Services;

internal static class OldCopies
{
    private const string ProductName = "CppSpy";
    private const string OriginalFileName = "CppSpy.dll";
    private const uint FileOperationDelete = 3;
    private const ushort AllowUndo = 0x40, NoConfirmation = 0x10, Silent = 0x4, NoErrorUi = 0x400;

    public static IReadOnlyList<OldCopy> Find()
    {
        if (Environment.ProcessPath is not { } current || Path.GetDirectoryName(current) is not { } folder) return Array.Empty<OldCopy>();
        if (!Version.TryParse(UpdateChecker.LocalVersion, out var running)) return Array.Empty<OldCopy>();
        var found = new List<OldCopy>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*.exe"))
            {
                if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase)) continue;
                var info = FileVersionInfo.GetVersionInfo(path);
                if (!string.Equals(info.ProductName, ProductName, StringComparison.Ordinal)) continue;
                if (!string.Equals(info.OriginalFilename, OriginalFileName, StringComparison.OrdinalIgnoreCase)) continue;
                string version = (info.ProductVersion ?? "").Split('+')[0];
                if (!Version.TryParse(version, out var parsed) || parsed >= running) continue;
                found.Add(new OldCopy(path, version, new FileInfo(path).Length));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return found;
    }

    public static Task<IReadOnlyList<OldCopy>> DeleteAllAsync() => Task.Run(() =>
    {
        var deleted = new List<OldCopy>();
        foreach (var copy in Find())
        {
            try
            {
                File.Delete(copy.Path);
                deleted.Add(copy);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
        return (IReadOnlyList<OldCopy>)deleted;
    });

    public static int Recycle(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return 0;
        var operation = new FileOperation
        {
            Function = FileOperationDelete,
            From = string.Join('\0', paths) + "\0\0",
            Flags = (ushort)(AllowUndo | NoConfirmation | Silent | NoErrorUi),
        };
        SHFileOperation(ref operation);
        return paths.Count(path => !File.Exists(path));
    }

    public static void CleanExtractionCacheInBackground() => _ = Task.Run(CleanExtractionCache);

    private static void CleanExtractionCache()
    {
        string root = Path.Combine(Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR") is { Length: > 0 } custom ? custom : Path.Combine(Path.GetTempPath(), ".net"), ProductName);
        if (!Directory.Exists(root) || OwnExtractionFolder(root) is not { } own) return;
        string[] folders;
        try { folders = Directory.GetDirectories(root); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return; }

        foreach (var folder in folders)
        {
            if (string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), own, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                if (AnyFileInUse(folder)) continue;
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string? OwnExtractionFolder(string root)
    {
        string prefix = Path.GetFullPath(root).TrimEnd('\\') + "\\";
        using var process = Process.GetCurrentProcess();
        foreach (ProcessModule module in process.Modules)
        {
            string path = module.FileName;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            string relative = path[prefix.Length..];
            int slash = relative.IndexOf('\\');
            if (slash > 0) return prefix + relative[..slash];
        }
        return null;
    }

    private static bool AnyFileInUse(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }
        return false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public IntPtr Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool AnyOperationsAborted;
        public IntPtr NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref FileOperation operation);
}
