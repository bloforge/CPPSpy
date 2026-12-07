using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class BundleExporter
{
    public static Result<int> ExportAll(IReadOnlyList<(string Name, UnityBundle Bundle)> bundles, string folder)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var usedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int written = 0;
        foreach (var (name, bundle) in bundles)
        {
            string bundleFolder = Path.Combine(root, ModuleFileName.Pick(name, usedFolders));
            try
            {
                Directory.CreateDirectory(bundleFolder);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Result<int>.Fail($"cannot create {Path.GetFileName(bundleFolder)}: {exception.Message}");
            }

            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < bundle.Entries.Count; index++)
            {
                var read = bundle.Read(index);
                if (!read.IsOk) return Result<int>.Fail(read.Error!);
                string fileName = ModuleFileName.Pick(bundle.Entries[index].Name, usedNames);
                string target = Path.GetFullPath(Path.Combine(bundleFolder, fileName));
                if (!string.Equals(Path.GetDirectoryName(target), bundleFolder, StringComparison.OrdinalIgnoreCase))
                    return Result<int>.Fail("export name would leave the folder");
                try
                {
                    File.WriteAllBytes(target, read.Value!);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    return Result<int>.Fail($"cannot write {fileName}: {exception.Message}");
                }
                written++;
            }
        }
        return Result<int>.Ok(written);
    }
}
