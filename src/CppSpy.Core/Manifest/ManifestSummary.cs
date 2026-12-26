using System.Text;

namespace CppSpy.Core.Manifest;

public static class ManifestSummary
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";
    private static readonly string[] ComponentKinds = ["activity", "activity-alias", "service", "receiver", "provider"];

    public static Result<string> Describe(byte[] axml)
    {
        var decoded = AxmlDecoder.Decode(axml);
        return decoded.IsOk ? Result<string>.Ok(Describe(decoded.Value!.Root)) : Result<string>.Fail(decoded.Error!);
    }

    internal static string Describe(AxmlElement root)
    {
        string? package = Plain(root, "package");
        var sdk = root.Children.FirstOrDefault(child => child.Name == "uses-sdk");
        var application = root.Children.FirstOrDefault(child => child.Name == "application");
        var builder = new StringBuilder();
        Line(builder, "package: " + (package ?? "not set"));
        Line(builder, "version code: " + (Android(root, "versionCode") ?? "not set"));
        Line(builder, "version name: " + (Android(root, "versionName") ?? "not set"));
        Line(builder, "min sdk: " + ((sdk is null ? null : Android(sdk, "minSdkVersion")) ?? "not set"));
        Line(builder, "target sdk: " + ((sdk is null ? null : Android(sdk, "targetSdkVersion")) ?? "not set"));
        Line(builder, "debuggable: " + ((application is null ? null : Android(application, "debuggable")) ?? "not set"));
        Line(builder, "application class: " + (application is null || Android(application, "name") is not { } applicationName ? "not set" : FullName(applicationName, package)));
        Line(builder, "launch activity: " + (LaunchActivity(application, package) ?? "not set"));

        var permissions = root.Children.Where(child => child.Name is "uses-permission" or "uses-permission-sdk-23").Select(child => Android(child, "name") ?? "(no name)").ToList();
        Line(builder, "permissions: " + permissions.Count);
        foreach (var permission in permissions) Line(builder, "  " + permission);

        var components = application?.Children.Where(child => ComponentKinds.Contains(child.Name, StringComparer.Ordinal)).ToList() ?? [];
        Line(builder, "components: " + components.Count);
        foreach (var component in components)
        {
            string name = FullName(Android(component, "name") ?? "(no name)", package);
            string exported = Android(component, "exported") ?? "not set";
            Line(builder, $"  {component.Name} {name} exported: {exported}");
        }
        return builder.ToString();
    }

    private static string? LaunchActivity(AxmlElement? application, string? package)
    {
        var launcher = application?.Children.FirstOrDefault(child => child.Name is "activity" or "activity-alias" && child.Children.Any(IsLauncherFilter));
        return launcher is null ? null : FullName(Android(launcher, "name") ?? "(no name)", package);
    }

    private static bool IsLauncherFilter(AxmlElement filter) =>
        filter.Name == "intent-filter" &&
        filter.Children.Any(child => child.Name == "action" && Android(child, "name") == "android.intent.action.MAIN") &&
        filter.Children.Any(child => child.Name == "category" && Android(child, "name") == "android.intent.category.LAUNCHER");

    private static string FullName(string name, string? package) => name.StartsWith('.') && package is not null ? package + name : name;

    private static void Line(StringBuilder builder, string text) => builder.Append(text).Append('\n');

    private static string? Android(AxmlElement element, string name) => Find(element, name, AndroidNamespace);

    private static string? Plain(AxmlElement element, string name) => Find(element, name, string.Empty);

    private static string? Find(AxmlElement element, string name, string ns) =>
        element.Attributes.FirstOrDefault(attribute => attribute.Name == name && attribute.Namespace == ns)?.Value;
}
