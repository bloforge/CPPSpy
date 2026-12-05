namespace CppSpy.Core.Il2Cpp;

public static class UnityCallbacks
{
    public const string PerFrame = "Update, LateUpdate, FixedUpdate, OnGUI";

    public static readonly IReadOnlySet<string> Known = new HashSet<string>(StringComparer.Ordinal)
    {
        "Awake", "Start", "OnEnable", "OnDisable", "OnDestroy",
        "Update", "LateUpdate", "FixedUpdate", "OnGUI",
        "OnTriggerEnter", "OnTriggerStay", "OnTriggerExit", "OnTriggerEnter2D", "OnTriggerStay2D", "OnTriggerExit2D",
        "OnCollisionEnter", "OnCollisionStay", "OnCollisionExit", "OnCollisionEnter2D", "OnCollisionStay2D", "OnCollisionExit2D",
        "OnApplicationPause", "OnApplicationFocus", "OnApplicationQuit", "OnBecameVisible", "OnBecameInvisible",
        "OnMouseDown", "OnMouseUp", "OnMouseEnter", "OnMouseExit", "OnAnimatorMove", "OnValidate",
    };

    public static Result<IReadOnlySet<string>> Parse(string text)
    {
        var names = text.Split(new[] { ',', ' ', ';', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0) return Result<IReadOnlySet<string>>.Fail("name at least one callback, such as Update");
        var unknown = names.Where(name => !Known.Contains(name)).ToList();
        if (unknown.Count > 0) return Result<IReadOnlySet<string>>.Fail($"not a unity callback: {string.Join(", ", unknown)}");
        return Result<IReadOnlySet<string>>.Ok(new HashSet<string>(names, StringComparer.Ordinal));
    }

    public static string Normalize(IReadOnlySet<string> names) => string.Join(", ", names.OrderBy(name => name, StringComparer.Ordinal));
}
