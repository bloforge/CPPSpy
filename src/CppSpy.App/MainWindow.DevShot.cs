using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.App.Controls;
using CppSpy.App.Documents;
using CppSpy.Core;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task DevScreenshotIfRequestedAsync()
    {
        if (Environment.GetEnvironmentVariable("CPPSPY_SHOT") is not { Length: > 0 } shot) return;

        for (int i = 0; _ws is not null && i < 200 && !_ws.SearchReady; i++) await Task.Delay(100);

        if (_ws is { } workspace)
        {
            string view = Environment.GetEnvironmentVariable("CPPSPY_VIEW") ?? "";
            foreach (string step in view.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = step.IndexOf(':');
                string kind = colon < 0 ? step : step[..colon], arg = colon < 0 ? "" : step[(colon + 1)..];
                var program = workspace.Il2Cpp;
                switch (kind)
                {
                    case "fn" when FindFunction(arg) is { } function: OpenFunction(function); break;
                    case "method" when program is not null && program.Methods.FirstOrDefault(method => method.Name == arg || program.MethodSymbol(method) == arg || program.MethodSymbol(method).EndsWith("$$" + arg)) is { } m:
                        OpenMethod(m.Index);
                        break;
                    case "type" when program is not null && Array.FindIndex(program.Types, t => t.RawName == arg || program.TypeName(t.Index, true) == arg) is var typeIndex and >= 0:
                        OpenType(typeIndex);
                        break;
                    case "view" when CurrentTab()?.Content is TypeDocument typeDocument: typeDocument.SetDialect(arg == "cpp"); break;
                    case "view": CurrentFunctionDocument()?.ShowView(arg); break;
                    case "symbols": OpenSymbols(); break;
                    case "script" when program is not null && Array.FindIndex(program.Types, t => t.DeclaringIndex < 0 && (t.RawName == arg || program.TypeName(t.Index, true) == arg)) is var scriptIndex and >= 0:
                        OpenScript(scriptIndex);
                        await Task.Delay(2500);
                        break;
                    case "hex": OpenHex(long.Parse(arg, NumberStyles.HexNumber)); break;
                    case "console":
                        ToggleConsole();
                        await ConsolePane.RunAsync(arg);
                        break;
                    case "tab": Sidebar.SelectTab(Enum.Parse<SidebarTab>(arg, true)); break;
                    case "filter": Sidebar.SetFilter(arg); await Task.Delay(900); break;
                    case "rename" when FindFunction(arg.Split('=')[0]) is { } target:
                        workspace.RenameFunction(target, arg.Split('=')[1]);
                        foreach (var document in FunctionDocuments) { document.RefreshHeader(); document.RefreshContent(); }
                        break;
                    case "comment":
                        {
                            var parts = arg.Split('=', 2);
                            workspace.SetComment(Convert.ToUInt64(parts[0], 16), parts[1]);
                            foreach (var functionDocument in FunctionDocuments) functionDocument.RefreshAnnotations();
                            break;
                        }
                    case "patch":
                        {
                            var parts = arg.Split('=', 2);
                            ulong address = Convert.ToUInt64(parts[0], 16);
                            ApplyPatch(address, CppSpy.Core.Arch.Arm64Assembler.Assemble(parts[1], address).Unwrap());
                            break;
                        }
                    case "search":
                        {
                            ShowSearch();
                            _search!.FocusQuery(arg);
                            await Task.Delay(1200);
                            RenderToPng(_search, shot.Replace(".png", ".search.png"));
                            _search.Close();
                            break;
                        }
                    case "patchdlg":
                        {
                            var parts = arg.Split('=', 2);
                            ulong patchAddress = Convert.ToUInt64(parts[0], 16);
                            var dialog = Dialogs.PatchDialog.Create(this, workspace.Image, patchAddress, parts[1]);
                            dialog.Show();
                            await Task.Delay(800);
                            RenderToPng(dialog, shot.Replace(".png", ".patch.png"));
                            dialog.Close();
                            break;
                        }
                    case "palette":
                        {
                            var hits = Core.Explorer.ExplorerBuilder.SearchFunctions(workspace.Image, arg, 30);
                            var palette = new Dialogs.PaletteWindow(this, "Go to...", _ => hits.Select(n => new Dialogs.PaletteItem(n.Title, n.Detail, Services.NodeStyle.For(n.Kind), n)).ToList(), _ => { }, showAllWhenEmpty: true);
                            palette.Show();
                            await Task.Delay(600);
                            RenderToPng(palette, shot.Replace(".png", ".palette.png"));
                            palette.Close();
                            break;
                        }
                    case "theme" when arg == "dark": OnTheme(ThemeDark, new RoutedEventArgs()); await Task.Delay(500); break;
                    case "theme" when arg == "light": OnTheme(ThemeLight, new RoutedEventArgs()); await Task.Delay(500); break;
                    case "wait": await Task.Delay(int.Parse(arg)); break;
                }
                await Task.Delay(500);
            }
        }

        await Task.Delay(700);
        UpdateLayout();
        RenderToPng(this, shot);

        _devShotDone = true;
        Application.Current.Shutdown();
    }

    private Function? FindFunction(string name) =>
        _ws?.Image.Functions.FirstOrDefault(f => f.Name == name || f.DisplayName == name || f.Name.EndsWith("$$" + name) || f.DisplayName.EndsWith("." + name));

    private static void RenderToPng(Window window, string path)
    {
        window.UpdateLayout();
        var root = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(window);
        int width = (int)(root.ActualWidth * dpi.DpiScaleX), height = (int)(root.ActualHeight * dpi.DpiScaleY);
        var bitmap = new RenderTargetBitmap(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);

        bool dark = Services.ThemeBus.IsDark;
        var ground = dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);

        var backdrop = new DrawingVisual();
        using (var context = backdrop.RenderOpen()) context.DrawRectangle(new SolidColorBrush(ground), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        bitmap.Render(backdrop);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
