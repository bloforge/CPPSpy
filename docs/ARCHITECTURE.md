# Architecture

CPPSpy is one solution with two projects. `CppSpy.Core` holds all the analysis logic and has no UI code. `CppSpy.App` is the WPF window. The app reads from Core. Core never calls the app.

| Project | Target | Purpose |
|---|---|---|
| `src/CppSpy.Core` | `net8.0` class library | ELF and APK loading, IL2CPP metadata, the decompiler, the anti-cheat and secret scanners, the Roslyn C# console, the export writers, and the build report. |
| `src/CppSpy.App` | `net10.0-windows` WPF app | The window, the views, the dialogs, and the settings file. |

The release build of the app is one self-contained `win-x64` exe, built with `PublishSingleFile`. See [PLATFORM.md](PLATFORM.md).

Core depends on three packages: Capstone (`Gee.External.Capstone`), Roslyn scripting (`Microsoft.CodeAnalysis.CSharp.Scripting`), and `Microsoft.Data.Sqlite`. The app adds AvalonEdit for the code views.

## Core folders

| Folder | Purpose |
|---|---|
| `Analysis` | Function finding, basic blocks, cross-references, the call graph, PLT and `.eh_frame` parsing, string detection, JNI detection, the search index, the patcher, the demangler, the anti-cheat scanner, the secret scanner, and the build report. |
| `Arch` | The arm64-v8a disassembler and the arm64-v8a assembler used by the patch dialog. |
| `Decompiler` | Turns arm64-v8a code into IR, then into C#, C++, and pseudo C text. See below. |
| `Explorer` | Builds the sidebar trees (`ExplorerBuilder`) from the loaded image and the IL2CPP program. The node types are in `ExplorerModel.cs`. |
| `Il2Cpp` | The `global-metadata.dat` parser (versions 24.2 to 39; 24 to 26 and 28 are untested, 39 is partial), metadata repair, the registration table locator, the type system, the C# writer, and the exporters for `dump.cs`, `script.json`, the IDA and Ghidra scripts, and the per-script files. Also `ApkArchive`, which reads `.apk` and `.aab` files. |
| `Naming` | The name for an unnamed native function (`unnamed_function_<address>`), and `StableNames`, which builds names for obfuscated metadata items. |
| `Scripting` | `ScriptEngine`, the Roslyn host behind the console. |

The files at the top of the folder are `ElfLoader.cs` (the ELF parser), `Models.cs` (`BinaryImage`, `Function`, `Section`, `XRef` and related types), `Project.cs` (the `.cppspy` file), `Workspace.cs`, `Result.cs`, and `PathDisplay.cs`.

## App folders

| Folder | Purpose |
|---|---|
| `Controls` | `SidebarView` and `ExplorerTree` (the sidebar), `CodeView` (the AvalonEdit wrapper), `PaneHost`, and `StarField`. |
| `Dialogs` | The patch, search, input, list choice, script export, command palette, and wallpaper dialogs. |
| `Documents` | The three kinds of tab: `FunctionDocument`, `TypeDocument`, and `ScriptDocument`. |
| `Services` | `AppSettings`, `NavigationHistory`, theming (`ThemeBus`, `PremadeThemes`, `Glass`), and `NodeStyle`. |
| `ViewModels` | Row types for the lists: `ExplorerNodeVm`, `InstructionRow`, `HexRowList`, and the navigator. |
| `Views` | The views that sit inside a tab or a panel: disassembly, hex, control-flow graph, cross-references, console, symbols, anti-cheat results, and the welcome and first-run views. |

`MainWindow` is split across several files (`.Documents`, `.Edits`, `.Il2Cpp`). It owns the open `Workspace` and wires the menus, shortcuts (`AppCommands.cs`), and tabs to it.

## How a file is opened

`Workspace.OpenAsync` takes a path and chooses by extension.

1. `.cppspy`: open the project file first. Read the binary path stored in it. If the file is missing, ask the user to locate it. Then load the binary as below.
2. `.apk` or `.aab`: `ApkArchive` lists the `arm64-v8a` `.so` files. It picks a default library (`libil2cpp.so` when there is one). If there is no default, the user chooses from a list. The `global-metadata.dat` entry is read from the same archive.
3. Anything else: treated as an ELF file.

Then:

1. `ElfLoader.Load` parses the ELF into a `BinaryImage`. It accepts only 64-bit, little-endian, arm64-v8a files. Anything else returns an error.
2. `Analyzer.Run` finds functions, builds the basic blocks, resolves PLT stubs, detects strings and JNI entries, and builds the cross-references. If `c++filt`, `llvm-cxxfilt`, or `aarch64-linux-android-c++filt` is on the `PATH`, it is used to demangle names.
3. A `Project` is attached. For a plain file, a sibling `<file>.cppspy` is loaded if it exists. Otherwise a new project is created in memory. Each project stores the SHA-256 of the binary. If it does not match, the user is asked before the project is used.
4. If the library looks like IL2CPP (`libil2cpp*` or an `il2cpp_*` export), the metadata is attached. It comes from the archive, from the path remembered in the project, or from a `global-metadata.dat` found near the file. `Il2CppProgram.Build` then reads the registration tables, and `Il2CppApplier` names the managed methods and rebuilds the cross-references.
5. `Project.ApplyTo` replays the saved comments, renames, and patches onto the image.

If no metadata is found, the user can load it from the IL2CPP menu. The Deobfuscate button and menu item run `MetadataRecovery` on a chosen file and then attach the repaired bytes. Repair runs in memory. Saving the repaired file is a separate menu item.

`Workspace` also owns the lazy objects: the `SearchIndex` (an in-memory SQLite database built in the background), the `ScriptEngine`, the `CSharpWriter`, and the `MethodDecompiler`.

## How the decompiler is layered

The decompiler lives in `Core/Decompiler`. One function goes through these stages.

| Stage | Where | What it does |
|---|---|---|
| Lifter | `Lifter.cs` | Reads the arm64-v8a instructions and builds an IR function. The IR types are in `Ir.cs`. |
| Stack frame | `StackFrame.cs` | Removes callee-saved register saves and promotes stack slots. |
| SSA | `Cfg.cs`, `Ssa.cs` | Builds the control-flow graph, then puts the IR in SSA form. |
| Optimizer | `Optimizer.cs`, `Simplify.cs` | Folds constants, removes dead code, and simplifies expressions. |
| Lowering | `Lowering.*.cs`, `MethodLowering.cs` | The IL2CPP-aware pass. Runs in rounds with the optimizer. It sets up parameters, infers types, recognizes casts and virtual calls, resolves direct calls and interface dispatch, lowers memory access to field access, and merges constructors. It uses the metadata through `Il2CppModel` and `RuntimeRoles`. |
| Backend | `Backend.cs`, `CfgEdit.cs` | Leaves SSA, inlines single-use values, and merges conditions. |
| Structurer | `Structurer.cs`, `ForEachRecovery.cs` | Turns the graph into `if`, `while`, `do`, `for`, `foreach`, `switch`, `break`, `continue`, `return`, and `goto` nodes. |
| Writers | `BodyEmitter.cs`, `CppWriter.cs`, `PseudoC.cs` | `BodyEmitter` writes C# or C++ method bodies. `CppWriter` writes the C++ type layout. `PseudoC` is separate. It writes pseudo C straight from the disassembly of any function, with or without metadata, and does not use the IR. Its output starts with a banner that says it is best-effort. |

`DecompilerPipeline.Lower` runs the lifter, stack frame, SSA, and optimizer stages. `MethodLowering` calls it, and `MethodDecompiler` runs the full chain for IL2CPP methods. `MethodDecompiler` caches the result for each method, and sets a time and size budget when a whole type is written, so one large method cannot stall a type view.

## How the UI reads from the Core model

- The app holds one `Workspace` at a time. Its `Image` is the `BinaryImage`. Its `Il2Cpp` is the `Il2CppProgram`, or null.
- The sidebar asks `ExplorerBuilder` for a list of `ExplorerNode` objects. A node has a kind, a title, a tag, and a loader that fills its children when it is expanded. The tree does not hold the whole model in memory at once, and long lists are split into pages of 1000.
- Opening a node opens a document tab. Function nodes open a `FunctionDocument`. Type nodes open a `TypeDocument`. Script nodes open a `ScriptDocument`. Each document asks Core for its text, such as `PseudoC.Generate` or `CSharpWriter.WriteType`.
- Edits go through the workspace: `SetComment`, `RenameFunction`, `ToggleBookmark`, `PatchBytes`, and `RevertAllPatches`. Each one writes to the `Project` and updates the image. Then the app refreshes the open views.
- Long work (load, search index, export, scan) runs on a background task with a progress text. The window shows it in the status bar.
- Nothing in Core references WPF. The Core project can be used from a test or a script without the app.
