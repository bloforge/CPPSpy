# Features

This file describes each part of the window. For each one it says what it shows and where the data comes from. It says what a feature does not do where that matters.

CPPSpy reads arm64-v8a Android `.so` files, and `.apk` and `.aab` files that contain them. The Types, Scripts, and Secrets-from-metadata features need Unity IL2CPP metadata. Without it, the Types and Scripts tabs are empty and the native features still work. See [PLATFORM.md](PLATFORM.md).

## Opening a file

- **File > Open Library or APK** opens a `.so`, `.apk`, or `.aab`. **Open Project** opens a `.cppspy` file. **Open Recent** keeps the last 12 paths.
- From an archive, the app lists the `arm64-v8a` `.so` files. It opens `libil2cpp.so` by default, or the only library if there is one. If there are several and none is `libil2cpp.so`, you pick one.
- For a plain `.so`, a sibling `<file>.cppspy` is loaded if it is there.
- For IL2CPP libraries, `global-metadata.dat` is read from the archive, from the path saved in the project, or from a nearby folder. If it is not found, use **IL2CPP > Load global-metadata.dat**.

## Sidebar tabs

The sidebar has a filter box (Ctrl+L). Alt+1 to Alt+5 switch between Functions, Types, Strings, Binary, and Scripts. The counts show under the list. Long lists are split into pages of 1000.

| Tab | What it shows | Needs metadata |
|---|---|---|
| Types | Every IL2CPP type, grouped by assembly and namespace, with its members. Opens a type view. | Yes |
| Scripts | The top-level types of each assembly as `.cs` files. Compiler-generated types are left out. Opens a script view. Right-click to export the selected scripts. | Yes |
| Functions | All functions found in the file. Groups: Managed methods, Generic instantiations, Runtime and exported functions (or Named functions), Unnamed functions, and Imports (PLT stubs). | Only for the managed groups |
| Strings | Managed string literals from the metadata, and the strings found in the binary. | Only for the literals |
| Binary | Sections, Segments, Imports, Exports, Libraries, JNI entries and signature strings, Bookmarks, and Patches. | No |
| Secrets | Strings that match a rule for a leaked key or webhook. See below. | No |
| Deobfuscate | A button next to the tabs. It runs metadata repair on a `global-metadata.dat` you choose. See below. | No |

The Secrets tab shows findings from a scan that runs the first time you open it. The scan reads the managed literals and the binary strings. The rules are:

| Rule | Severity |
|---|---|
| Discord webhook, Slack webhook, Slack token, AWS access key, Google/Firebase API key, Stripe key, private key | High |
| JSON Web Token, URL with "webhook" in it | Medium |

The scan only matches text. It does not contact any of the services. A match is a lead, not proof that a key is valid.

Right-click in a tab to copy a name or an address, to expand or collapse a level, or to open an item.

## Function views

A function opens in a tab with a row of view buttons: **C#**, **C++**, **Pseudo C**, **Assembly**, and **Graph**. You can show several at once. The stack button next to them switches the layout between side by side and stacked. The export button saves the shown text to a file you choose.

- **C#** and **C++**: decompiled source for IL2CPP managed methods. For other functions, the C# view is code lifted from machine code. See the decompiler layers in [ARCHITECTURE.md](ARCHITECTURE.md). The result is a best effort. The structurer recovers common reducible control-flow patterns into `if/else`, loops, and `switch`, including loop `break` and `continue`. Loops with multiple distinct exit targets are conservatively emitted as explicit labelled control flow rather than forced into a single-exit `while`; unusual or irreducible graphs may still need labels and `goto` or may remain incomplete. Some methods are shown as a stub: very large methods in a type view (open them alone), delegate boilerplate, and async methods (the code is in `MoveNext`). When an operation cannot yet be represented faithfully in C#, the exporter emits an explicit `NotSupportedException` rather than silently substituting a value or an undefined native function call. Those methods may compile but will stop if execution reaches that operation; this is a visible reconstruction gap, not recovered behaviour.
- **Pseudo C**: a generator that works from the disassembly of any function. It does not need metadata. The first line says it is best effort. Native argument and return types use register classes and inferred use-site evidence; unresolved types fall back conservatively. IL2CPP methods sharing one native address retain alternate names, and ambiguous shared generic instantiations are not assigned an arbitrary signature.
- **Assembly**: the arm64-v8a disassembly with address, bytes, mnemonic, operands, and comments. Branch targets and calls can be followed with Enter.
- **Graph**: the control-flow graph. See below.

## Type and script views

- A type view shows one type as **C#** or **C++**. Two toggles control **Method bodies** and **Offsets & addresses**.
- A script view shows the recovered C# and the C++ for a script side by side, with the same stack button and an export button.

## Disassembly

Right-click an instruction, or use the key:

| Action | Key |
|---|---|
| Add or edit a comment | `;` |
| Rename function | F2 |
| Toggle bookmark | Ctrl+B |
| Follow branch or call | Enter |
| Show cross-references | X |
| Control flow graph | Ctrl+Shift+G |
| Patch instruction | Ctrl+P |
| Replace with NOP | context menu |
| Copy address, copy instruction | context menu |

Back and Forward (Alt+Left and Alt+Right, or the mouse buttons) walk the navigation history.

Pseudo C is best-effort native reconstruction, not recovered original C# source. Direct calls use symbol or IL2CPP display names when available. Call arguments show string literals and small integer constants when a bounded straight-line register trace can prove their values; unresolved arguments remain register expressions.

## Hex view

Opened from a section, segment, patch, or string, or when you jump to an address that is not in a function. Each row shows the file offset, the virtual address, 16 bytes, and the ASCII text. Right-click a row to patch bytes or copy the row.

## Control-flow graph

Drawn from the basic blocks of one function. Edge colors: green for taken, red for fall-through, blue for jump, and purple dashed for an inferred switch case. The graph has zoom buttons and a Fit button. **Analysis > Export CFG as DOT** writes a Graphviz `.dot` file.

## Cross-references

The cross-references panel (View menu, on by default) shows what refers to the selected address, and what it refers to. Each row has an address, a kind (Call, Jump, or Data), and a description. Double-click a row to go there. References are built when the file is loaded, and again after a patch or after metadata is attached. The native string pass also links detected strings to AArch64 call sites when it can conservatively trace their pointers through common register operations and static pointer loads. It is bounded straight-line analysis, not a full control-flow dataflow pass; dynamically decrypted strings and unresolved runtime pointers are not reconstructed.

## Renames and comments

- Rename a function with F2. The name is saved in the project by the function's original name. Renames show up in the search index.
- Add a comment to an instruction with `;`. Comments are saved by address.
- Bookmarks are saved with a label. They show in the Binary tab.

Renames, comments, bookmarks, and patches are kept in memory until you save a project.

## Patching

- **Patch instruction** takes arm64-v8a assembly or hex bytes. A preview shows the bytes before you accept. If the text cannot be assembled, the dialog says why and does not let you accept.
- **Replace with NOP** writes a NOP at the instruction.
- **Hex view > Patch bytes** writes raw bytes.
- Patches change the copy in memory. The file you opened is not changed. **Tools > Export Patched .so** (Ctrl+E) writes the patched bytes to a file you choose. **Tools > Revert All Patches** undoes every patch.
- Patches are stored in the project with the original and the replacement bytes.

## Console

**View > Console** (Ctrl+`) opens a C# console on Roslyn scripting. It keeps state between lines. These are available in it:

| Name | What it does |
|---|---|
| `Image` | The loaded `BinaryImage`. |
| `Fn(name)` or `Fn(address)` | Finds a function. |
| `Disasm(function)` | Returns its instructions. |
| `Pseudo(function)` | Returns its pseudo C. |
| `XRefsTo(address)` | Returns the references to an address. |
| `FindStrings(text)` | Finds strings that contain the text. |
| `Print(value)` | Writes a line to the console. |

**Tools > Run Script** runs a `.csx` or `.cs` file in the same engine. Scripts run with your user rights and have the full .NET library. Run only scripts you have read.

## Search and navigation

- **Go to Anything** (Ctrl+P), **Command Palette** (Ctrl+Shift+P), and **Jump to Address** (Ctrl+G).
- **Search Everything** (Ctrl+Shift+F) searches symbols, strings, instructions, and comments. The index is built in the background after a file loads. For files with more than 24 MB of executable code, instructions are not indexed.
- **View > Imports & Exports** (Ctrl+Shift+I) lists the imports and exports with a filter.

## Anti-cheat scan

**IL2CPP > Scan for Anti-Cheat Checks** decompiles the types and searches the result for these signals:

- quitting the process, such as `Application.Quit`
- file and folder checks for tools such as Frida, BepInEx, or Game Guardian
- debugger checks
- root checks
- emulator checks
- speed-hack checks on `Time.timeScale`
- signature and integrity checks
- overlay checks
- Discord and Telegram webhook alerts

The results open in a tab. Double-click a row to open the method. **Export Report** saves a Markdown file. The scan finds code patterns. It is a lead to review and not proof of anything. It does not run the app.

## Metadata repair and deobfuscation

**IL2CPP > Deobfuscate BeeByte / Mfuscator Metadata** and the Deobfuscate button ask for a `global-metadata.dat`. The file is repaired in memory, then attached. **Save Repaired global-metadata.dat** writes the repaired bytes to a file you choose. If a file is encrypted, it must be decrypted first. CPPSpy does not decrypt it.

## Build report

**IL2CPP > Export Build Report (Markdown)** writes a table of the build: binary size, metadata version, number of assemblies, type counts by kind (classes, structs, interfaces, enums), methods with code, and a per-assembly section.

## Export

All exports ask where to write. Nothing is written without a save dialog or a folder choice. The IL2CPP menu has:

| Export | File | Contents |
|---|---|---|
| C# Dump | `dump.cs` | All types and members from the metadata, with offsets. |
| script.json (Il2CppDumper) | `script.json` | Method names and addresses in the Il2CppDumper layout. |
| Names for IDA (Python) | `il2cpp_names_ida.py` | A script that sets names in IDA. |
| Names for Ghidra (Python) | `il2cpp_names_ghidra.py` | A script that sets names in Ghidra. |
| All Scripts or selected scripts | One `.cs` and one `.cpp` per script | Recovered C# and C++, with or without method bodies. |
| Unity Scripts (Assets) | `Assets/CppSpy/Generated` | C# files, an assembly definition, an export manifest, and a syntax report for importing into a Unity project. |
| Build report | `build-report.md` | See above. |

The IDA and Ghidra files are scripts. CPPSpy does not run them.


### Unity script export and C# validation

**Export Unity Scripts (Assets)** writes the selected metadata types under the chosen Unity `Assets` folder in `CppSpy/Generated`. It creates a dedicated assembly definition, a file manifest, a README, and a report. Nested types are kept with their outer type so the exported files retain valid type nesting.

CPPSpy parses every generated C# file and records syntax errors with file and line locations. This is syntax validation only; it does not perform Unity semantic compilation or resolve missing project/package assemblies. When method bodies are requested, unrecovered methods and unsupported native operations emit explicit `NotSupportedException` paths instead of silently appearing to work. Methods marked extern remain declarations without bodies. If method bodies are not requested, generated bodies are intentionally empty placeholders.

## Projects

A project is a `.cppspy` file. It is a SQLite database with these tables: `meta`, `annotations` (comments), `renames`, `bookmarks`, and `patches`. `meta` holds the binary path, the SHA-256 of the binary, the architecture, the creation time, and the metadata path.

- **Save Project** (Ctrl+S) and **Save Project As** write it. The default name is `<file>.cppspy`, next to the opened file.
- Until you save, edits live in memory. Closing with unsaved edits asks first.
- A project does not contain the binary. If the binary has moved, the app asks you to locate it.
- If the SHA-256 of the binary differs from the project, the app warns that addresses may not line up and asks before it loads the project.

## Appearance

The Theme menu has Follow System, Light, and Dark. The app has premade background themes. A wallpaper can be chosen from your files (`.jpg`, `.png`, `.bmp`, or `.mp4`). The app reads the file where it is and does not copy it. The first run shows a note where you can pick a theme, choose a picture, and give a rating from one to five stars. The rating is stored in the settings file. See [PRIVACY.md](PRIVACY.md).

## Updates

- **Automatic check.** When CPPSpy starts, it compares the hash of the running `CppSpy.exe` with the hash that the latest release lists for `CppSpy.exe`. If they differ, a popup appears in the middle of the window.
- **The popup.** It shows the new version, the version you have, and the release's update log. **Update** downloads the new `CppSpy.exe`, checks it against the published hash, replaces the running file, and starts the new one. **Later** hides the popup. It does not come back for that release.
- **Help > Check for updates** checks now and reports if the check cannot run or if you already have the latest version.
- **Help > Check for updates on start** turns the automatic check off or on.
- The automatic check fails silently when GitHub cannot be reached. The manual check shows a message.
- See [PRIVACY](PRIVACY.md) for exactly what is sent.

## Announcements

- **Watching.** While CPPSpy is open, it checks `docs/Announcements.md` on the `main` branch at start and then about every 10 seconds. When the content changes, a popup shows it. The first check records the current content without a popup, so a new install does not show old news.
- **The popup.** The file is Markdown: headings, bold and italic text, lists, tables, code, and links. Images are not loaded; each shows as a link to its address. Only `https` links open, and only when you press them. Closing the popup records that content, so it is not shown again until the file changes.
- **Help > Announcements...** shows the current file once, and does not change what the watch remembers.
- **Help > Watch for announcements** turns the watch off or on.
- The file is `docs/Announcements.md`. [CONTRIBUTING](../CONTRIBUTING.md#announcements) says how to publish one.
- An edit reaches an open copy of CPPSpy within about ten seconds of the push.
- See [PRIVACY](PRIVACY.md) for exactly what is sent.


### Registration validation

Generic method registration is resolved by checking candidate pointer arrays against every generic-method table row: method-spec indices, generic method pointer indices, invoker indices, and executable targets must agree. The row stride is selected from the validated 12-byte or 16-byte layout. If more than one candidate remains valid, CPPSpy leaves generic-method pointer resolution unavailable rather than selecting an array based only on its size. Per-assembly method pointers are still resolved independently.
