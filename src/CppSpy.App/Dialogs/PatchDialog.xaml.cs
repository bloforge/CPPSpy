using System.Windows;
using System.Windows.Controls;
using CppSpy.App.Services;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;

namespace CppSpy.App.Dialogs;

public partial class PatchDialog : Window
{
    private readonly BinaryImage _image;
    private readonly ulong _addr;
    private byte[]? _bytes;

    private PatchDialog(BinaryImage image, ulong address, string initialAsm, bool hexMode)
    {
        InitializeComponent();
        _image = image;
        _addr = address;
        Where.Text = $"Address 0x{address:X}" + (image.VaddrToOffset(address) is { } offset ? $"   (file offset 0x{offset:X})" : "");
        if (hexMode) HexMode.IsChecked = true;
        Box.Text = initialAsm;
        Loaded += (_, _) => { Box.Focus(); Box.SelectAll(); };
        Refresh();
    }

    internal static PatchDialog Create(Window owner, BinaryImage image, ulong address, string initialAsm, bool hexMode = false) =>
        new(image, address, initialAsm, hexMode) { Owner = owner };

    public static byte[]? Ask(Window owner, BinaryImage image, ulong address, string initialAsm, bool hexMode = false)
    {
        var dialog = Create(owner, image, address, initialAsm, hexMode);
        return dialog.ShowDialog() == true ? dialog._bytes : null;
    }

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Refresh();
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) Refresh();
    }

    private void Refresh()
    {
        _bytes = null;
        Result<byte[]> parsed = AsmMode.IsChecked == true
            ? Arm64Assembler.Assemble(Box.Text, _addr)
            : AddressResolver.ParseHexBytes(Box.Text);

        if (!parsed.IsOk)
        {
            Status.Text = parsed.Error;
            Status.Foreground = System.Windows.Media.Brushes.IndianRed;
            Preview.Text = "";
            Ok.IsEnabled = false;
            return;
        }

        _bytes = parsed.Value!;
        var original = _image.ReadAt(_addr, _bytes.Length);
        bool fits = original?.Length == _bytes.Length;
        Status.Text = fits ? $"{_bytes.Length} byte(s) will be written" : $"patch at 0x{_addr:X} runs past the end of the file";
        Status.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, fits ? ThemePalette.TextKey : "CodeReturnBrush");
        Ok.IsEnabled = fits;

        var builder = new System.Text.StringBuilder();
        builder.AppendLine("new:  " + Convert.ToHexString(_bytes));
        if (_bytes.Length % 4 == 0)
            foreach (var instruction in Arm64Disassembler.Disassemble(_bytes, _addr)) builder.AppendLine($"  {instruction.Addr:X8}  {instruction.Mnemonic} {instruction.OpStr}");
        if (fits && original is { } originalBytes)
        {
            builder.AppendLine("was:  " + Convert.ToHexString(originalBytes.Span));
            if (originalBytes.Length % 4 == 0)
                foreach (var instruction in Arm64Disassembler.Disassemble(originalBytes.Span, _addr)) builder.AppendLine($"  {instruction.Addr:X8}  {instruction.Mnemonic} {instruction.OpStr}");
        }
        Preview.Text = builder.ToString();
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_bytes is not null) DialogResult = true;
    }
}
