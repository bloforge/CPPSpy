using System.IO;
using System.Windows;

namespace CppSpy.App.Services;

public static class VideoCache
{
    public static string? Extract(string packUri)
    {
        try
        {
            var info = Application.GetResourceStream(new Uri(packUri, UriKind.Absolute));
            if (info is null) return null;
            using var source = info.Stream;
            var folder = Path.Combine(Path.GetTempPath(), "CPPSpy");
            var file = Path.Combine(folder, Path.GetFileName(new Uri(packUri).LocalPath));
            if (File.Exists(file) && new FileInfo(file).Length == source.Length) return file;
            Directory.CreateDirectory(folder);
            var partial = file + "." + Environment.ProcessId + ".tmp";
            using (var target = File.Create(partial))
                source.CopyTo(target);
            File.Move(partial, file, true);
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UriFormatException)
        {
            return null;
        }
    }
}
