using System.ComponentModel;
using System.Globalization;
using CppSpy.Core;

namespace CppSpy.App.ViewModels;

public enum InstructionKind { Plain, Call, Branch, Return }

public sealed class InstructionRow : INotifyPropertyChanged
{
    private static readonly HashSet<string> BranchMnemonics =
        new() { "b", "br", "braa", "brab", "braaz", "brabz", "cbz", "cbnz", "tbz", "tbnz" };

    private string _comment;
    private bool _isBookmarked;

    public InstructionRow(Instruction instruction, BinaryImage image, Function function, bool isBookmarked)
    {
        Addr = instruction.Addr;
        AddrText = instruction.Addr.ToString("X8");
        BytesText = string.Join(' ', instruction.Bytes.Select(b => b.ToString("x2")));
        Mnemonic = instruction.Mnemonic;
        Operands = instruction.OpStr;
        _comment = instruction.Comment;
        _isBookmarked = isBookmarked;
        Kind = Classify(instruction.Mnemonic);
        if (Kind is InstructionKind.Call or InstructionKind.Branch) Target = ParseDirectTarget(instruction);
        AutoComment = BuildAutoComment(image, function);
        IsPatched = image.Patches.Any(p => Overlaps(image, p, instruction.Addr));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ulong Addr { get; }
    public string AddrText { get; }
    public string BytesText { get; }
    public string Mnemonic { get; }
    public string Operands { get; }
    public InstructionKind Kind { get; }
    public bool IsPatched { get; }

    public string AutoComment { get; }

    public ulong? Target { get; }

    public string Comment
    {
        get => _comment;
        set { if (_comment != value) { _comment = value; Raise(nameof(Comment)); } }
    }

    public bool IsBookmarked
    {
        get => _isBookmarked;
        set { if (_isBookmarked != value) { _isBookmarked = value; Raise(nameof(IsBookmarked)); } }
    }

    public string AsmText => Operands.Length == 0 ? Mnemonic : $"{Mnemonic} {Operands}";

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private string BuildAutoComment(BinaryImage image, Function function)
    {
        if (Target is { } target)
        {
            if (function.Contains(target) && Kind == InstructionKind.Branch) return target <= Addr ? $"loc_{target:X} (up)" : $"loc_{target:X}";
            return image.Describe(target) ?? "";
        }
        foreach (var xref in image.XRefs.From(Addr))
            if (xref.Kind == XRefKind.Data && image.Describe(xref.Dst) is { } description) return description;
        return "";
    }

    private static bool Overlaps(BinaryImage image, Patch patch, ulong address) =>
        image.OffsetToVaddr((ulong)patch.Offset) is { } start && address < start + (ulong)patch.Replacement.Length && address + 4 > start;

    private static InstructionKind Classify(string mnemonic)
    {
        if (mnemonic is "ret" or "retaa" or "retab") return InstructionKind.Return;
        if (mnemonic is "bl" or "blr" or "blraa" or "blrab" or "blraaz" or "blrabz") return InstructionKind.Call;
        if (BranchMnemonics.Contains(mnemonic) || mnemonic.StartsWith("b.", StringComparison.Ordinal)) return InstructionKind.Branch;
        return InstructionKind.Plain;
    }

    private static ulong? ParseDirectTarget(Instruction instruction)
    {
        int hashIndex = instruction.OpStr.LastIndexOf("#0x", StringComparison.Ordinal);
        if (hashIndex < 0) return null;
        return ulong.TryParse(instruction.OpStr.AsSpan(hashIndex + 3), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var target)
            ? target : null;
    }
}
