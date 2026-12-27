# Features

This file describes each part of the window. For each one it says what it shows and where the data comes from. It says what a feature does not do where that matters.

CPPSpy reads arm64-v8a Android `.so` files, and `.apk`, `.aab`, `.xapk`, `.apks` and `.apkm` files that contain them. x86_64 libraries open for types, strings and dumps only. The Types, Scripts, and Secrets-from-metadata features need Unity IL2CPP metadata. Without it, the Types and Scripts tabs are empty and the native features still work. See [PLATFORM.md](PLATFORM.md).

## Opening a file

- **File > Open Library or APK** opens a `.so`, or an `.apk`, `.aab`, `.xapk`, `.apks` or `.apkm`. Split APKs, OBB files and zips inside are searched too. A 64-bit library outside the usual `lib` folders, such as one a mod menu keeps in `assets/payload.zip`, is found by its contents. **Open Project** opens a `.cppspy` file. **Open Recent** keeps the last 12 paths.
- From an archive, the app lists the `arm64-v8a` and `x86_64` `.so` files. It opens `libil2cpp.so` by default, or the only library if there is one. If there are several to choose from, you pick one.
- For a plain `.so`, a sibling `<file>.cppspy` is loaded if it is there.
- For IL2CPP libraries, `global-metadata.dat` is read from the archive, from the path saved in the project, or from a nearby folder. If it is not found or cannot be read, a message says why; use **File > Load global-metadata.dat**.

## Sidebar tabs

The sidebar has a filter box (Ctrl+L). Alt+1 to Alt+5 switch between Functions, Types, Strings, Binary, and Scripts. The counts show under the list. Long lists are split into pages of 1000. Enter in the filter opens the first match and Down moves into the list. Shift+Up and Shift+Down extend the selection, Escape clears it, Ctrl+C copies the selected names, and Ctrl+A selects every visible row. The Functions filter accepts `0x` addresses, and the Binary filter searches every entry of the Binary tab.

| Tab | What it shows | Needs metadata |
|---|---|---|
| Types | Every IL2CPP type, grouped by assembly and namespace, with its members. Opens a type view. Shift-click or Ctrl-click to select several classes, then right-click and choose Export As... | Yes |
| Scripts | The top-level types of each assembly as `.cs` files. Compiler-generated types are left out. Opens a script view. Shift-click or Ctrl-click to select several, then right-click and choose Export As... | Yes |
| Functions | All functions found in the file. Groups: Managed methods, Generic instantiations, Runtime and exported functions (or Named functions), Unnamed functions, and Imports (PLT stubs). | Only for the managed groups |
| Strings | Managed string literals from the metadata, and the strings found in the binary. | Only for the literals |
| Binary | Sections, Segments, Imports, Exports, Libraries, JNI entries and signature strings, Bookmarks, and Patches. | No |
| Secrets | Strings that match a rule for a leaked key or webhook. See below. | No |

The Secrets tab shows findings from a scan that runs the first time you open it. The scan reads the managed literals and the binary strings. The rules are:

| Rule | Severity |
|---|---|
| Discord webhook, Slack webhook, Slack token, AWS access key, Google/Firebase API key, Stripe key, private key | High |
| JSON Web Token, URL with "webhook" in it | Medium |

The scan only matches text. It does not contact any of the services. A match is a lead, not proof that a key is valid.

Right-click in a tab to copy a name or an address, to expand or collapse a level, or to open an item.

## Function views

A function opens in a tab with a row of view buttons: **C#**, **C++**, **Pseudo C**, **Assembly**, and **Graph**. You can show several at once. The stack button next to them switches the layout between side by side and stacked. The export button saves the shown text to a file you choose.

- **C#** and **C++**: decompiled source for IL2CPP managed methods. For other functions, the C# view is code lifted from machine code. See the decompiler layers in [ARCHITECTURE.md](ARCHITECTURE.md). The result is a best effort. Some methods are shown as a stub: very large methods in a type view (open them alone), delegate boilerplate, and async methods (the code is in `MoveNext`).
- **Pseudo C**: a generator that works from the disassembly of any function. It does not need metadata. The first line says it is best effort. Argument counts and types are guesses.
- **Assembly**: the arm64-v8a disassembly with address, bytes, mnemonic, operands, and comments. Branch targets and calls can be followed with Enter.
- **Graph**: the control-flow graph. See below.

## Type and script views

- A type view shows one type as **C#** or **C++**. Two toggles control **Method bodies** and **Offsets & addresses**.
- A script view shows the recovered C# and the C++ for a script side by side, with the same stack button and an export button.
- Recovered C# is tidied for reading: obfuscator attributes such as `[RequiredByNativeCode]` are hidden, `Object.op_Implicit(x)` reads as `x`, bool toggles read as `b = !b`, the implicit `base()` call and needless `return;` lines are left out, and `this.` is left out when no local or parameter has the same name, adding a handler to a delegate field reads `x.F += Handler;`, enum locals compare with enum members, a struct rebuilt from one value is that value, and auto-property backing fields read as the property.
- Recovered C# also rebuilds common source shapes from IL2CPP output: inlined `List<T>.Add` and `Clear` become method calls and `_size` reads become `Count`, cached lambdas appear inline or as method groups, field-by-field setup after `new` becomes an object initializer, temporaries used once are folded into the statement that uses them, and trailing arguments equal to their default are left out. The C++ view is not changed by these rewrites.
- Counted array loops are written as `for` and `foreach` statements. Attributes, constructors and closure fields that the compiler or an obfuscator added, and that never appear in source, are hidden. Loops that really read one fixed element forever are kept as written.
- `foreach` loops are rebuilt from IL2CPP code, including loops wrapped in the C++ landing pad IL2CPP uses for a C# `finally`: the enumerator, its `MoveNext`/`Current` loop and its `Dispose` collapse into `foreach (T item in source)`. Other `finally` blocks from the same mechanism are shown as `try`/`finally`, or as a `catch` that throws again when the cleanup code is not repeated after the try. Pads that do more than run the cleanup and rethrow are kept as they are.
- Conditions written in source as `a || b || c` or `a && b && c` are rebuilt from the separate checks IL2CPP emits for them, instead of `goto` lines that jump into the last check.
- Calls are written with the syntax source code uses: indexers as `a[i]` and `a[i] = value`, conversion operators as casts, extension methods as `value.Method(...)`, and generic methods without type arguments when C# can infer them.
- Fewer `goto` statements: short blocks that return and short tails shared by two branches are copied into each path, and `while (true)` loops that test at the end test their exit first, so more enumerator loops become `foreach`.
- Values are written with the types source code most likely used: shift counts without casts, combined flag enum values as `A | B`, `float.MaxValue` and similar names for limits, unsigned logical shifts, and `int` for loop counters bounded by an array length.
- Locals are named from what they hold: generic types give their plain name (`list`), foreach and array elements take the element class name, `out` and `ref` arguments take the parameter name, and operator method names and `Internal_` prefixes are never used. A local that would hide a property gets a number suffix.
- Shorter source forms are used where they fit exactly: `+` for string concatenation, `++` and `+=` for updates, `??` for null-or-value, one ternary for an `if`/`else` that yields one value on each side, and `new X(...)` for allocations. Unused IL2CPP class-init helper calls are removed.
- An `if`/`else if` chain that tests one variable against three or more different numbers or string literals is shown as a `switch` statement. Chains with a `break`, `goto` or repeated value stay as they are.
- C# scripting: "Edit script..." on a type, "Hook with C#..." on a method and "New script..." in the Hooks menu open a script editor with live error checking. Applying compiles the C# to ARM64 against the game's own classes and patches it in as a hook; Prefix and Postfix hooks run around the original, and `Original(...)` calls it from a Replace body. Hook files keep the C# source and compile it again on load. Edit script compares your text with the class's recovered C#: only methods whose body you changed are checked, compiled and hooked, unchanged methods are ignored even if they would not compile, and an untouched class shows "no changes". Float and double `%` call the game's own `fmod`. `out var`, `out _`, `is T name` patterns, `_ =` discards, `lock` (with a warning, as nothing is locked) and `using` bind; `try`/`catch`/`finally`, and so `using`, are still refused at compile time, because compiled code has no unwind data. A `CppSpy.Unsupported("...")` placeholder in recovered code shows its message as the error. Scripts can use any text, the game's constants and its enum members. Operators and conversion operators that game types define, such as `Vector3` maths and a Unity object used as a `bool`, call those methods. Interface calls, overloaded methods and nested types the game never referenced are found at runtime. Unity's generic `GetComponent<T>()`-style calls use the `Type` overload when the game has no instance for `T`. Double-clicking a C# method hook in the Hooks tab opens its script. Nothing here has been run on a device.
- `Math`, `MathF` and `Mathf` functions such as Abs, Min, Max, Sqrt, Floor, Round, Clamp and Lerp compile to ARM64 instructions in scripts, so they work even when the game stripped those methods. Scripts can also leave out optional arguments, pass named arguments and declare const locals.
- The script editor completes names from the open game (Ctrl+Space), shows the parameters of the method being called (Ctrl+Shift+Space), and underlines errors where they are. F8 goes to the next error. Completion also matches the first letter of each word, so `gc` finds GetComponent. Hovering a name shows its type or its method overloads.
- Script errors have fix buttons in the error list, and clicking an underlined word (or Ctrl+.) shows the same fixes. **Fix all** applies every clear one. A fix is only offered if the script compiles with fewer errors after it, or gets one step further.
- The script editor marks changed lines in the margin, folds blocks, and has find (Ctrl+F), go to line (Ctrl+G) and comment lines (Ctrl+/). Ctrl+S applies the script in the background. It outlines the matching bracket, shades the uses of the name under the cursor (Ctrl+Shift+Up and Ctrl+Shift+Down jump between them), closes brackets as you type, and has Ctrl+D to duplicate lines, Ctrl+Shift+K to delete them and Alt+Up and Alt+Down to move them.
- New C# scripts can add classes to the game: a class derived from a game class such as MonoBehaviour, with fields and methods, is compiled, registered in global-metadata.dat and libil2cpp.so, added to ScriptingAssemblies.json, and saved with Save to APK. New classes can have static fields, and `ref`/`out` parameters when the game already has the by-reference type. Libraries with RELR or Android packed relocations are accepted when they also have a plain relocation table, and refused otherwise. Nothing here has been run on a device.
- Typed catch handlers are rebuilt from IL2CPP's C++ landing pads, so `try { ... } catch (Exception exception) { ... }` and bare `catch { ... }` read as in source, including the `try`/`catch` around an async method body. Pads that check more than one type, or whose values are still used elsewhere, stay as they were.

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

## Hex view

Opened from a section, segment, patch, or string, or when you jump to an address that is not in a function. Each row shows the file offset, the virtual address, 16 bytes, and the ASCII text. Right-click a row to patch bytes or copy the row.

## Control-flow graph

Drawn from the basic blocks of one function. Edge colors: green for taken, red for fall-through, blue for jump, and purple dashed for an inferred switch case. The graph has zoom buttons and a Fit button.

## Cross-references

The cross-references panel (View menu, on by default) shows what refers to the selected address, and what it refers to. Each row has an address, a kind (Call, Jump, or Data), and a description. Double-click a row to go there. References are built when the file is loaded, and again after a patch or after metadata is attached.

The Call, Jump and Data toggles in the panel header hide references of that kind in both lists, and the headers show how many are shown of the total. Enter on a selected row goes to its address, as double-click does.

## Renames and comments

- Rename a function with F2. The name is saved in the project by the function's original name. Renames show up in the search index.
- **Analysis > Suggest Field Names...** proposes names for fields whose names are obfuscated, from the name of the field's type, with a number added when two would clash. You tick the ones to apply. Applying is one undo step, and the names are saved in the project. Hook files use the shown names, so apply the same names in each build you port hooks between.
- Add a comment to an instruction with `;`. Comments are saved by address.
- Add a note to a type, script, method, field or property from its right-click menu in the sidebar (**Note...**). Notes are saved in the project by name and listed in a **Notes** group at the top of the Types tab. An empty note removes it.
- Bookmarks are saved with a label. They show in the Binary tab.
- **Package files** in the Binary tab lists every file in the open package, including files inside nested zips up to 256 MB. Click a text file to read it, up to 16 MB. Very long lines are broken up to keep scrolling fast. Right-click a file to save an exact copy.

Renames, comments, bookmarks, and patches are kept in memory until you save a project.

Local variables in decompiled C# can be renamed: right-click one and choose **Rename Variable**, or press N. The name is saved in the project. An empty name restores the original. Parameters can be renamed the same way, in C# and C++ views. Exports keep the original names.

## Patching

- **Patch instruction** takes arm64-v8a assembly or hex bytes. A preview shows the bytes before you accept. If the text cannot be assembled, the dialog says why and does not let you accept. The assembler covers most of the instructions games use: integer, floating point, SIMD and vector maths, loads and stores of every common form, branches and system instructions. It is not the whole instruction set. An operand an instruction does not take is refused. Vector compares and shifts, `cnt`, `uaddlv`, `rev64`, and `ld1` and `st1` with one to four registers are covered too.
- **Replace with NOP** writes a NOP at the instruction.
- **Hex view > Patch bytes** writes raw bytes.
- **Revert patch** on a patch in the Binary tab undoes only that patch. A patch that belongs to a hook is undone by turning the hook off.
- Patches cannot overlap. A patch that covers bytes of another patch is refused. Patching the same range again replaces that patch and keeps the file's original bytes for the revert.
- **Hook** in the sidebar, from the right-click menu of a method, property, field, class, script or string literal:
  - **Return value or skip** on a method returns a fixed value: true or false, a whole number (0x hex works, and it must fit the return type), a float, an enum member name, or null. For a struct of up to four floats or doubles, such as Vector3 or Color, type the numbers in order: `1, 0.5, 0`. Leave the value empty to skip the body and return the default. Void methods are skipped. Running it again on a hooked method shows the current value and replaces the hook.
  - **Multiply return value** on a method runs the original and multiplies what it returns. int and long returns take a whole number, or one over a whole number such as 0.5 or 0.25. float and double returns take any number. Enums and bools are refused.
  - **Set argument** on a method forces one parameter to a value, then runs the original. Parameters are numbered from 0, and `this` is not counted. It takes bool, whole numbers, floats, enum member names and null. Methods with struct parameters or more than eight integer or float parameters are refused. Multiply return value and Set argument use the same new code space as custom hooks, so only one of them can be on a method at a time.
  - **Custom hook (asm)** on a method runs your arm64 assembly instead of the method. `bl {original}` calls the original method, and `{method}` is its address. Save x30 around that call and end with `ret`.
  - **Edit code (asm)** on a method opens its arm64 listing, with a label (`loc_XXXX`) at each place the method jumps to and comments for the calls. You can add and remove lines: jumps use the labels, so they still go to the right place. Errors name the line and show while you type. Code that fits is written in place and padded with NOPs. Longer code goes into a new part of the library, up to 256 instructions, and the method jumps to it. That code must end in `ret`, a jump, a call or `brk`. Lines the assembler cannot write stay as `.inst 0x<hex>` words. In a method with try and catch blocks, adding or removing lines can break exception handling, because the library's unwind data is not changed.
  - **Lock value** on a property makes its getter always return the value and makes its setter do nothing. On a field it replaces the reads of the field and removes its writes in every method that uses the field. The field's reads and writes must be indexed first (Analysis > Index Field Reads and Writes). The lock matches loads and stores by offset in those methods, so another field at the same offset in one of them is locked too. Loads and stores through the stack pointer are left alone, and unscaled loads and stores (`ldur`, `stur`) are matched too. A pair store (`stp`) that writes the field and a neighbour becomes a single store of the neighbour, so the other value is still written. A paired load (`ldp`) that reads the field is not changed, and the hook's detail says how many were left. On a static field, each indexed read and write is changed, and the lock is refused if one of them cannot be.
  - **Disable script** on a class or script makes each of its methods that has its own code return a default value.
  - **Disable Unity callbacks** on a class or script stops only the Unity messages you name (Update, FixedUpdate, OnTriggerEnter and others). The default is Update, LateUpdate, FixedUpdate and OnGUI.
  - **Block calls** on a method replaces each direct `bl` call to it with one instruction: a `nop` for void methods, or a return value. Whole numbers must be ones a single instruction can load: -65536 to 65535, or a value with one non-zero 16-bit part such as 0x10000. Floats must be 0 or fit an `fmov` immediate. The method is not changed, so this also works when its code is shared. Tail calls (`b`) to a void method become a return. Other tail calls are left alone and counted in the hook's detail.
  - **Replace string** on a string literal changes every use of that literal. Export > Export Patched global-metadata.dat writes the replaced strings.
- **Hooks tab** in the sidebar lists every hook in the project. **Remove hook** undoes one. **Turn hook off** puts the original bytes back but keeps the hook in the list, marked (off), and **Turn hook on** applies it again. Hooks > Turn Hook On or Off does the same for the selected hook. Hooks that are off are left out of hook files and exports. Double-click a hook to open the method, class, field or string it changes.
- **Hooks > Hook Methods by Name...** hooks every method whose name matches a pattern, such as `get_Is*Premium*`. `*` matches any text and `?` one character, and case is ignored. Put a dot in the pattern to match the class too, as in `*.Player.get_Health`. The matches are listed before anything changes, and a pattern that matches more than 500 methods is refused. Each match gets the same return value. Methods that share code with other methods are skipped.
- Hooks are stored in the project. Export Patched .so writes custom hook code into a new segment of the file.
- **Hooks > Export Hooked Game Files...** writes the patched library and, when metadata is loaded, the patched `global-metadata.dat` into one folder, under their original names.
- **Hooks > Check Hook File...** reports which hooks in a file would apply to the open build, without changing the project.
- **Hooks > Export Frida Script...** writes a `.js` file that applies the hooks' bytes in the running game with Frida, so the game files are not replaced. It waits for the library to load, then writes each patch at the library's base address plus its offset. String replacements and custom asm hooks are not included, because they need the exported game files. Skipped hooks are listed at the top of the script.
- **Hooks > Save Hooks...** writes the project's hooks to a `.hooks.json` file. **Load Hooks...** applies such a file to the open build. Hooks are found by name: methods by class, name and parameter types; properties and fields by class and name; scripts by class; strings by their original text. So a hook file made for one version of a game can be loaded into an update. A hook the project already has for the same target is replaced, and it is put back if the new value cannot be applied. Edited code (asm) is tied to its build and is not saved. Hooks that cannot be applied are listed with the reason.
- **Hooks > Load Hooks from Older Build...** also asks for the build the hook file was made for (a project, APK or `libil2cpp.so`). Hooks that match by name are applied as usual. The others are found by matching that build's classes and methods with the open build, as **Match with Another Build** does, so they survive obfuscated names that change between updates. Field and property hooks only follow their class; the member name must stay the same.
- Patches change the copy in memory. The file you opened is not changed. **Export > Export Patched .so** (Ctrl+E) writes the patched bytes to a file you choose. **Edit > Revert All Patches** undoes every patch.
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

**Analysis > Run Script** runs a `.csx` or `.cs` file in the same engine. Scripts run with your user rights and have the full .NET library. Run only scripts you have read.

## Search and navigation

- **Go to Anything** (Ctrl+P) ranks exact names first, then names that start with the text, then word starts, other matches, camel-case initials (`PH` finds `PlayerHealth`) and letters in order with gaps. With an empty box it lists the last 30 items opened from it.
- **Navigate > Find Uses of Value...** lists the code that uses a number (`5649`, `0x1611`, `-1`), a float (`1611f`), a quoted string, or a field or method by name, in a results tab. Double-click a row to go there. Numbers and floats are found when the code loads them with MOV, MOVZ or MOVN and MOVK, FMOV, or from a literal pool, also when a float is loaded through an integer register. Values built from three or more instructions or with ADRP are not found. Field reads and writes need Analysis > Index Field Reads and Writes first.
- **Command Palette** (Ctrl+Shift+P), and **Jump to Address** (Ctrl+G).
- **Analysis > Find in Decompiled Code** decompiles every method and lists the lines that contain the text, up to 1,000. It can be cancelled. Each search repeats the work.
- **Edit > Undo** and **Redo** (Ctrl+Z, Ctrl+Y) cover the last 100 renames, comments and bookmarks. Patches and hooks are not included.
- **Analysis > Call Graph** lists the callers and callees of the current function, two levels each way and up to 300 functions.
- **Search Everything** (Ctrl+Shift+F) searches symbols, strings, instructions, and comments. The index of symbols, strings and comments is built in the background after a file loads. Instructions are not indexed: the code is scanned when you search, for libraries of any size, so patched instructions are found too. Other matches are listed first while the scan runs.
- **View > Imports & Exports** (Ctrl+Shift+I) lists the imports and exports with a filter.

## Type hierarchy

**Analysis > Type Hierarchy**, or **Type Hierarchy** in the sidebar's right-click menu, opens a tree for a type or method: its base classes and interfaces, the types that derive from it or implement it, and the overrides and implementations of a method. Double-click an entry to open it.

## Unity assets

**Assets > Browse Unity Assets** lists the objects in the Unity asset files of the open package. If a plain library is open, you pick an asset file. It reads UnityFS bundles with LZ4 or LZMA compression and serialized files of formats 17 to 22, joined if they are split. Large bundles are read in parts.

- The buttons at the top show pictures, sounds, models, text, scripts, scenes or everything. Pictures show as a grid of thumbnails with a size slider. Filter by text, type, file and size. Ctrl+F goes to the filter.
- **Pictures:** zoom with the mouse wheel and drag to move. Show single channels, mip levels, cubemap faces or normal maps, read the colour under the mouse, copy, and save as PNG, JPG or TGA. Sprites are cut out of their texture.
- **Sounds and videos:** play, pause, seek, loop and change the volume. Space plays and pauses, the arrow keys seek, and Page Up and Page Down go to the previous and next sound. Save sounds as WAV or OGG.
- **Models:** drag to turn, right-drag to move and use the wheel to zoom. Wireframe, normals, skeleton, lighting and background can be changed. Select a game object to see all of its parts.
- **Other objects** show their values. Materials, animations, animator controllers, physics materials and tags have their own views. Values of a game script are decoded with the game's own types. This needs metadata version 29 or later. If the data does not fit the type, decoding stops with a note.
- **hierarchy** opens the game objects of the selected object's file as a tree. **references** lists the objects in the same file that refer to it.
- **export** writes the selected objects, or everything that is shown, as pictures, sounds, models (OBJ) and fonts, as JSON, or as raw data. Right-click a model, object or scene to export it as glTF (`.glb`) with materials, textures and bones.
- Right-click to replace a texture with a picture, a sound with a WAV, or an object with a file, or to edit a text asset or the values of a script. **changes** lists what you changed, with undo. **Save as New APK** writes a copy of the package and leaves the original alone. Sign the copy with another tool before you install it. It has not been tested in a running game.
- Right-click a class in the sidebar and choose **Find Assets That Use This** to list its objects.

**Browse Scenes** lists the scenes of the game by name. Open one to see its objects as a tree with a search box. The inspector shows each component with its values and follows references.

**Find in Unity Assets** searches names, text, script values and bytes. **Strings in Unity Assets** lists all readable text, with a filter for webhooks and keys, and CSV export. **Size and Duplicates Report** shows which assets take the most space.

**Assets > Compare Unity Assets with Another Build...** compares the open package with another APK or asset file. Each object is listed as changed, added, removed or unchanged, and the list can be filtered and exported as CSV. Objects are matched by type, name and order within their type, and an object is changed when its size or bytes differ. Objects without names can be paired wrongly when one is added or removed earlier in the same type. Objects that cannot be read count as changed.

HDR ASTC blocks, 3D textures from Unity 6 and meshes from before Unity 2018 are not decoded. Crunched textures and texture arrays have not been tested on a real file.

## Android manifest

**File > Show Android Manifest** shows the package, versions, permissions and components of an APK, with the whole manifest as XML below them. **Save XML** writes the XML to a file. Colours, sizes and resource references are shown readably, stripped attribute names are restored from the resource map, and the manifest of an `.xapk` or `.apks` is read from its `base.apk`. The summary says whether the app is debuggable.

## Anti-cheat scan

**Analysis > Scan for Anti-Cheat Checks** finds the methods that could contain one of these signals, decompiles those, and searches the result. Declarations are searched in every type. If a method cannot be decompiled within 10 seconds, its machine code is checked for the same signals, and those findings say so. **Cancel** in the status bar stops the scan. The signals are:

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

**File > Load global-metadata.dat** repairs a file with a scrambled header or string table in memory, then attaches it. This covers metadata versions 29 and 31. **Export > Save Repaired global-metadata.dat** writes the repaired file. CPPSpy reads the result back before it reports success. If a part could not be rebuilt, the message names it. The command is available only when the open file was repaired. If the whole file is XOR-encrypted with a repeating key of up to 8 bytes, CPPSpy finds the key from the header and decrypts it in memory. Export Patched global-metadata.dat encrypts the result again with the same key. If a file is encrypted in another way, it must be decrypted first.

## Export

All exports ask where to write. Nothing is written without a save dialog or a folder choice. The patched library, the metadata files, hook files and the Frida script cannot be saved over a file that is open. The Export menu has:

| Export | File | Contents |
|---|---|---|
| C# dump | `dump.cs` | All types and members from the metadata, with offsets. |
| il2cpp.h (C Structs) | `il2cpp.h` | Each type as a C struct with its fields at their offsets, plus a static-fields struct. |
| All Scripts, or selected scripts and classes | One `.cs` per type in a `c#` folder, one `.cpp` in a `cpp` folder, or both | Recovered C#, C++ or both, with or without method bodies, and with or without offsets. |
| Unity Scripts (Assets) | `Assets/CppSpy/Generated/`, one `.cs` per script | Recovered C# sorted into namespace folders, with an assembly definition and a syntax report. Code that could not be recovered becomes `throw new NotSupportedException(...)` so the files parse. |
| Dummy DLLs, Normal DLLs | One `.dll` per assembly | Types and members for other tools, without or with recovered method code. |
| String literals | `string-literals.csv` | Every string literal in the metadata. |
| Secrets report | `secrets-report.txt` | The findings of the Secrets tab, with the secrets in full. |
| Patched .so | The library | The library with your patches and hooks. |
| Patched global-metadata.dat | The metadata | The metadata with your replaced strings. |
| Repaired global-metadata.dat | The metadata | The metadata after repair. See above. |

**Analysis > Copy Byte Signature** makes a unique, rebuild-tolerant byte pattern for the current function and copies it to the clipboard, and **Navigate > Find Byte Pattern** finds a pattern with ?? wildcards in the executable code and jumps to the match.

Export DLLs names each file after its assembly. Characters that are not safe in a file name become `_`, and repeated names get `_2`, `_3` and so on.

Member and parameter names that are C# keywords are written with `@` in front.

Unity Scripts checks every file with the C# parser and lists the syntax errors it finds. It does not compile the files, so missing references only show up in the Unity Editor.

## Find Usages

Right-click a method, field, type, property, event or string literal in the sidebar and choose **Find Usages**. A tab lists each place that calls, references, reads or writes it, with the function it is in. Double-click a row to go there. Field reads and writes appear after **Analysis > Index Field Reads and Writes**, which decompiles every method once. The index lasts until the binary is closed.

## Match with another build

**Analysis > Match Methods with Another Build** opens a second build (a project, an APK or a library, with its metadata), pairs its types and methods with the open build, and shows how many matched and how. If you apply the match, names that differ are taken from the other build, and its function renames and comments are copied to the matching functions. Matches are structural, so check the ones you rely on.

## Compare with another build

**Analysis > Compare with Another Build** opens an older build and lists what was added, removed or changed in the open one: types, methods, fields with their types and constant values, and strings. Methods are compared by their machine code, ignoring addresses that moved, and by the methods, types, strings and constants they use. Select a row to see the recovered C# of both builds side by side, or double-click to open it. A method can be listed although its C# is the same, for example because a field moved; the view says so. **Export Report** writes the list as Markdown.

## Command line

`CppSpy.exe dump <file> --out <folder>` opens a library or package and writes dumps without showing the window. `--formats` picks from `cs`, `header`, `dlls` and `strings`, `--metadata` names a `global-metadata.dat`, and `--force` replaces files that exist. The exit code is 0 for success, 1 for a failure and 2 for wrong arguments. `<command> --help` prints the help, and an option given twice is refused. Options also take `--name=value`, a mistyped command or option suggests the closest one, and Ctrl+C stops a running command. In `cmd`, use `start /wait` to wait for it.

Give `dump` a folder instead of a file to dump every `.apk`, `.aab`, `.xapk` and `.so` in it, each into `--out\<file name>`. A failed file does not stop the rest, and it prints how many were dumped. `--metadata` cannot be used with a folder.

`CppSpy.exe info` prints a short summary of a binary and its IL2CPP metadata, and `CppSpy.exe find` lists types, methods, fields and string literals whose names match a wildcard pattern such as get_Is* or *Player.Jump, with method RVAs and field offsets, one line per hit.

`CppSpy.exe run <input> <script.csx>` runs a C# script with the console's names (`Image`, `Fn`, `Disasm`, `Pseudo`, `XRefsTo`, `FindStrings`, `Print`) and prints what it prints when it ends. `--metadata` names a `global-metadata.dat`. The exit code is 1 when the script does not compile or throws.
`CppSpy.exe save-apk <input.apk> --out <new.apk> [--library <file>] [--metadata <file>]` writes a new APK with the given libil2cpp.so and global-metadata.dat in place of the originals. Other entries keep their bytes, stored libraries stay 16 KB aligned, and the output is signed with v1, v2 and v3 using a key kept in `%APPDATA%/CPPSpy`. The signatures are checked by reading the file back. The original APK is never changed.
`CppSpy.exe compile-script <input> <script.cs> [--metadata <file>]` compiles a C# script against the input's metadata, as a hook would, and prints each error and warning as `file:line:column`. The exit code is 1 when there is an error.

## Projects

A project is a `.cppspy` file. It is a SQLite database with these tables: `meta`, `annotations` (comments), `renames`, `bookmarks`, and `patches`. `meta` holds the binary path, the SHA-256 of the binary, the architecture, the creation time, and the metadata path.

- **Save Project** (Ctrl+S) and **Save Project As** write it. The default name is `<file>.cppspy`, next to the opened file.
- Until you save, edits live in memory. Closing with unsaved edits asks first.
- A saved project remembers the open function, type and script tabs. They come back when you open it, and each loads when you select it.
- A project does not contain the binary. If the binary has moved, the app asks you to locate it.
- If the SHA-256 of the binary differs from the project, the app warns that addresses may not line up and asks before it loads the project.

## Appearance

**Edit > Settings** (Ctrl+,) has five pages. Every change applies at once.

- **Appearance**: light, dark or the same as Windows, the accent colour, the code colours, font and font size, the interface font, round or square corners, the height of sidebar rows, glass buttons and how see-through buttons are. **Reset the look** puts the defaults back.
- **Cursor and Motion**: the style, colour and size of the mouse pointer or your own cursor file, a ring where you click, and the hover, press and tab animations with their length.
- **Background**: the built-in backgrounds as pictures, your own wallpaper, the speed of a video, the star colour, blur, intensity, dim and panel opacity.
- **Updates and News**: the update check, older copies of CPPSpy and announcements.
- **Files**: export and import of your look as a `.cppspylook` file, the recent files list, sound playback and the crash log.

A wallpaper can be a `.jpg`, `.png`, `.bmp`, or `.mp4`. The app reads the file where it is and does not copy it. The first run shows a note where you can pick a theme, choose a picture, and give a rating from one to five stars. The rating is stored in the settings file. See [PRIVACY.md](PRIVACY.md).

## Updates

- **Automatic check.** When CPPSpy starts, it compares the hash of the running `CppSpy.exe` with the hash that the latest release lists for `CppSpy.exe`. If they differ, a popup appears in the middle of the window.
- **The popup.** It shows the new version, the version you have, and the release's update log. **Update** downloads the new `CppSpy.exe`, checks it against the published hash, replaces the running file, and starts the new one. **Later** hides the popup. It does not come back for that release.
- **Help > Check for updates** checks now and reports if the check cannot run or if you already have the latest version. A release older than the running build is not offered.
- **Edit > Settings > Updates and News > Check for updates on start** turns the automatic check off or on.
- The automatic check fails silently when GitHub cannot be reached. The manual check shows a message.
- See [PRIVACY](PRIVACY.md) for exactly what is sent.

## Announcements

- **Watching.** While CPPSpy is open, it checks `docs/Announcements.md` on the `main` branch at start and then about every 10 seconds. When the content changes, a popup shows it. The first check records the current content without a popup, so a new install does not show old news.
- **The popup.** The file is Markdown: headings, bold and italic text, lists, tables, code, and links. Images are not loaded; each shows as a link to its address. Only `https` links open, and only when you press them. Closing the popup records that content, so it is not shown again until the file changes.
- **Edit > Settings > Updates and News > Latest announcement** shows the current file once, and does not change what the watch remembers.
- **Edit > Settings > Updates and News > Watch for announcements** turns the watch off or on.
- The file is `docs/Announcements.md`. [CONTRIBUTING](../CONTRIBUTING.md#announcements) says how to publish one.
- An edit reaches an open copy of CPPSpy within about ten seconds of the push.
- See [PRIVACY](PRIVACY.md) for exactly what is sent.
