using System.Windows.Input;

namespace CppSpy.App;

public static class AppCommands
{
    private static RoutedUICommand Make(string text, string name, Key key = Key.None, ModifierKeys modifiers = ModifierKeys.None,
                                        Key altKey = Key.None, ModifierKeys altModifiers = ModifierKeys.None)
    {
        var gestures = new InputGestureCollection();
        if (key != Key.None) gestures.Add(new KeyGesture(key, modifiers));
        if (altKey != Key.None) gestures.Add(new KeyGesture(altKey, altModifiers));
        return new RoutedUICommand(text, name, typeof(AppCommands), gestures);
    }

    public static readonly RoutedUICommand OpenProject = Make("Open Project...", nameof(OpenProject), Key.O, ModifierKeys.Control | ModifierKeys.Shift);
    public static readonly RoutedUICommand ExportPatched = Make("Export Patched .so...", nameof(ExportPatched), Key.E, ModifierKeys.Control);
    public static readonly RoutedUICommand CloseTab = Make("Close Tab", nameof(CloseTab), Key.W, ModifierKeys.Control);

    public static readonly RoutedUICommand Jump = Make("Jump to Address...", nameof(Jump), Key.G, ModifierKeys.Control);
    public static readonly RoutedUICommand FindBytePattern = Make("Find Byte Pattern...", nameof(FindBytePattern));
    public static readonly RoutedUICommand GoToAnything = Make("Go to Anything...", nameof(GoToAnything), Key.P, ModifierKeys.Control);
    public static readonly RoutedUICommand CommandPalette = Make("Command Palette...", nameof(CommandPalette), Key.P, ModifierKeys.Control | ModifierKeys.Shift);
    public static readonly RoutedUICommand Search = Make("Search Everything...", nameof(Search), Key.F, ModifierKeys.Control | ModifierKeys.Shift);
    public static readonly RoutedUICommand Back = Make("Back", nameof(Back), Key.Left, ModifierKeys.Alt, Key.BrowserBack);
    public static readonly RoutedUICommand Forward = Make("Forward", nameof(Forward), Key.Right, ModifierKeys.Alt, Key.BrowserForward);
    public static readonly RoutedUICommand FocusNavigator = Make("Filter Sidebar", nameof(FocusNavigator), Key.L, ModifierKeys.Control);

    public static readonly RoutedUICommand Cfg = Make("Control Flow Graph", nameof(Cfg), Key.G, ModifierKeys.Control | ModifierKeys.Shift);
    public static readonly RoutedUICommand ExportDot = Make("Export CFG as DOT...", nameof(ExportDot));
    public static readonly RoutedUICommand CallGraph = Make("Call Graph", nameof(CallGraph));
    public static readonly RoutedUICommand ExportCallGraph = Make("Export Call Graph as DOT...", nameof(ExportCallGraph));
    public static readonly RoutedUICommand ExportClassDiagram = Make("Export Class Diagram...", nameof(ExportClassDiagram));
    public static readonly RoutedUICommand Symbols = Make("Imports & Exports", nameof(Symbols), Key.I, ModifierKeys.Control | ModifierKeys.Shift);
    public static readonly RoutedUICommand Rename = Make("Rename Function...", nameof(Rename));
    public static readonly RoutedUICommand CopySignature = Make("Copy Byte Signature", nameof(CopySignature));
    public static readonly RoutedUICommand Undo = Make("Undo", nameof(Undo), Key.Z, ModifierKeys.Control);
    public static readonly RoutedUICommand Redo = Make("Redo", nameof(Redo), Key.Y, ModifierKeys.Control);
    public static readonly RoutedUICommand Settings = Make("Settings...", nameof(Settings), Key.OemComma, ModifierKeys.Control);

    public static readonly RoutedUICommand LoadMetadata = Make("Load global-metadata.dat...", nameof(LoadMetadata), Key.M, ModifierKeys.Control | ModifierKeys.Shift);
    public static readonly RoutedUICommand SaveRepairedMetadata = Make("Save Repaired global-metadata.dat...", nameof(SaveRepairedMetadata));
    public static readonly RoutedUICommand ExportPatchedMetadata = Make("Export Patched global-metadata.dat...", nameof(ExportPatchedMetadata));
    public static readonly RoutedUICommand DeobfuscateMetadata = Make("Deobfuscate BeeByte / Mfuscator Metadata...", nameof(DeobfuscateMetadata));
    public static readonly RoutedUICommand ApplyDeobfuscationMap = Make("Apply Deobfuscation Map...", nameof(ApplyDeobfuscationMap));
    public static readonly RoutedUICommand ShowScripts = Make("Show Scripts", nameof(ShowScripts), Key.D5, ModifierKeys.Alt);
    public static readonly RoutedUICommand ExportAllScripts = Make("Export All Scripts (C# + C++)...", nameof(ExportAllScripts));
    public static readonly RoutedUICommand ExportUnityScripts = Make("Export Unity Scripts (Assets)...", nameof(ExportUnityScripts));
    public static readonly RoutedUICommand ExportCSharpProject = Make("Export C# Project...", nameof(ExportCSharpProject));
    public static readonly RoutedUICommand ScanAntiCheat = Make("Scan for Anti-Cheat Checks...", nameof(ScanAntiCheat));
    public static readonly RoutedUICommand IndexFieldAccesses = Make("Index Field Reads and Writes...", nameof(IndexFieldAccesses));
    public static readonly RoutedUICommand FindInDecompiledCode = Make("Find in Decompiled Code...", nameof(FindInDecompiledCode));
    public static readonly RoutedUICommand MatchBuild = Make("Match Methods with Another Build...", nameof(MatchBuild));
    public static readonly RoutedUICommand CompareBuilds = Make("Compare with Another Build...", nameof(CompareBuilds));
    public static readonly RoutedUICommand TypeHierarchy = Make("Type Hierarchy...", nameof(TypeHierarchy));
    public static readonly RoutedUICommand BrowseUnityAssets = Make("Browse Unity Assets...", nameof(BrowseUnityAssets));
    public static readonly RoutedUICommand BrowseScenes = Make("Browse Scenes...", nameof(BrowseScenes));
    public static readonly RoutedUICommand ExportSceneJson = Make("Export Scene as JSON...", nameof(ExportSceneJson));
    public static readonly RoutedUICommand FindInAssets = Make("Find in Unity Assets...", nameof(FindInAssets));
    public static readonly RoutedUICommand StringsInAssets = Make("Strings in Unity Assets...", nameof(StringsInAssets));
    public static readonly RoutedUICommand SizeAndDuplicates = Make("Size and Duplicates Report...", nameof(SizeAndDuplicates));
    public static readonly RoutedUICommand ShowManifest = Make("Show Android Manifest...", nameof(ShowManifest));
    public static readonly RoutedUICommand ExportManifest = Make("Export Android Manifest...", nameof(ExportManifest));
    public static readonly RoutedUICommand ShowManifestSummary = Make("Show Manifest Summary...", nameof(ShowManifestSummary));
    public static readonly RoutedUICommand ExportHeader = Make("Export il2cpp.h (C Structs)...", nameof(ExportHeader));
    public static readonly RoutedUICommand ExportFieldOffsets = Make("Export Field Offsets (JSON)...", nameof(ExportFieldOffsets));
    public static readonly RoutedUICommand ExportBuildReport = Make("Export Build Report (Markdown)...", nameof(ExportBuildReport));
    public static readonly RoutedUICommand ComplexityReport = Make("Complexity Report...", nameof(ComplexityReport));
    public static readonly RoutedUICommand ExportMethodDump = Make("Export Method Dump (text)...", nameof(ExportMethodDump));
    public static readonly RoutedUICommand ExportCallMap = Make("Export Call Map (JSON)...", nameof(ExportCallMap));
    public static readonly RoutedUICommand ExportStringLiterals = Make("Export String Literals (CSV)...", nameof(ExportStringLiterals));
    public static readonly RoutedUICommand ExportMethodAddresses = Make("Export Method Addresses (CSV)...", nameof(ExportMethodAddresses));
    public static readonly RoutedUICommand ExportIrDump = Make("Export IR Dump (text)...", nameof(ExportIrDump));
    public static readonly RoutedUICommand ExportPseudoC = Make("Export Pseudo C (all functions)...", nameof(ExportPseudoC));
    public static readonly RoutedUICommand ExportDump = Make("Export C# Dump (dump.cs)...", nameof(ExportDump));
    public static readonly RoutedUICommand ExportDumpWithCallers = Make("Export C# Dump with Caller Counts...", nameof(ExportDumpWithCallers));
    public static readonly RoutedUICommand ExportDiffableDump = Make("Export Diffable C# Dump...", nameof(ExportDiffableDump));
    public static readonly RoutedUICommand ExportHtmlDump = Make("Export Browsable HTML Dump...", nameof(ExportHtmlDump));
    public static readonly RoutedUICommand ExportDummyDlls = Make("Export Dummy DLLs...", nameof(ExportDummyDlls));
    public static readonly RoutedUICommand ExportNormalDlls = Make("Export Normal DLLs...", nameof(ExportNormalDlls));
    public static readonly RoutedUICommand ExportScript = Make("Export script.json (Il2CppDumper)...", nameof(ExportScript));
    public static readonly RoutedUICommand ExportIda = Make("Export IDA Script (names, types, strings)...", nameof(ExportIda));
    public static readonly RoutedUICommand ExportGhidra = Make("Export Ghidra Script (names, types, strings)...", nameof(ExportGhidra));
    public static readonly RoutedUICommand ExportBinaryNinja = Make("Export Binary Ninja Script (names, types, strings)...", nameof(ExportBinaryNinja));
    public static readonly RoutedUICommand ExportRizin = Make("Export rizin Script (names, comments)...", nameof(ExportRizin));
    public static readonly RoutedUICommand ExportFridaTrace = Make("Export Frida Trace Script...", nameof(ExportFridaTrace));

    public static readonly RoutedUICommand Console = Make("Console", nameof(Console), Key.OemTilde, ModifierKeys.Control);
    public static readonly RoutedUICommand RunScript = Make("Run Script...", nameof(RunScript));
    public static readonly RoutedUICommand RevertPatches = Make("Revert All Patches", nameof(RevertPatches));
    public static readonly RoutedUICommand ExportSecretsReport = Make("Export Secrets Report...", nameof(ExportSecretsReport));
    public static readonly RoutedUICommand ExportEndpoints = Make("Export Network Endpoints...", nameof(ExportEndpoints));
    public static readonly RoutedUICommand ShowFunctions = Make("Show Functions", nameof(ShowFunctions), Key.D1, ModifierKeys.Alt);
    public static readonly RoutedUICommand ShowTypes = Make("Show Types", nameof(ShowTypes), Key.D2, ModifierKeys.Alt);
    public static readonly RoutedUICommand ShowStrings = Make("Show Strings", nameof(ShowStrings), Key.D3, ModifierKeys.Alt);
    public static readonly RoutedUICommand ShowBinary = Make("Show Binary", nameof(ShowBinary), Key.D4, ModifierKeys.Alt);
    public static readonly RoutedUICommand ShowHooks = Make("Show Hooks", nameof(ShowHooks), Key.D6, ModifierKeys.Alt);
    public static readonly RoutedUICommand HookReturn = Make("Return Value or Skip...", nameof(HookReturn));
    public static readonly RoutedUICommand HookCustom = Make("Custom Hook (asm)...", nameof(HookCustom));
    public static readonly RoutedUICommand HookEdit = Make("Edit Code (asm)...", nameof(HookEdit));
    public static readonly RoutedUICommand HookLock = Make("Lock Value...", nameof(HookLock));
    public static readonly RoutedUICommand HookDisable = Make("Disable Script", nameof(HookDisable));
    public static readonly RoutedUICommand HookReplace = Make("Replace String...", nameof(HookReplace));
    public static readonly RoutedUICommand HookBlockCalls = Make("Block Calls...", nameof(HookBlockCalls));
    public static readonly RoutedUICommand HookCallbacks = Make("Disable Unity Callbacks...", nameof(HookCallbacks));
    public static readonly RoutedUICommand RemoveSelectedHook = Make("Remove Hook", nameof(RemoveSelectedHook));
    public static readonly RoutedUICommand HookByName = Make("Hook Methods by Name...", nameof(HookByName));
    public static readonly RoutedUICommand ToggleSelectedHook = Make("Turn Hook On or Off", nameof(ToggleSelectedHook));
    public static readonly RoutedUICommand SaveHooks = Make("Save Hooks...", nameof(SaveHooks));
    public static readonly RoutedUICommand LoadHooks = Make("Load Hooks...", nameof(LoadHooks));
    public static readonly RoutedUICommand CheckHooks = Make("Check Hook File...", nameof(CheckHooks));
    public static readonly RoutedUICommand ExportHookedFiles = Make("Export Hooked Game Files...", nameof(ExportHookedFiles));
    public static readonly RoutedUICommand ExportFridaScript = Make("Export Frida Script...", nameof(ExportFridaScript));

    public static readonly RoutedUICommand CheckForUpdates = Make("Check for updates", nameof(CheckForUpdates));
    public static readonly RoutedUICommand RemoveOldCopies = Make("Remove Older Copies of CPPSpy...", nameof(RemoveOldCopies));
    public static readonly RoutedUICommand Announcements = Make("Announcements...", nameof(Announcements));
    public static readonly RoutedUICommand OpenCrashLog = Make("Open Crash Log", nameof(OpenCrashLog));
}
