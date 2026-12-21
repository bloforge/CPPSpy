<p align="center">
  <img src="assets/cppspy-welcome.png" alt="The CPPSpy welcome screen" width="900">
</p>

# CPPSpy

**Reverse-engineering workbench for arm64-v8a Android libraries, with first-class Unity IL2CPP support.**

<p align="center">
  <a href="LICENSE"><img alt="License: GPL-3.0-or-later" src="https://img.shields.io/badge/license-GPL--3.0--or--later-blue"></a>
  <img alt="Platform" src="https://img.shields.io/badge/platform-windows-lightgrey">
  <img alt=".NET" src="https://img.shields.io/badge/.NET-10-purple">
  <img alt="Status" src="https://img.shields.io/badge/status-early-yellow">
</p>

CPPSpy opens arm64-v8a Android shared objects (`.so`) and the `.apk` and `.aab` packages that contain them. It reads the Unity IL2CPP metadata next to the library and shows the game's functions, types and scripts as navigable source, with the disassembly, a best-effort C-like pseudocode lift and a recovered C# view one click away. It runs on Windows.

> **Status:** stable. Pseudocode and recovered C# are best-effort readings of machine code, not the original source. Read the [limits](#limits) before you rely on them.

Everything stays on your machine. CPPSpy has no account and no telemetry. Its only network requests are an optional update check and an optional announcements check, which you can turn off in Edit > Settings.

## Get started

1. Download `CppSpy.exe` from the [latest release](https://github.com/bloforge/cppspy/releases/latest) and run it. It needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64); Windows offers the download the first time if it is missing. There is no installer. Check the download against `SHA256SUMS.txt` if you want to (see [PRIVACY](docs/PRIVACY.md) and `scripts\verify_release.ps1`).
2. Open a library with **Ctrl+O**, drag one onto the window, or open an `.apk` or `.aab` and CPPSpy picks out the `arm64-v8a` libraries.
3. For IL2CPP, attach `global-metadata.dat`. If it sits next to the library, CPPSpy finds it on its own.

To build it yourself, you need the .NET 10 SDK:

```
dotnet build CppSpy.sln -c Release
```

Every build leaves one `CppSpy.exe` in `src\CppSpy.App\bin\<configuration>\net10.0-windows\win-x64\`, with the video and the other resources inside it. `scripts\build_release.ps1` publishes the copy that a release uses.

## Features

- **Navigator.** Sections, segments, functions, imports, exports, strings, JNI entry points, bookmarks and libraries, with a filter box.
- **Disassembly.** arm64-v8a instructions with bytes, resolved branch targets and annotations for strings, functions and imports. Double-click follows a branch or call.
- **Function discovery.** Symbol table, PLT stubs, `.eh_frame` unwind records (exact boundaries even when stripped), then prologue and `bl`-target heuristics.
- **Cross-references.** Calls, jumps and data references, in a dockable panel.
- **Control-flow graph.** Zoom and click to navigate.
- **Pseudocode and hex.** A best-effort C-like lift next to the disassembly, and a hex view synced to the selected instruction.
- **IL2CPP types and scripts.** Types, namespaces, methods, fields and strings from the metadata. The Scripts tab lists each class as a source file (`GorillaPlayer.cs`), with the recovered C# and the C++ IL2CPP generated for it side by side.
- **Readable names for obfuscated members.** Obfuscated types, methods, fields, properties and events get Cpp2IL-style stable names, such as `Method_Public_Void_String` and `field_Private_Int32`. The original names stay in place for searching and XRefs.
- **Obfuscated metadata repair.** Metadata with an encrypted header or string heap (Mfuscator style) is repaired without a key. Save the repaired `global-metadata.dat` from the Export menu.
- **Anti-cheat and secret scans.** Looks for kill-switch, root, emulator and debugger checks, and for hardcoded webhooks, keys and private key material. Both are heuristics, so read each hit.
- **Console.** A C# REPL (Roslyn) against the open binary. Analysis > Run Script runs a `.csx`; see [examples/](examples/).
- **Patching.** Assemble new arm64-v8a code with the built-in offline assembler, or type hex, preview old and new bytes, and apply. Patches live in the project. Your original file is never written unless you export a patched copy.
- **Find Usages.** Right-click a method, field, type or string literal to list the code that calls, reads, writes or references it. Field reads and writes need a one-time scan (Analysis > Index Field Reads and Writes).
- **Match with another build.** Analysis > Match Methods with Another Build pairs the types and methods of an older build with this one, then carries over names, function renames and comments.
- **Compare builds.** Analysis > Compare with Another Build lists what changed between two versions of a game, with the code side by side.
- **Unity assets.** Browse a game's pictures, sprites, sounds, videos, 3D models, scenes and settings, export them (PNG, WAV, OGG, glTF and more), and replace textures and sounds in a new APK that you sign yourself.
- **Command line.** `CppSpy.exe dump <file> --out <folder>` writes dumps without opening the window.
- **Export.** C# dump (`dump.cs`), an `il2cpp.h` of C structs, dummy DLLs, string literals, and recovered scripts as C# and C++ or as C# for a Unity project's Assets folder.
- **Projects.** Renames, comments, bookmarks and patches are stored in a `.cppspy` SQLite project next to the binary.
- **Updates.** On start, CPPSpy checks GitHub for a newer release and offers it with its update log. You can turn the check off in Edit > Settings.
- **Announcements.** While CPPSpy is open, it checks the project's `docs/Announcements.md` about every 10 seconds and shows a popup when it changes. Edit > Settings > Updates and News shows it on demand and turns the watch off.

## Keyboard

| Key | Action |
| --- | --- |
| Ctrl+O / Ctrl+Shift+O | Open a binary / open a project |
| Ctrl+S | Save the project |
| Ctrl+W | Close the tab |
| Ctrl+, | Settings |
| Ctrl+P | Go to anything |
| Ctrl+Shift+P | Command palette |
| Ctrl+G | Jump to address |
| Ctrl+L | Filter the sidebar |
| Ctrl+F | Find in the current view |
| Ctrl+Shift+F | Search everything |
| Ctrl+Shift+G | Control-flow graph |
| Ctrl+Shift+I | Imports and exports |
| Ctrl+Shift+M | Load `global-metadata.dat` |
| Ctrl+\` | Console |
| Alt+1 to Alt+4 | Show functions, types, strings, binary |
| Alt+Left / Alt+Right | Back / forward |
| Ctrl+click | Follow a reference |
| F12 | Go to definition |
| F2 | Rename the function (assembly view) |
| ; | Comment (assembly view) |
| Ctrl+B | Bookmark (assembly view) |
| X | Cross-references (assembly view) |
| Enter | Follow the call or branch (assembly view) |
| Ctrl+wheel | Zoom |

## Limits

- Code analysis is arm64-v8a only. x86_64 libraries open for types, strings and dumps. x86 and armeabi-v7a libraries are refused with a message.
- Function boundaries come from symbols, PLT, `.eh_frame` and heuristics. Hand-written assembly without unwind data can be missed or mis-sized.
- Pseudocode is not a decompiler. It has no type recovery and no full control-flow structuring.
- The offline assembler covers most of the instructions games use, not the whole arm64-v8a instruction set.
- Jump tables are resolved for the common clang and gcc patterns. Other indirect jumps are not, and unreached blocks after them appear as inferred switch cases of the preceding `br`.
- Recovered C# shows try blocks with their catch and cleanup handlers, but the handler shows the raw catch code (type checks and runtime calls) rather than `catch (SomeException e)`. Cleanup code shows as `finally` when it only releases resources. Multi-dimensional arrays are not handled yet. Very large methods are skipped in whole-type views.

## Repository layout

| Path | Contents |
| --- | --- |
| `src/CppSpy.Core/` | The headless library: ELF and APK loading, IL2CPP metadata, the decompiler, scanners and exporters (C#, .NET 8) |
| `src/CppSpy.App/` | The WPF app, its views, dialogs and services (C#, .NET 10, Windows) |
| `docs/` | Architecture, features, privacy and platform notes |
| `examples/` | Example `.csx` scripts for the console |
| `scripts/` | Check, release build and release verification (PowerShell) |
| `assets/` | Screenshots |
| `.github/` | CI and release workflows, issue and pull request templates |

## Documentation

- [Architecture](docs/ARCHITECTURE.md): how the two projects and the decompiler fit together
- [Features](docs/FEATURES.md): what each part of the window does
- [Privacy](docs/PRIVACY.md): what is read, what is written, and where
- [Platform](docs/PLATFORM.md): Windows versions and what can be analysed
- [Changelog](CHANGELOG.md)
- [Contributing](CONTRIBUTING.md)

## Building and checking

```
dotnet build CppSpy.sln -c Release
scripts\check.ps1
```

## Credits

CPPSpy uses the stable naming scheme from [Cpp2IL](https://github.com/SamboyCoding/Cpp2IL) by Sam Byass (MIT). See [CREDITS.md](CREDITS.md).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Open an issue before a large change, and keep pull requests focused.

## License

CPPSpy is licensed under the GNU General Public License, version 3 or later. See [LICENSE](LICENSE).

## Not affiliated

CPPSpy is not made by or affiliated with Unity Technologies or Google. Unity and Android are trademarks of their owners.
