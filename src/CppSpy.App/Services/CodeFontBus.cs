namespace CppSpy.App.Services;

public static class CodeFontBus
{
    public static event Action? Changed;

    public static void Update() => Changed?.Invoke();
}
