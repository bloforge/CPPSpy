# Changelog

## Unreleased

- Recovered C# writes a field passed by ref or out, or used as the receiver of a struct method, as the field itself, such as `out leftControllerPrimaryButton`. Before, methods without struct locals got the raw address, such as `out this + 192`.
- Primitive fields passed by ref or out, and int fields used as a `ToString` receiver, are written as the field.
- Array elements and static struct fields passed by ref, or used as a struct method receiver, are written as `arr[i]` and `s_field` instead of a raw address.
- Scalar scvtf and ucvtf on vector registers, single and double, decompile to casts. Before, they were printed as inline assembly.
- rev64 on 32-bit lanes decompiles to a lane swap.
- Scalar fmul, fmla and fmls of a double by the low element of a vector register decompile.
- Fixed-point fcvtzs, fcvtzu, scvtf and ucvtf decompile to a scaled conversion.
- extr with a shift of 0 decompiles to a plain copy. Before, it was read as an or of both registers.
- Pointer authentication instructions are no longer decompiled as rbit, rev, clz or cls.
- Recovered C# decompiles methods of generic classes and generic methods from their shared code for reference types when that code needs no runtime type lookups. Before, every such method had a placeholder body. Methods whose shared code looks up types at run time say so in their placeholder.
- Recovered C# writes fields inside struct array elements as `arr[i].field`. Before, the access stayed a raw memory store or load.
- Struct copies between object fields that the compiler interleaved with other code are written as one field copy per member. Before, they stayed raw memory stores.
- Recovered C# no longer writes a partial copy of a struct field as an assignment of the whole struct, which was wrong.
- Locals that hold a generic instance such as `List<Vector3>` keep that type when a call on them was seen first, so inlined `List.Add` writes `items[size] = value` instead of a raw store.
- Custom attributes in metadata 29 and later are read from the right assembly. Before, a method or field could show attributes from another assembly that used the same token.
- Compile-safe C# writes legal names for generic parameters of compiler-generated types and for `typeof` arguments in attributes.
- Compile-safe C# writes extension methods with `this` on the first parameter and leaves out `[Extension]`, which C# refuses.
- `DefaultMember` is no longer written on types that have an indexer.
- Unity script export writes `CppSpySupport.cs`, which defines the `CppSpy.Unsupported` helper that recovered bodies call. Before, it was not defined anywhere.
- Bitwise and, or and xor of flags are written as bool expressions, or as `cond ? 1 : 0` where an int is expected. Before, they were written as int expressions such as `(flag & 1)` in bool places.
- Recovered C# carries values stored to stack slots across blocks when every path stores the same value, so more boxed constants and spilled values read as plain values instead of raw memory placeholders.
- Float spills saved through a full vector register are narrowed to the float that is read back.
- Integer and float constants stored into stack locals of the other kind are converted, so zero-initialized out floats no longer leave raw stores.
- A register stored over an int field and padding of a struct local is written as field assignments.
- Recovered C# lifts single-lane `ld1`/`st1` loads and stores and `ld1r` on 32-bit lanes. Before, they were inline assembly placeholders.
- 32-bit integer vector add, sub, mul, min, max and compare instructions are lifted.
- Packed float values written to Vector2, Vector3, Vector4, Color and Quaternion print as a constructor call, a copy of the source value, or `default`, and partial vector stores are split into per-field writes. Before, they printed as unsupported expressions that throw.
- Recovered Unity scripts write placeholders as `CppSpy.Unsupported<T>(...)` with the expected type where it is known, so they compile in more places. Before, every placeholder returned `object`.
- The exported `CppSpySupport.cs` has a generic `Unsupported<T>` helper next to the `object` one.
- Field reads through an address that every branch computes the same way, such as `this + 8` kept in a register across an if, become field accesses instead of raw memory loads.
- Reads of read-only constants that appear late in decompiling are folded to their values instead of staying raw memory loads.
- Recovered P/Invoke methods are written as `[DllImport("module", EntryPoint = "name")] static extern` declarations, with the library and entry point read from the method's code. Before, their bodies were the IL2CPP marshalling stub full of placeholders.
- The decompiler no longer keeps caller-saved registers x2 to x17 across calls, so stale values such as generic method handles no longer show up in recovered code.
- Finding functions that never return no longer depends on which methods were decompiled first or in parallel, so identical runs give identical output. Before, a throw helper was sometimes treated as returning, and the same class could come out differently between runs.
- Catch handlers with no type check are recovered as plain catch blocks instead of `__cxa_begin_catch` and `__cxa_end_catch` placeholders, and a catch of `object` that keeps its variable is written as `catch (System.Exception x)`.
- Recovered C# writes `new T()`, boxing and new arrays when the class comes from a metadata helper call with extra guessed arguments. Before, these stayed as `il2cpp_object_new`, `il2cpp_value_box` and `il2cpp_array_new_specific` placeholders.
- Calls to libm functions such as `sinf`, `acosf`, `powf` and `fmod` are written as `Math` or `MathF` calls, and fmod as `%`, instead of placeholders.
- Calls to the internal memory barrier helper are removed from recovered code instead of being shown as placeholders.
- Internal helpers that read a metadata slot become the type, method, field or string they load.
- Internal helpers that wrap and throw a managed exception are recognised and written as `throw` statements, with the thrown value typed as `Exception`.

## 1.8.0 - 2026-12-27

- A command followed by `--help` or `-h` prints the help. Before, it failed with "unknown option --help".
- An option given twice on the command line is refused. Before, the last value was used.
- Unknown `--formats` and `--kind` values and unknown commands say which values are valid.
- `find` prints the offset of instance fields.
- `save-apk` names the replacement file it cannot read, and reads the replacements before it creates the signing key.
- The type and script views stop decompiling when a newer render starts.
- The C++ view no longer prints offsets for fields of generic type definitions.
- Exporting pseudo C alone from a function view offers a `.cpp` file. Before, it offered `.cs`.
- Exporting from a function or script view while it is still decompiling says to wait. Before, it wrote an empty file.
- C# scripts compile `Math`, `MathF` and `Mathf` Abs, Min, Max, Sqrt, Floor, Ceiling or Ceil, Round and Truncate straight to ARM64 instructions, and `Mathf.Min` and `Mathf.Max` give the same results as Unity for NaN and -0. Before, they were calls into the game, which failed when the game had stripped those methods.
- C# scripts compile `Mathf.RoundToInt`, `FloorToInt`, `CeilToInt`, `Clamp`, `Clamp01`, `Lerp` and `LerpUnclamped` as instructions.
- In a C# script, `Math.Abs` on an int or long throws OverflowException for the smallest value, as in .NET. `Mathf.Abs` does not.
- Opening a game with many methods that share one address is faster. Before, grouping methods by address took time that grew with the square of their number: 20,000 entries on 4 addresses took 81 ms in a test and now take 1 ms.
- Type names are built with much less memory. Each type's chain of outer types is kept after the first use, and simple names skip the string builder. In a test, 1.6 million names allocated 152 MB instead of 659 MB.
- Attaching global-metadata.dat no longer keeps a second copy of the whole file in memory.
- CubemapArray objects are listed under pictures in the asset browser. Before, they were under other.
- Binary TextAssets preview as a hex dump with their size. Before, they showed as garbled text.
- Edit text on a TextAsset that holds binary data is refused with a message. Before, saving the edit replaced invalid bytes and broke the asset.
- Converting a TextAsset saves it as `.txt`, `.json` or `.xml` when its content is text of that kind, and as `.bytes` only for binary data. Before, every TextAsset was saved as `.bytes`.
- Text search of assets lists the readable strings inside binary TextAssets. Before, the whole binary was added as one garbled text.
- Cubemap objects show the same texture summary as Texture2D in the asset preview. Before, they showed a raw value dump.
- Font objects with an embedded font file show its type and size in the preview. Before, they showed a raw value or hex dump.
- The Binary tab filter searches sections, segments, imports, exports, libraries, JNI entries, bookmarks, patches and package files. Before, it listed matching functions.
- The Functions filter accepts addresses written with `0x`.
- The Scripts filter matches full names such as `Game.Player.PlayerHealth`, and names typed with `.cs`.
- The Types filter matches fields by `Type.field`, as it already did for methods.
- The Strings filter gives unused room to whichever kind still has matches. Before, managed literals stopped at half the limit even when no binary strings matched.
- Ctrl-click and Shift-click in sidebar trees no longer open a preview of each clicked item.
- Shift+Up and Shift+Down extend the sidebar selection, Escape clears it, and Ctrl+C copies the selected names.
- Copy name and Copy address copy every selected item, one per line.
- Enter in the sidebar filter opens the first match, and Down selects the first item.
- The note that only the first results are shown uses each tab's real result limit.
- Go to Anything offers go to address for text that starts with `0x`.
- Enter in Go to Anything and the command palette waits for the results of what was just typed. Before, it could open a result of the previous text. Page Up and Page Down move through the results.
- The manifest view shows colours as `#aarrggbb`, dimensions with units such as 16dp and 12sp, and fractions as percentages. Before, they were raw hex numbers.
- Manifests with stripped attribute names get the android names back from the resource map, such as versionCode, name and exported, so the summary fills in. Before, those attributes had empty names and the xml could not be shown.
- Binary xml nodes are read after their declared header size, as Android does. Before, a manifest with a larger node header was misread.
- Null and dynamic resource references show as `@null`, `@0x...` and `?0x...`.
- Manifests that declare a namespace twice can be shown, and a repeated attribute gives a clear message instead of an error.
- Element prefixes such as `dist:module` are kept in the manifest xml.
- Show Manifest reads the manifest from `base.apk` inside `.xapk` and `.apks` bundles. Before, it said there was no manifest.
- An `.aab` manifest says it is protobuf instead of "not binary xml".
- The manifest summary shows whether the app is debuggable.
- Compiled xml files under Package files, such as layouts and nested manifests, open as xml. Before, they were refused as not text.
- When a package has `libil2cpp.so` for both arm64-v8a and x86_64, the arm64 one opens without asking. Before, you had to pick.
- A loose `libil2cpp.so` in an extracted `config.*` split folder finds `global-metadata.dat` in the sibling base folder.
- Opening a 32-bit library says to open the arm64-v8a one.
- Completion in the script editor also matches the first letter of each word, so `gc` finds GetComponent.
- The script editor outlines the bracket that matches the one next to the cursor, skipping brackets in strings and comments.
- The script editor shades every use of the name under the cursor, and Ctrl+Shift+Up and Ctrl+Shift+Down jump between them.
- The script editor has Ctrl+D to duplicate lines, Ctrl+Shift+K to delete lines and Alt+Up and Alt+Down to move lines.
- Typing `(`, `[` or `{` in the script editor adds the closing bracket. Typing it again steps over it, Backspace removes an empty pair, and Enter between braces opens a block.
- Hovering a name in the script editor shows its type or its method overloads.
- New script fixes: add a missing break in a switch case, create a new value when a type is used as a value, use return for a break outside a loop, and `== 0` or `== null` for `!` on a number or object. Before, `!health` offered no working fix.
- Constants stored into a struct field inside a class or struct, such as a Color field, are split into its float fields. Before, the store was left as one long hex value.
- Integer bit patterns used where a float or double is expected print as float literals. Before, they printed as hex integers.
- NaN checks print `double.IsNaN` for doubles, and one check when both sides are the same value or one side is a constant. A negated check gets brackets. Before, doubles got `float.IsNaN` and a negated two-sided check could read wrongly.
- Integer to float conversions add a `(uint)` or `(int)` cast when the source value has the other sign.
- Converting a float to its bits and straight back is no longer shown.
- An iterator or async method with overloads shows the state machine whose captured fields match its parameters. Before, the first one by name was always used.
- A goto to a label that only jumps on or returns jumps straight to the final label or returns.
- The C# and C++ buttons of a type view no longer both turn off when the active one is clicked again.
- The picture viewer's previous and next buttons are turned off at the first and last picture.
- The script view's Jump to list goes back to Jump to after a jump, so the same method can be picked again.
- Enter opens the selected scene in the scene list, and the selected component or referrer in a scene hierarchy.
- The script view says no metadata is attached instead of staying empty.
- The type view shows the type name and image while it is still decompiling. Before, the header was blank until decompiling finished.
- Opening a SQLite file that is not a CPPSpy project is refused and leaves the file unchanged and unlocked. Before, CPPSpy added its own tables to it.
- Renaming a function to its original name with spaces around it, or a variable back to its original name, removes the rename. Before, the rename was stored.
- Pressing OK in the rename dialogs without changing the name no longer adds an undo step.
- A project is marked as changed only when something in it really changed. Before, a removal that matched nothing also marked it changed.
- Notes, field names and variable renames with empty values are skipped when a project opens. Before, they could cause errors.
- A script method declared without a body gets a fix that gives it an empty body.
- `decimal` in a script gets a fix that uses `double` instead.
- `in` arguments and named arguments in scripts get fixes that remove the `in` or the name.
- A static method called through an object gets a fix that calls it on its class.
- An unknown escape in script text, such as `\g`, gets a fix that doubles the backslash.
- An unclosed `/*` comment in a script gets a fix that closes it on its line.
- A bad type pointer, a type that refers to itself or a huge generic argument count in libil2cpp.so no longer crashes or stalls loading. Before, loading could throw, overflow the stack or try to allocate gigabytes.
- Checking whether an address is code while loading is faster: the code ranges are worked out once instead of for every method.
- Command line options also take their value after an equals sign, such as `--out=folder`.
- A mistyped command or option on the command line suggests the closest one.
- `find` exits 1 when nothing matches. Before, it exited 0.
- Ctrl+C stops a running command line command, which prints cancelled and exits 1. Before, it could not be cancelled.
- `save-apk` refuses an `--out` that is the input before it creates a signing key.
- `dump` refuses an `--out` that is a file. Before, it crashed.
- `compile-script` says 1 method and 1 class instead of 1 methods and 1 classes.
- Packed 16-bit textures such as RGB565 and ARGB4444 that are too large to decode are refused with a message, as the other texture decoders already did. Before, the size was not checked.
- An ETC1 texture with a width or height of zero fails with "texture size is not valid". Before, it said the data was shorter than its size.
- C# scripts can leave out optional arguments of game methods and of their own methods, and the default value is used. Before, every argument had to be given, and defaults on script parameters were ignored.
- C# scripts can pass named arguments, such as `Move(speed: 2f, run: false)`. Before, named arguments were refused.
- C# scripts can declare const locals. Before, const locals were refused.
- Recovered C# writes whole double constants with a decimal point, such as `1.0`. Before, they were written as integers such as `1`.
- Adding or subtracting a negative constant is written as `x - 5`. Before, 32-bit values were written as `x + -5`.
- Large negative long constants are written as `-0x...`. Before, they were written as a hex literal that C# reads as ulong, which did not compile.
- A char constant holding a double quote is written as `'"'`. Before, it was an invalid literal.
- String and char literals escape U+0085, U+2028, U+2029 and lone surrogates. Before, these were written raw.
- Casts of negative enum values are written as `(State)(-1)`. Before, `(State)-1` did not compile.
- Whole double field defaults keep a decimal point.
- Negating a negative value is written as `-(-5)`. Before, it was written as `--5`.
- In libraries without section headers, the GNU_EH_FRAME segment is shown as `.eh_frame_hdr`, and `.eh_frame` is found through its pointer. Before, the header itself was read as the frame table, which gave wrong function starts.
- PLT stub detection needs a `br` within a few instructions of the GOT load. Before, a stray `adrp x16` and `ldr x17` could make one stub that covered the rest of the code.
- The Binary tab names GNU_PROPERTY segments and PREINIT_ARRAY, RELR, VERDEF and Android packed relocation sections, and shows T for TLS sections. Before, they showed as hex numbers.
- Clicking a segment with no file data, such as GNU_STACK, in the Binary tab no longer opens the hex view at offset 0.
- Code editing accepts `.inst` followed by a tab, and in any letter case.
- Compare Builds reports a field whose offset moved. Before, it showed only type and default value changes.
- In obfuscated builds, Compare Builds pairs renamed fields of the same type in order, so it lists only real added and removed fields, plus offset changes. Before, one added field made every field show as removed and added.
- Compare Builds shows a field whose type changed from one generic parameter of its class to another.
- Compare Builds reads the right size of literal loads and follows data pages correctly through branches, vector loads, indirect calls and written-back base registers, so fewer methods are wrongly marked changed or unchanged.
- Match with Another Build ignores strings you replaced, as Compare Builds already did.
- Match with Another Build can be cancelled with the status bar button.
- The changed-line margin and the build diff show blank lines added or removed at the end of the text. Before, they were ignored.
- Opening any `.splitN` part of a Unity asset file loads every part from `.split0` on. Before, only `.split0` joined the other parts, and opening a later part read that part alone.
- Thumbnails of ASTC HDR textures decode only the mip level they need. Before, the whole texture was decoded.
- Opening a Unity asset file by a path without a folder no longer fails while looking for stream files next to it.
- Saving a package file streams it to disk. Before, the whole file was loaded into memory first.
- Native libraries are no longer looked for inside `.obb` files, and metadata is searched in `.obb` files last, so opening an xapk with a large obb uses less memory.
- The metadata lookup inside a package runs off the UI thread.
- The manifest of an xapk is read from the game's own apk, not from a config split.
- The manifest of an `.apks` set is read from `splits/base-master.apk`. Before, it said there was no manifest.
- The manifest summary shows the application class and the launch activity, and counts uses-permission-sdk-23 permissions.
- Manifests with stripped attribute names show about 30 more framework names, such as extractNativeLibs and allowBackup.
- Package files that are UTF-16 text with a byte order mark are shown. Before, they were refused as not text.
- Rewriting a nested zip keeps entry comments.
- The manifest view uses the chosen code font.
- Copy address in the sidebar copies only real addresses, in `0x` form, and is hidden for rows that have none. Before, it copied the row's detail text, such as a namespace, a library name or a note.
- Clearing a sidebar filter brings back the tab's own empty message. Before, it kept saying there were no matches.
- The Functions filter also matches demangled names and the other names of methods that share code.
- The Types filter also lists notes whose name or text matches, and finds methods by an address starting with `0x`.
- The Binary filter matches addresses written with `0x`, and package files by their full path.
- The Scripts filter accepts a full name ending in `.cs`, such as `Game.Player.cs`.
- Ctrl+A selects every visible row in a sidebar tree.
- Filtered sidebar lists refresh when hooks, notes or bookmarks change. Before, a filtered list kept stale rows.
- The Types filter no longer says it shows only the first matches when it has fewer than 1,500.
- The script parser reports "code is nested too deeply" for very deeply nested code. Before, a few thousand nested brackets, blocks or classes crashed CPPSpy with a stack overflow.
- Checking the signature of a saved APK no longer throws on a malformed signature length or a damaged zip64 record in a very small file. It reports the problem instead.
- Reading a map in a type tree no longer reserves memory based on the raw count in the file.
- The C++ view names arrays of every primitive type the way IL2CPP does, such as `UInt32U5BU5D_t` and `SByteU5BU5D_t`. Before, some showed as `uint32_tU5BU5D_t`.
- The C++ view writes enum fields and parameters with the enum's underlying type. Before, every enum was `int32_t`.
- The C++ view shows types nested two or more levels deep. Before, only directly nested types were shown.
- The C++ view no longer shows a made-up static field offset for generic classes or for fields with no offset.
- C++ bodies write string, object and array type-info names without a stray `*`, and static field type-info names match the others.
- C++ bodies write virtual and interface calls as `VirtualFuncInvokerN<...>` and `InterfaceActionInvokerN<...>` like IL2CPP, with the interface type info. Before, they printed an empty `VirtualInvoker<>`.
- The C++ view marks methods that return by reference as returning a pointer.
- The C++ view shows the underlying type of enums that are not int.
- C++ bodies use `fabs`, `sqrt` and the other double math functions for doubles. Before, they always used the float versions.
- In `il2cpp.h`, fields whose names are C keywords, such as register, union and signed, get a trailing underscore, so the header compiles.

## 1.7.8 - 2026-12-24

- Classes in the Types tab can be exported like scripts: select several with Shift-click or Ctrl-click, right-click and choose Export As.... Before, only scripts in the Scripts tab could be exported this way.
- The export dialog has an Export as list with C#, C++, or C# and C++. Before, it always wrote both.
- The export dialog has an Include offsets option. Turned off, the files have no addresses, field offsets, tokens or section labels. Before, they were always written.

## 1.7.7 - 2026-12-22

- APKs that keep their native library outside `lib/arm64-v8a`, such as mod menus and loaders with a `payload.zip` in `assets`, now open. Before, CPPSpy said the package had no native libraries.
- A package with no library but with a 64-bit program, such as a server binary in `assets`, opens on that program.
- The Binary tab has a Package files group with every file in the open APK, including files inside nested zips.
- Clicking a text file under Package files, such as a script, JSON or XML file, shows it with syntax colours.
- Right-click a file under Package files and choose Save file... to save a copy of it.
- Save to APK now changes a library that is inside a nested zip. Before, it added a stray file and left the real library unchanged.
- Save to APK refuses when the library is inside a nested APK, and says so. Before, it saved a package without the change.
- Looking for libraries in a package no longer blocks the window.

## 1.7.6 - 2026-12-22

- New C# scripts can use everything they inherit, such as `transform`, `gameObject`, `enabled`, `GetComponent<T>()` and `Destroy(...)` in a MonoBehaviour. Before, the checker reported these names as errors in a new script.
- Script errors have a fix button that repairs them with one click, such as a misspelled name, a missing `;`, `)` or quote, a missing `using`, `1.5` instead of `1.5f`, or `transform.position.x = 5f`. Every fix is compiled first and is only offered when it removes the error.
- Clicking an underlined word in the script editor, or Ctrl+., shows its fixes.
- Fix all repairs every script error that has one clear fix.
- Clicking a name in the suggestion list of the script editor inserts it. Before, the list closed without inserting, and only Tab or Enter worked.

## 1.7.5 - 2026-12-22

- The Android robot on the start page is an outline in the same colour as the other icons. Before, it was solid green.

## 1.7.4 - 2026-12-22

- Buttons are more see-through by default, and lines and borders are fainter. Before, the glass effect drew an opaque blurred copy of the window behind every button, which looked like a white haze. Button opacity in Settings > Appearance changes it.
- Settings > Files can export your look as a file to share, and import one. Recent files, paths and your own wallpaper or cursor file are not included.
- The font lists in Settings show each font's name in that font.
- The start page shows an Android robot for packages. The logo and the list of shortcuts are gone.
- `.xapk`, `.apks` and `.apkm` files get the package icon in the recent list. Before, they had the icon of a plain file.
- Classes and scripts have a `#` icon in the sidebar and the search lists. Before, they had `C` and `C#`.

## 1.7.3 - 2026-12-22

- C# hooks and scripts can use any text. Before, a script that used a string the game does not already contain was refused with "string literal not found in the binary".
- Compiled C# fills in the game's string, class and method references before it uses them, as the game's own code does. Before, a hook could read a reference the game had not filled in yet, which could crash the game. The function that fills them in was found in four sample games. Nothing has been run on a device.
- C# scripts on Unity versions before 2020.2 find classes and methods through the runtime instead of reading references that may still be empty.
- C# scripts can use constant fields and enum members of game types. Before, they were refused with "constant field has no storage".
- C# scripts report recovered code that CPPSpy could not reconstruct as an error. Before, the placeholder compiled into a hook that threw an exception in the game.
- C# scripts call `ToString` and other inherited methods on structs and enums through a boxed copy. Before, the value was read as if it were an object.
- C# scripts allow casts that go through an implicit operator, such as `(int)layerMask`, and `null` as a string.
- Opening a game is faster: the metadata is read while functions are found, and method names are built on all cores.
- Class and script views decompile their methods on all cores, so large classes appear sooner and fewer methods are left out by the time limit.
- The decompiler allocates about half as much memory for the same output.
- The app uses the server garbage collector and no longer profiles its own code while running. In decompiling tests this cut the pauses and the time for the first classes. Frame rate and memory in the app itself were not measured.
- Opening a package or library whose metadata cannot be read says why. Before, a package said it had no global-metadata.dat.
- A damaged global-metadata.dat next to a loose libil2cpp.so is repaired when the library is opened, as it already was inside packages.
- Generated names in obfuscated games are the same in every view. Before, names read from several threads at once could be incomplete.
- Generated names mark the getters and setters of their own class. Before, the marks were put on unrelated methods.
- The script editor suggests names while you type: members after a dot, locals, types, namespaces and keywords. Ctrl+Space opens the list, Enter or Tab inserts. The names come from the open game.
- The script editor shows the parameters of a method while you type a call, with the current one marked. Ctrl+Shift+Space shows them again.
- Script errors and warnings are underlined at their place, and the mouse shows the message. F8 goes to the next one. Before, errors were only listed with a line number.
- Selecting an entry in the script error list goes to the exact column. Before, it went to the start of the line.
- The script editor marks the lines that differ from the recovered code in the margin.
- The script editor folds blocks, finds text with Ctrl+F, goes to a line with Ctrl+G, comments lines with Ctrl+/, indents new lines, and zooms with Ctrl+wheel.
- Applying a C# script compiles in the background, so the window stays responsive. If the hooks or the text change meanwhile, nothing is applied and a message says so.
- Save to APK builds the library in the background. Before, the window froze while the hooks were compiled.
- Closing a script tab, opening another file or closing CPPSpy asks first when a script has edits that are not applied. Before, they were lost without a question.
- Every view uses the colours of the chosen theme. Before, borders, hints, the command palette, the control flow graph and the sound player used the colours of Windows, which were hard to read when Windows used the other theme.
- The message that asks for global-metadata.dat uses the accent colour. Before, it was pale yellow in every theme.
- The sidebar tabs are plain labels with a line under the selected one, and wrap when the sidebar is narrow.
- Document tabs mark the selected tab with an accent line and dim the others.
- The toolbar has a wide Go to button on the right, which opens the same search as Ctrl+P.
- The status bar hides empty parts and shortens long messages.
- The start page has icons for the kinds of recent files and lists the main shortcuts.
- Details in the sidebar trees are dimmed, so names stand out.
- The dividers between panels light up under the mouse.
- About CPPSpy shows the real version. Before, it always said 0.3.1.
- Settings has a Cursor and Motion page. The mouse pointer can be an arrow, a kite, a dot, a ring or a cross in any colour and size, or your own .cur, .ani or .png file. The title bar and the window edges keep the cursor of Windows.
- Buttons can fade, glow, lift or grow under the mouse, and shrink a little while pressed. The length of the animations can be set, and they stay off when animations are turned off in Windows.
- Tabs and settings pages fade in when you switch to them. This can be turned off.
- Click ripple draws a ring where you click in the main window. It is off by default.
- The code font and the interface font can be chosen from the installed fonts. Before, only the size of the code font could be changed.
- Corners sets how round buttons, boxes and popups are, from square to 12 pixels.
- The rows of the sidebar trees can be compact, normal or roomy.
- Glass buttons can be turned off for plain ones.
- The speed of a video background can be set from 25% to 200%.
- The Settings window is new: larger, with a title and a description on every page, lighter groups with one row per setting, theme previews that look like the window, round colour swatches and the version at the bottom.
- Searching in Settings also looks in the descriptions and group names. Before, only the name of a setting was searched.
- Reset the look puts colours, fonts, corners, cursor and motion back to their defaults.

## 1.7.2 - 2026-12-22

- Edit script checks only the methods you changed against the recovered C#: an unchanged class shows "no changes", and an edited class shows only the errors of the changed methods and parse errors. Before, every recovered method that did not compile back was listed, often over 1000 errors.
- Applying an edited class hooks only the methods whose body changed, and errors in methods you did not change no longer stop it. Before, any error anywhere in the class refused the whole apply.
- Methods with the same name and the same number of parameters are told apart when an edited class is compared with the recovered C#, so putting one back removes only its own hook. Before, they were keyed by parameter count and could be mixed up.
- Hook files store only the changed methods of a class script, so untouched methods that do not compile on a new build no longer stop Load Hooks.
- Reopening Edit script after Load Hooks shows the whole class with your changed methods in place.
- Opening a class-script hook from the Hooks list opens the class editor. Before, it opened a single-method editor.
- Script errors from code generation point at their method, and errors with no position are listed without a line number. Before, they showed line 1.

## 1.7.1 - 2026-12-21

- The release exe no longer carries the .NET runtime, so it is about 36 MB instead of about 94 MB. It needs the .NET 10 Desktop Runtime (x64) or a newer major version; Windows offers the download the first time if it is missing. Before, the exe ran without .NET installed.
- The sunset video wallpaper is re-encoded at the same size and frame rate, 1.0 MB instead of 2.8 MB, with almost no visible change.

## 1.7.0 - 2026-12-21

- The decompiler reads where the vtable starts inside a class from each build's `il2cpp_object_get_virtual_method` code. Before, it always used 0x138, so in builds such as Monkey Rot (0x130) virtual calls were matched to the wrong slot.
- New C# scripting core: a parser for the C# subset used by scripts, with syntax errors reported by line and column.
- C# scripts are checked against the game's IL2CPP classes, methods, fields and properties, with overload resolution, conversions and clear errors for unsupported code.
- C# method bodies compile to ARM64 that follows IL2CPP's calling convention: calls (static, instance, virtual and interface), fields, arrays, loops, casts, boxing and string literals. `try`/`catch` is refused with a message.
- Script addresses (methods, types, string literals, field offsets, static fields and runtime helpers) are read from each build's metadata and exports, never from fixed addresses.
- New `CSharp` hook kind: compiled C# replaces a method, or runs before or after it with `Original(...)` calling the original. The C# source is saved in hook files and compiled again when they are loaded, so C# hooks carry over to game updates.
- The metadata writer can append new classes, fields, methods and parameters to global-metadata.dat for versions 27 to 39 and 104 to 108.
- A planner for deleting scripts makes the chosen methods and Unity callbacks of a class return at once.
- Saving to an APK writes a new APK with the patched libil2cpp.so, metadata and edited assets, signed with v1, v2 and v3 using a key kept in %APPDATA%/CPPSpy, and checks the signatures by reading them back. It is also available as the `save-apk` command.
- Script editor: "Edit script..." on a type opens its recovered C# in an editor tab that checks the code as you type, lists errors with click-to-line, and applies it with Apply or Ctrl+S.
- "Hook with C#..." on a method opens a Replace, Prefix or Postfix template; applying it compiles the C# and hooks the method.
- "New script..." in the Hooks menu opens a MonoBehaviour template, and "Delete script" on a type stubs its methods and Unity callbacks.
- "Save to APK..." in the File menu writes a new signed APK with all hooks and edits applied, without exporting the .so and metadata by hand. The zip and signing run in the background.
- C# scripts can use game classes and methods that the game itself never references, through the runtime's lookup exports, and read fields of generic class instances.
- Save to APK reads and writes zip64 packages, such as those over 4 GB. Before, they were refused.
- C# hooks are replaced by kind and key, so a C# hook on one method no longer removes another hook at the same address. A class script hooks only the methods whose body changed from the recovered source.
- C# scripts: `[Prefix]`, `[Postfix]` and `[Replace]` attributes choose the hook mode. Before, every hook was a replace.
- C# scripts accept `ref` and `out` parameters and arguments, explicit and inferred generic method calls, `??=`, and properties in new script classes.
- Compiled C# scripts support string concatenation, `ToString`, `ref` and `out`, struct values such as Vector3 (passed and returned by the ARM64 calling convention), `typeof`, and calls between methods of one script. Integer division by zero throws `DivideByZeroException`. `try`/`catch`/`finally` is refused with a message saying why.
- New C# classes are registered in global-metadata.dat, in the type tables of libil2cpp.so (through new relocation entries) and in ScriptingAssemblies.json.
- Hook templates use the `[Prefix]`, `[Postfix]` and `[Replace]` attributes. A prefix or postfix on a method that returns a value returns `default`.
- Edit script hooks only the methods you changed, and reopening a class shows its saved C#. The Hooks tab opens the editor for each C# hook row.
- New script refuses a class name that already exists in the game.
- New C# classes get their methods registered too: code pointers in a new codegen module, invoker stubs for common argument and return shapes (including Vector3), and the invoker table, all through one relocation pass per save.
- The C# writer no longer prints stray type names between members. Compile-safe output writes non-call expression statements as `_ = ...;`, prints `new int[n][]` for jagged arrays, and uses `global::CppSpy.Unsupported("...")` for expressions it cannot recover. Before, BreakoutVR had 212 of 376 recovered scripts that did not parse as C#; now all parse in the three sample games.
- The C# script parser accepts `global::` names, `lock`, `using`, `out var`, `is T name`, event accessor blocks, parameter attributes, pointer types, and explicit interface member names with type arguments.
- New C# script classes can derive from any game class such as MonoBehaviour and declare instance fields and methods. Each method is compiled and registered with its code address, several classes can be added in one build, and Save to APK writes the library, metadata and ScriptingAssemblies.json for all of them in one pass. Static fields and `ref`/`out` parameters in new classes are not supported yet.
- Saving hooks only rewrites the library's relocation table when new script classes need it. Libraries with RELR or Android packed relocations can still be saved with hooks and C# hooks.
- New C# script classes can declare static fields, and `ref` and `out` parameters when the game already has the by-reference type. Before, both were refused.
- New C# script classes can be added to libraries that use RELR or Android packed relocations when the library also has a plain relocation table. Before, those libraries were refused.
- C# scripts: float and double `%` call the game's `fmod`/`fmodf`. Before, they were refused.
- C# scripts bind `out var`, `out _`, `is T name` patterns, `_ =` discards, `lock` (with a warning) and `using`. `using` still fails at compile time because `try`/`finally` is refused. A `CppSpy.Unsupported("...")` placeholder in recovered code shows its message as the error.
- New `compile-script` command line: compiles a C# file against a library and metadata and prints its diagnostics with line and column.
- Double-clicking a C# method hook in the Hooks tab opens its script editor. Before, it went to the method.
- Script editor diagnostics label warnings.
- Attribute string arguments escape every control character and line separator, so decompiled attributes stay valid C#.
- C# scripts read properties of game and Unity classes from the right getter and setter. Before, accessor indexes were taken from the start of the whole method table, so `Transform.position` bound to an unrelated method (read as `bool`), and some properties such as `Animator.speed` crashed the compiler.
- C# scripts ignore a property setter that takes no arguments, so malformed metadata is reported as an error instead of crashing the compiler.
- C# scripts resolve nested types of generic instances such as `List<T>.Enumerator`; an instance the game does not contain is reported by name. Before, the name was not found at all.
- C# scripts find the implementation of an interface call at runtime through `il2cpp_object_get_virtual_method`, and do the same for virtual calls whose slot is not known. Before, interface calls used a fixed slot offset, which is not the same in every class.
- C# scripts read static fields through `il2cpp_class_get_static_field_data` when a build's static-fields offset is not known. Before, those fields were refused.
- C# runtime lookups address pointer arguments relative to the code. Before, they were emitted as 0.
- C# runtime lookups copy the previous result into later argument registers before x0 is overwritten. Before, a lookup step that passed the previous result after another argument read the wrong value.
- C# scripts report why a method lookup failed instead of only "method info slot not found".
- C# scripts match `ref` and `out` arguments, and `ref`/`out` parameters of game methods, against the by-reference parameter type. Before, calls such as `GetPositionAndRotation(out v, out q)` failed with "cannot convert to ref".
- C# scripts refuse a method group used as a value with a clear message instead of "the name does not exist".
- C# scripts call a game type's `op_` methods for operators such as `==`, `+` and `*` on `Vector3` and `UnityEngine.Object`. Before, those operators were refused or compared references.
- C# scripts use `op_Implicit` and `op_Explicit` conversions, so a `UnityEngine.Object` can be used as a `bool`. Before, that was a conversion error.
- Decompiled C# uses `MathF` for single-precision square root, absolute value, floor, ceiling, truncate and round. Before, it printed `Math`, which works on doubles.
- C# scripts bind `GetComponent<T>()`, `GetComponentInChildren<T>()`, `GetComponentInParent<T>()`, `AddComponent<T>()`, `FindObjectOfType<T>()`, `CreateInstance<T>()` and `Resources.Load<T>()` to Unity's `Type` overload with `typeof(T)` and a cast when the game has no instance of the generic method. Calls that return arrays, such as `GetComponents<T>()` and `FindObjectsByType<T>()`, are still refused. Before, all of these failed when the game had no instance for `T`.
- C# scripts find overloaded methods the game never referenced at runtime by walking `il2cpp_class_get_methods` until `il2cpp_method_get_token` matches. Before, a method that shared its name and argument count with another was refused.
- C# scripts find nested types the game never referenced at runtime through `il2cpp_class_from_type`. Before, they were refused.
- Recovered C# for scripts prints `System.Math` and `System.MathF`, and float `Max` and `Min` use `MathF`. Before, `MathF` (added in this version) and `Math` failed to bind when the file had no `using System;`.
- Recovered C# qualifies names that clash with a `System` type, such as `Random` and `Object`, when the file has `using System;`. Before, `Random.Range` bound to `System.Random`.
- C# scripts bind the recovered name `_X_k__BackingField` to the game's `<X>k__BackingField` field. Before, every use of an auto-property backing field failed to bind.
- C# scripts refuse writing a field of a struct returned by a property or method (CS1612), as C# does.
- C# scripts resolve a nested type named through a type in scope, such as `ShiftAuth.Outcome`. Before, that name was not found.
- C# scripts bind static calls on number and bool types, such as `char.IsLetterOrDigit(c)`, and refuse instance methods on numbers and bool with a clear message. Before, both were reported as missing members.
- C# scripts assign a property that has only a setter through that setter. Before, the assignment read the property first and failed.
- C# scripts accept array indexes of type `long`, `uint` and `ulong`, as C# does. Before, they were a conversion error.

## 1.6.0 - 2026-12-20

- Functions inside `libil2cpp.so` that are called through a PLT stub, such as `__cxa_begin_catch`, `__cxa_throw` and the `SystemNative_*` functions, are shown by name. Before, those calls showed as `unnamed_function_XXXXXXXX(...)`.
- The offset of a class's static fields is read from the build's `il2cpp_class_get_static_field_data` export, falling back to 0xB8. Before, 0xB8 was always used, so in builds with another offset static field accesses showed as raw reads such as `*(ulong*)(typeof(Player) + 152)`.
- An `if`/`else if` chain that compares one variable with three or more different numbers or string literals is written as a `switch` statement. Before, it stayed as an `else if` chain.
- An `il2cpp_*` export named for unboxing whose body is only `add x0, x0, #16; ret` is recognised as the unbox runtime call.
- In coroutine `MoveNext` methods, the resume path and the first-run path are joined into one `if`/`else if` chain. Before, the resume path jumped into the middle of the first-run block with `goto`.
- A catch handler that IL2CPP checks against one exception type is written as `catch (Exception exception)` with that type, and a handler for `System.Object` is written as a bare `catch`. Before, it was written as nested runtime code with `__cxa_begin_catch`, `il2cpp_class_is_assignable_from` and a rethrow path.
- When a typed catch handler covers code that does not all start in one place, such as an async state machine, the `try` block starts at the nearest common entry if the extra code cannot throw. Before, the code was split into many small `try` blocks that jumped to the first handler with `goto`.
- Code after a `try`/`catch` whose both parts end in `return` or `throw` is no longer repeated after it.
- Interface calls through a cached lookup are resolved when the slow path is inside a `try` block covered by the same handler. Before, they stayed as `CallIndirect(...)`.
- Virtual calls on an object chosen from several branches are resolved to their method. Before, they stayed as `CallIndirect(...)`.

## 1.5.0 - 2026-12-20

- Recovered C# turns inlined `List<T>.Add` and `List<T>.Clear` code back into `list.Add(x)` and `list.Clear()`, and shows `list.Count` instead of `list._size`. Before, the list's internal fields and `AddWithResize` were shown.
- A lambda the compiler caches in a static field is written as one call with the lambda inline (`a => …`) or as a method group. Before, a null check created and cached the delegate, and the call was written out twice.
- Delegate arguments are written as method groups (`ssi` instead of `new Action<T>(this.ssi)`) when the called method has no overloads.
- Empty class-initialization checks (`if (*(uint*)(typeof(X) + 228) == 0) { }`) are left out of recovered C#.
- A temporary used once in the next statement is folded into it (`if (list.Contains(name))`) when that does not change the order in which calls and reads run.
- An object created and then filled field by field is shown as an object initializer, nested ones too, and `new bool?(true)` assigned to a nullable member is shown as `true`.
- Trailing arguments equal to the parameter's declared default value are left out of calls, so PlayFab calls no longer end in `, null, null`.
- Recovered C# writes counted array loops as `for` loops, and as `foreach` when the index is only used to read the element. Before, they showed as `while (true)` with a separate counter and an `if (Length >= 1)` guard. Loops that really read one fixed element forever, which some obfuscators add, are kept as written.
- A `for` loop's counter is declared inside the `for` statement when nothing after the loop uses it.
- Recovered C# hides attributes that obfuscators move onto the wrong members: `[CreateAssetMenu]` on classes that are not ScriptableObjects, `[SerializeField]` on public fields, inspector attributes on static fields and on members of compiler-made types, `[Extension]` outside static methods of static classes, and `[CompilerGenerated]` inside compiler-made types.
- Attribute arguments no longer end in an empty `new[] { }` for an array parameter, so `[Interface(typeof(IHand), new[] { })]` reads `[Interface(typeof(IHand))]`.
- Script and type views hide an empty default constructor when it is the type's only instance constructor, and hide empty static constructors.
- Recovered C# writes a type's own static fields, its own static calls and calls on `this` without the type name or `this.`, unless a local has the same name. Before, `BOVRLOGIN.instance = this;` and `this.InvokeRepeating(...)` kept the prefix.
- The shared lambda class `<>c` no longer shows its cache fields or its static constructor, so only the lambda bodies remain.
- Copying an enumerator or another struct into a second local is written as one assignment. Before, it showed raw stack loads and stores such as `*(float*)(&stack[-0x60]) = num`.
- More `foreach` loops are recovered: `while (true)` loops that call `MoveNext` and break, and loops that read `_current` directly. The loop variable is named after its type (for example `gameObject`). Before, these stayed as enumerator code with variables named `current`, `current2` and so on.
- The landing pad IL2CPP's C++ code adds for a C# `finally` is recovered as a cleanup that runs the finally code and rethrows, so `foreach` loops and `using` blocks wrapped in it read as normal C#. Before, it was written as runtime catch code with calls such as `unnamed_function_051686D0`, a `try`/`catch` around every statement, and an orphan "catch handler … could not be placed in a try block" comment, and the code after a loop could end up inside that catch.
- A cleanup handler is written as `finally` only when the same code also follows the `try` block, and that copy is then not shown again. Otherwise it is written as a `catch` that throws again. Before, `finally` was written and the copy stayed, so the cleanup appeared to run twice.
- Conditions joined with `||` or `&&` are recovered when each part is a separate check that jumps into the same branch. Before, they were written as a run of `if (...) goto IL_...;` lines with a label inside the last `if`.
- Setter calls on indexers are written as `a[i] = value;`. Before, they were written as `a.set_Item(i, value);`.
- Calls to `op_Implicit` and `op_Explicit` on types other than `UnityEngine.Object` are written as casts, such as `(int)layerMask`. Before, they were written as calls such as `LayerMask.op_Implicit(layerMask)`.
- `String.get_Chars` calls are written as `s[i]`. Before, they were written as `s.get_Chars(i)`.
- Static calls to methods marked `[Extension]` are written with receiver syntax, `value.Method(...)`. Before, they were written as `Class.Method(value, ...)`.
- Generic method type arguments that C# infers from the arguments are left out, so `Object.Instantiate<Anchor>(prefab)` shows as `Object.Instantiate(prefab)`.
- A short block that ends in a return is copied into each path that reaches it. Before, the paths reached it with `goto`.
- A short shared tail that falls into the join of an enclosing branch is copied into each branch, except inside `try` blocks. Before, it was reached with `goto`.
- `while (true)` loops that end with `if (c) { ...; continue; } break;` test their exit first with `if (!c) break;`, so more `foreach` loops over enumerators are recovered. Before, they stayed as enumerator code inside `try`/`finally`.
- Shift counts are written without a cast, such as `x >> 32`. Before, they were written as `x >> (ulong)32`.
- Enum values made of several single-bit members are written as `A | B`. Before, they were written as a number cast such as `(MeshUpdateFlags)15`.
- float and double limits are written as `float.MaxValue`, `float.MinValue`, `double.MaxValue` and `double.MinValue`. Before, they were written as exponent literals such as `3.4028235E+38f`.
- A logical shift of a signed value is typed as unsigned, so comparisons no longer need a `(uint)` cast around the shift result.
- 64-bit counters that index arrays or are compared with an array length, and are otherwise only compared with or stepped by small constants, are declared as `int`. Before, they were declared as `long`.
- Locals named after a generic type no longer keep the arity suffix, so `list_1` is now `list`.
- Foreach and array element locals are named after the element class, such as `transform`. Before, they were named `item`.
- `out` and `ref` locals take the parameter name of the method they are passed to, such as `out hitInfo`. Before, they were named after their type or `num`.
- Locals are no longer named after operator methods such as `op_Multiply`; they are named after their type.
- Locals named after `Internal_` wrapper methods drop the prefix. Before, they were named such as `internal_FromEulerRad`.
- A local no longer takes the name of a property that the method reads through `this`; it gets a number suffix. Before, it could hide the property.
- `string.Concat` with two to four string arguments is written as `a + b`. Before, it was written as `string.Concat(a, b)`.
- Field, member and array element updates such as `x = x + n` are written as `x++` or `x += n`, and the same for the other operators. Before, they were written out in full.
- Local variable updates such as `x = x * n` are written as `x *= n`. Before, they were written out in full.
- `x != null ? x : y` is written as `x ?? y` for reference types. Before, it was written as a ternary.
- An `if`/`else` that assigns or returns one short value without calls on each side is written as one ternary. Before, it was written as two branches.
- Object allocations whose class is loaded through an IL2CPP helper are written as `new X(...)`. Before, they were written as `il2cpp_object_new(...)` calls.
- Class-init helper calls whose result is unused are removed from decompiled methods. Before, they were left as statements.

## 1.4.0 - 2026-12-18

- Field locks count the paired loads (`ldp`) of the field that they cannot change, and the hook's detail in the Hooks tab says how many. Before, those loads were left unchanged without a note.
- Go to Anything (Ctrl+P) ranks exact names first, then names that start with the text, then word starts and other matches. With an empty box it lists the last 30 items opened from it. Before, results came in index order, so an exact match could fall past the 120-result limit.
- Go to Anything also matches camel-case initials (`PH` finds `PlayerHealth`) and letters in order with gaps (`plyhlth`), and it searches in the background so typing does not stall. Before, only exact substrings matched, and the search ran on the UI thread.
- A `global-metadata.dat` encrypted over the whole file with a repeating XOR key of up to 8 bytes is decrypted in memory when it is loaded. Before, it failed with a message asking for it to be decrypted first. This was checked on made-up files, not on a real encrypted game.
- Export Patched global-metadata.dat encrypts the file again with the same XOR key when the loaded metadata was XOR-encrypted, so a game that decrypts it at start still reads it.
- The assembler writes compare (`cmeq`, `cmgt`, `cmge`, `cmlt`, `cmle`, `cmhi`, `cmhs`, `cmtst`), shift (`shl`, `sshr`, `ushr`, `sshl`, `ushl`), `rev64`, `cnt`, `uaddlv`, `ld1` and `st1` with one to four registers, and scalar `scvtf` and `ucvtf` from a floating point register. Before, these lines showed as `.inst` words in the code editor and could not be typed.
- Method hooks have Multiply return value, which runs the original and multiplies an int, long, float or double result (int and long take a whole number or one over a whole number, such as 0.5), and Set argument, which forces one parameter to a value before the original runs. Both are saved to hook files and re-applied by Load Hooks. The Frida script skips them because they need the exported library. They were checked by assembling the generated code, not on a device.
- Analysis > Suggest Field Names... proposes names for fields whose names are obfuscated, taken from the field's type (a field of type `Rigidbody` becomes `rigidbody`), lists them for review, and applies the ones you tick as one undo step. The names are saved in the project. Fields with readable names are never changed. It has not been run in the app or on a real game.
- Navigate > Find Uses of Value... lists the code that uses a number (`5649`, `0x1611`, `-1`), a float (`1611f`), a quoted string, or a field or method by name. Numbers and floats are found in MOV, MOVZ/MOVN with MOVK, FMOV and literal pool loads, including floats loaded through an integer register. Values built from three or more instructions or with ADRP are not found. It was checked with made-up instructions, not on a real game.
- C# views and scripts no longer show `[CompilerGenerated]` on members with ordinary names, `[RequiredByNativeCode]` or `[ReflectedPropertyBag]`. Obfuscators add these to every member, so they said nothing. Compiler-made members, whose names contain `<`, still show `[CompilerGenerated]`.
- `UnityEngine.Object.op_Implicit(x)` is written as `x` in recovered C#, as Unity code writes it (`if (shadow)`). Before, it was written as a method call.
- A bool flipped with `^ 1` is written as `!b` where the value is known to be a bool, so `b = b ^ 1;` reads `b = !b;`. Bools the decompiler sees only as whole numbers are still written with `^ 1`.
- Constructors no longer show the `base();` call with no arguments, which C# makes by itself. Before, almost every constructor showed it.
- In a method that returns nothing, an `if` whose branch ends with `return;` before the rest of the method is written as `if`/`else`, without the `return;`. Before, these early returns made short methods hard to follow.
- Recovered C# leaves out `this.` before fields and methods when no local or parameter has the same name. Before, every member use started with `this.`.
- Adding or removing a handler on a delegate field reads `x.F += Handler;` or `x.F -= Handler;` in recovered C#. Before, it was written as a `Delegate.Combine` call followed by a null check and two assignments. Event `+=` and `-=` lines name the method directly instead of `new T(this.Handler)`. Event accessors that the game compiles into a lock-free loop are not changed.
- A local copied from an enum field or parameter is declared with that enum type, and comparing it with 0 names the enum member, as in `if (status != NetworkSpawnStatus.Queued)`. Before, such locals were `uint` or `int` compared with numbers. Locals used in arithmetic keep their number type.
- A struct rebuilt field by field from one value of the same type, such as `new Vector3(v.x, v.y, v.z)`, is written as `v`.
- Reading an auto-property's hidden backing field (`<Name>k__BackingField`) is written as the property, `x.Name`. Writing it is written as the property when the property has a setter. Before, the compiler's backing field name was shown.
- Types, scripts, methods, fields and properties can have a note, added with Note... in the sidebar's right-click menu. Notes are saved in the project by name, and a Notes group at the top of the Types tab lists them. Before, comments could only be put on instructions.
- The cross-references panel has Call, Jump and Data toggles that hide those references in both lists, and Enter on a selected row goes to its address. Before, every reference was always listed and only double-click opened one.
- `CppSpy.exe run <input> <script.csx>` runs a C# script against a library or package without the window, with the same names as the console (`Image`, `Fn`, `Disasm`, `Pseudo`, `XRefsTo`, `FindStrings`, `Print`), and prints its output. It exits with 1 when the script does not compile or throws. Before, scripts could only be run in the app.
- `CppSpy.exe dump <folder> --out <folder>` dumps every `.apk`, `.aab`, `.xapk` and `.so` in the folder, one after another, each into a subfolder of `--out` named after the file. A file that fails does not stop the others, and the exit code is 1 if any failed. Before, `dump` took one file.
- Assets > Compare Unity Assets with Another Build... compares the open package's Unity objects with another APK or asset file and lists each as changed, added, removed or unchanged, with a filter and CSV export. Objects are matched by type, name and order within the type, and count as changed when their size or bytes differ. It has not been run in the app or on a real game.
- Hooks > Load Hooks from Older Build... loads a hook file made for an older build of the game, opens that build, and finds hooks whose names no longer match by matching its classes and methods with the open build, as Match with Another Build does. Method, return-multiply, argument, custom, block-calls, script and callback hooks follow renamed methods and classes. Field and property hooks follow a renamed class but keep the member name. Hooks that still match by name are applied as Load Hooks does. Before, a hook whose class or method was renamed in an update could not be loaded. It has not been run in the app or on a real game.

## 1.3.1 - 2026-12-18

- The anti-cheat scan and the C# view no longer fail on a method whose default value is a ulong enum value above 9,223,372,036,854,775,807, such as AngleSharp's FilterSettings. Before, the scan stopped with "Value was either too large or too small for an Int64". The value is shown as an unsigned number.

## 1.3.0 - 2026-12-17

- Edit Code (asm) lets you add and remove lines. The listing has labels for the places a method jumps to, so jumps stay correct. Before, every jump was a fixed address, and adding one line sent the jumps after it to the wrong place.
- Edited code that is longer than the method goes into a new part of the library, up to 256 instructions. Before, it was refused.
- The code editor checks while you type, names the line of each error, and has Reset to original. Esc no longer closes it. Before, an error showed only on Apply, and Esc threw the edit away.
- In a method with try and catch blocks, adding or removing lines can break exception handling. Edited code has been checked byte for byte on two real games, but not run on a device.
- The assembler covers most of the instructions games use, including floating point, SIMD and vector instructions. In two real games, under 0.04% of instructions still show as raw hex, and no instruction changed when it was read and written back. Before, about 6% were raw hex, and 29% of methods had at least one such line.
- The assembler refuses extra operands, sp and xzr in the wrong place, and register sizes an instruction does not take. Before, some of these were accepted and written as a different instruction.
- Save Repaired global-metadata.dat writes a file with every table rebuilt. Before, nine tables were left empty and the default values were 4 bytes off, so other tools, and CPPSpy itself, saw the saved file as broken. This covers metadata versions 29 and 31.
- Save Repaired global-metadata.dat reads the saved file back before it reports success, and names any part that could not be rebuilt.
- Replaced strings are saved correctly in games with metadata version 35 and later. Before, the string table was written in a layout those versions do not use.
- The patched library, the metadata files, hook files and the Frida script are written to a temporary file first and then moved, and cannot be saved over a file that is open. Before, a failed export could leave half a file.
- The Frida script lists the hooks it had to skip and why. Before, they were left out without a note.
- Edit > Settings (Ctrl+,) has one window with four pages: Appearance, Background, Updates and News, and Files. Before, these options were spread over the Theme menu, the Help menu and two dialogs. The Theme menu is gone.
- The menus are shorter. Export, Assets and Analysis are menus of their own with no submenus, loading metadata is in the File menu, and Revert All Patches is in the Edit menu. The IL2CPP and Tools menus are gone.
- Show Android Manifest shows the summary and the XML in one view, with a Save XML button. Before, these were three menu items.
- Removed the IDA, Ghidra and rizin scripts and script.json, with their command line formats. CPPSpy does what they were for.
- Removed the build report, the IR dump, the method dump, the pseudo C dump, the diffable dump and the dump with caller counts. Export C# Dump is still there.
- Removed the DOT export of the control flow graph and the call graph. Both graphs still open in the app.
- Removed Deobfuscate BeeByte / Mfuscator Metadata and the Deobfuscate button. Load global-metadata.dat does the same repair.
- Function discovery checks known function addresses with a hash set and walks the code sections without LINQ. Before, every prologue and every bl target did a sorted-tree lookup and allocated a closure, which slowed loading of large libraries.
- Basic block building keeps block start addresses in a hash set. Before, it used a sorted set, which made the control flow graph of large functions slower to build. The blocks are the same.
- Finding the metadata and code registration searches the data sections with a vectorized scan and only checks the slots whose count can match. Before, every 8-byte slot was read through the address map, and on a 24 MB data section the search took about 87 ms instead of about 3 ms.
- Metadata names and C strings in the library are read with a vectorized search for the closing zero byte. Before, each name was scanned one byte at a time, and reading 600,000 names took about 440 ms instead of about 230 ms.
- LZ4 bundle blocks with repeated byte runs unpack faster. Before, matches that overlap their own output were copied one byte at a time.
- Case-insensitive byte search in Find in Unity Assets is several times faster. Before, every position was compared byte by byte.
- DXT, BC, ETC and ETC2 textures decode faster. Before, each 4x4 block was written to the picture one pixel at a time.
- ETC and ETC2 textures decode with less memory churn. Before, every 4x4 block allocated a new array for its base colours.
- Turning an address into a file offset or a section name is faster. Before, every lookup walked all segments and compared their type, and finding the section allocated a closure. Cross-references, the hex view and the registration search all do this many times.
- `CppSpy.exe info <file>` prints a summary of a library and its IL2CPP metadata, and `CppSpy.exe find <file> <pattern>` lists the types, methods, fields and string literals whose names match a wildcard pattern, with method RVAs. Both were checked on test data, not on a real game.
- Analysis > Copy Byte Signature copies a byte pattern for the open function that keeps working after a rebuild, because branch, call and address offsets are wildcarded and the pattern grows until it matches only once. Navigate > Find Byte Pattern... finds a pattern such as `1F 20 03 D5 ?? ?? ?? 94` in the code and opens the match. Both were checked on test data, not on a real game.
- The export button of a scene's object tree can save the whole tree, with transforms and every component's values, as JSON. It was checked on test data, not on a real game's scene.

## 1.2.0 - 2026-12-13

- Nested types in metadata version 104 and later are read with the entry size stored in the file. Before, CPPSpy assumed a smaller size, and in a Unity 6.6 game 3,760 nested types were attached to the wrong class.
- Enums whose metadata stores their number type as the base type, as newer Unity 6 builds do, get `System.Enum` as their base type. Before, the base type was the number type, and dummy DLL export stopped with an error.
- Games built with Unity 6.6 (IL2CPP metadata version 108) load with class and method names, the C# view and all exports. Before, CPPSpy refused the library, and the game opened without names. This was checked on one real game.

## 1.1.1 - 2026-12-12

- Games with an assembly whose method table is empty, such as builds that include `Unity.Burst.Unsafe.dll`, load their class and method names. Before, CPPSpy said the code registration was not found, and the game opened without names or the C# view.
- Generic method tables that include methods with no code are now matched exactly. Before, CPPSpy fell back to a guess, which could pick the wrong tables in some games.

## 1.1.0 - 2026-12-08

- Switching a type, script or function view to C++ no longer closes the app. Before, code folding stayed on the old text and the next redraw failed.
- Backgrounds show again when the wallpaper intensity was saved as 0%. The slider now starts at 10%. Before, every background was drawn fully transparent.
- Textures from Unity 2022.2 and later, including Unity 6, are read correctly. Before, most of them could not be shown.
- Large `data.unity3d` files are read in parts. Before, the whole file was unpacked into memory, and files over 2 GB were refused.
- The asset browser opens on pictures, sounds, models, text, scripts, scenes and other, with counts. Pictures show as a grid of thumbnails, sounds with their length and format, and models with their size. You can filter by file and size, and export everything that is shown.
- The picture viewer zooms and pans, shows single channels, mip levels, cubemap faces and normal maps, reads the colour under the mouse, copies, and saves PNG, JPG and TGA. Double-click opens a picture in its own tab.
- Sprites are cut out of their texture, shown and exported.
- More texture formats are read: BC4, BC5, BC6H, BC7, EAC, 16-bit, float, half and crunched, and cubemaps, texture arrays and 3D textures. Crunched textures and texture arrays have not been tested on a real file, and 3D textures from Unity 6 are refused.
- Sounds play in the asset browser, with a waveform, loop, volume and keyboard control. Vorbis sounds are decoded, and one or many sounds are saved as WAV or OGG. Before, Vorbis sounds could only be saved as FSB files.
- Video clips play in the asset browser and can be saved.
- Models show in 3D with their textures, wireframe, normals and skeleton. Selecting a game object shows all of its parts. Compressed meshes are read.
- Models, characters with bones, selected objects and whole scenes are exported as glTF (`.glb`) with materials and textures.
- IL2CPP > Analyze > Browse Scenes... lists the scenes of a game by name. The scene tree has a search box and an inspector that shows every component with its values and follows references into other files.
- Cameras, lights, colliders, shaders, project settings and most other Unity objects show their values, for Unity 2019.4 to 6. Before, they showed as hex. An object that does not match its layout is reported and not shown wrong.
- Materials, animations, animator controllers, physics materials, tags and layers have their own views. Every Unity class has its name. Before, most showed a number such as `class 64`.
- Textures can be replaced with a PNG or JPG, and sounds with a WAV. Save as New APK... writes a copy of the package with the changes. It must be signed with another tool, and it has not been tested in a running game. The changes button lists unsaved changes with undo.
- IL2CPP > Analyze > Find in Unity Assets... searches names, text, script values and bytes. Strings in Unity Assets... lists all readable text and marks webhooks and keys. Size and Duplicates Report... shows the largest and duplicate assets.
- Parameters can be renamed with N, as local variables can, in C# and C++ views. Exports keep the original names.
- Code views have Go to Line (Ctrl+G) and Copy As, and mark the other uses of the name under the cursor. Shift+F12 lists them. Switching between C# and C++ keeps your place.
- Light mode is readable. Before, text stayed white. There is an accent colour for the whole app, four new code colour schemes, a star colour, dim and panel sliders with a live preview, and a background picker with thumbnails.
- An unexpected error shows a window with details to copy, and the app keeps running. Help > Open Crash Log opens the log. After a crash, the welcome page offers to reopen the last file. Before, the app closed.
- Opening another file frees the assets of the previous one. Before, they stayed in memory.
- Script export writes the C# and C++ files into separate folders named `c#` and `cpp`, and gives each script its own decompiling time. Before, both kinds were in one folder, and all scripts shared ten minutes, so later scripts in a large game had no code.
- Opening a script tries every method again. Before, a method that had taken too long in another view was left out.
- Exports and asset loading use every processor core, and script export spends at most two minutes on one script. Before, one core was left free.
- C++ script and type views have the same size and time limits for each method as C# views. Before, one very large method could hold up the C++ view.
- Decompiled C# and C++ have fewer needless casts and brackets, and whole numbers are written with the sign and size of their type, such as `5U` or `5L`.
- Jumps to the next line, and labels that nothing jumps to, are left out of decompiled code.
- Cleanup of decompiled code covers the inside of `for`, `foreach` and `do` loops, and `throw;` is recognised inside loops and nested `try` blocks.
- A widening that the surrounding calculation drops again is left out of decompiled code.
- A narrowing that does not change a variable is left out of decompiled code.

## 1.0.0 - 2026-12-07

- Scan for Anti-Cheat Checks no longer gets stuck near the end. If a method cannot be decompiled within 10 seconds, its machine code is checked for the same signals instead, so no method is skipped. The status bar shows which class is being checked, and Cancel works at once. Before, one very large method could run without end.
- Find in Decompiled Code and Index Field Reads and Writes skip methods that take more than 10 seconds, and type and script views show a note in place of their code. Opening the method on its own still decompiles it without a limit.
- The Unity Scripts (Assets) export writes compiler-generated names as valid C#, such as `_Health_k__BackingField`. Before, those files had syntax errors. Code views and dumps keep the original names.
- C# output for metadata versions 24.2 to 28 shows the names of custom attributes, without their arguments. Before, it showed none.
- Opening an IL2CPP game whose metadata is missing, unusable or hidden by a protector shows a message that says why names and the C# view are not available. Before, the status bar only said "ready", and once the metadata banner had been dismissed it stayed hidden for every file opened after it.
- Libraries with most of their section table removed, as some protectors do, have all their data read. Before, a few leftover sections were taken for the whole table, so most strings were missing and the IL2CPP tables could not be found.
- Large blocks of encrypted data in such a library are named `.encrypted` and are not searched for strings.
- IL2CPP > Analyze > Compare with Another Build... opens an older build and lists the types, methods, fields and strings that were added, removed or changed. Select one to see the code of both builds side by side. Code that only moved is not listed. The list can be exported as a report.
- IL2CPP > Analyze > Browse Unity Assets... lists the objects in a game's Unity asset files, with a filter, a preview and an export. For an object that runs a game script, the saved field values are decoded with the game's own types and can be exported as JSON. This needs metadata version 29 or later, unless the file holds Unity's type information. Bundles can use LZ4 or LZMA compression.
- The asset browser shows textures as pictures. It reads uncompressed, 16-bit, ETC, ETC2, ASTC, DXT1 and DXT5 textures. Crunched textures and HDR ASTC blocks are not decoded.
- The asset browser exports textures as PNG, sounds as WAV, meshes as OBJ and fonts as TTF, OTF or TTC. Sounds in Vorbis and other compressed formats are written as FSB files, which other tools can play. Compressed meshes, and meshes from before Unity 2018, are skipped. All the files in a bundle can be exported too.
- Asset files that hold Unity's type information show the values of almost any object, and export them as JSON.
- Assets can be edited from the right-click menu of the asset browser: replace an object with a file, edit a text asset or edit the saved values of a script. Save Edited File... writes a new copy and leaves the original alone. The copy has to be put into the package and signed with another tool. It has not been tested in a game.
- The asset browser shows the game objects of a file as a tree, the position, rotation and scale of each one, and which objects in the same file refer to the selected one.
- Open Class in the asset browser opens the class of a script object, and Find Assets That Use This in the sidebar lists the objects that use a class.
- File > Show Android Manifest..., Export Android Manifest... and Show Manifest Summary... read the manifest of an APK. The manifest of an `.aab` is not read.
- IL2CPP > Analyze > Type Hierarchy... shows the base classes and interfaces of a type, the types that derive from it or implement it, and the overrides of a method. It is also in the right-click menu of the sidebar.
- Local variables in decompiled C# can be renamed from the right-click menu or with N. The names are saved in the project, and Undo works. Parameters cannot be renamed yet.
- `CppSpy.exe dump <file> --out <folder>` writes dumps from the command line, without opening the window. `CppSpy.exe --help` lists the options.
- IL2CPP > Export > Other Tools > Export rizin Script writes names and strings as a script for rizin or radare2. It has not been run in either.
- `.xapk`, `.apks` and `.apkm` bundles open, and the library and metadata are found inside split APKs, AABs and OBBs. If there are several `libil2cpp.so` files, you are asked which one to open. Before, these bundles were refused.
- Metadata versions 35 to 37 and 104 to 107 (Unity 6) load. Versions 104 to 107 have not been tested against a real build. Version 108 is refused with a message when it is attached.
- Metadata versions 38 and 39 read string literals and assemblies correctly, and small builds use the right index sizes. Before, string literals were empty and the assembly fields were shifted.
- x86_64 libraries open for types, strings, dumps and names. Decompiling, disassembly, patches, hooks and code scans need arm64-v8a code and are off for them. Before, these libraries were refused.
- A library that was cut short keeps the headers, sections and symbols that fit, with a load warning. Before, one entry past the end of the file dropped all of them.
- A damaged `.eh_frame` record is skipped on its own. Before, the first bad record dropped every later one, so functions could be missed.
- Return value hooks accept structs of up to four float or double fields, such as Vector2, Vector3, Color and Quaternion. Type the numbers in order, such as `1, 0.5, 0`. Before, these methods could not be hooked.
- Cleanup code that only releases resources is decompiled as `finally`. Before, it was written as a `catch` that threw again.
- Vector shuffles, compares, conversions, rounding, bitwise logic and single-register `ld1` and `st1` are decompiled. Before, each was shown as inline assembly.
- Export DLLs writes the default values of fields and parameters. Before, constants loaded as zero.
- Reopening a saved project brings back the function, type and script tabs that were open. Each one loads when you select it.
- After a patch, only the visible tab is rendered again, and the others when you open them. Before, every open tab was rendered at once.
- The Pseudo C view and the folding marks in code views are worked out in the background. Before, opening a large function or type could freeze the window.
- The decompiler keeps the last 1,024 managed methods and the last 1,024 native functions in memory. Before, it kept every one you opened.
- Opening a large library is faster. On 100 MB of synthetic code, cross-references took 2.0 seconds instead of 10.3, strings 1.6 instead of 3.0, and finding functions 4 or less instead of 15 or more. Cross-references are built once when a file opens, instead of up to three times, and packages are unpacked without freezing the window.
- Search is ready almost at once. On the same code, its index took 69 seconds to build in the background. Exact matches are listed first, then names that start with the text, then shorter ones.
- Adding, removing or turning off a hook or patch only scans the code it changed. Before, the whole library was scanned each time, with the window frozen.
- The C# dump and both script exports use all processor cores.
- The window's own code is compiled ahead of time so that CPPSpy starts faster. The download is about 6 MB larger.

## 0.9.0 - 2026-12-07

- The Theme, IL2CPP, Hooks, View and Help menus are grouped into submenus, such as IL2CPP > Metadata, Analyze and Export. Before, each listed every command at once, and IL2CPP showed more than 20.
- Scan for Anti-Cheat Checks is much faster on large games. It now finds the methods that call a relevant API or use a relevant string first, and decompiles only those, on all but one CPU core. Before, it decompiled every method of every class on one core, which could take many minutes, and after 10 minutes it skipped the methods that were left.
- The anti-cheat scan can be cancelled from the status bar.
- IL2CPP > Find in Decompiled Code... searches the recovered C# of every method and lists up to 1,000 matching lines. Double-click one to open the method. Methods with more than 256 KB of code are skipped. Before, only the open view could be searched.
- Edit > Undo and Edit > Redo (Ctrl+Z and Ctrl+Y) step through the last 100 renames, comments and bookmarks. Before, each had to be changed back by hand.
- Analysis > Call Graph lists the callers and callees of the current function, two levels each way. Analysis > Export Call Graph as DOT... writes it as a Graphviz file. Calls through interfaces and virtual methods are not listed.
- Lock value works on static fields. Before, they were refused. A read that the decompiler moved elsewhere can be missed.
- Block calls on a void method also stops tail calls, by turning each jump to the method into a return. Before, the method still ran for those.
- Hooks > Check Hook File... reports which hooks in a file would apply to the open build, and why the others would not, without changing the project.
- Right-click a patch in the Binary tab and choose Revert patch to undo only that patch. Before, the only way was Revert All Patches, which also cleared every hook and string edit.
- IL2CPP > Export Pseudo C (all functions)... writes the pseudo C of every function to one file.
- Pseudo C sorts the string list once per file. Before, it sorted it again for every function.
- IL2CPP > Export String Literals (CSV)... writes every string literal with its number of uses and its first use.
- Tools > Export Secrets Report... saves every secret finding with its location and full text. Before, the Secrets tab showed only a short preview.

## 0.8.9 - 2026-12-07

- Patch instruction, Edit code (asm) and custom asm hooks accept `csel`, `cset`, `csetm`, `csinc`, `csinv`, `csneg`, `mul`, `madd`, `msub`, `udiv`, `sdiv`, `lsl`, `lsr`, `asr`, `ubfx`, `sbfx`, `sxtw`, `neg`, `mvn` and `tst`, and the condition names `hs` and `lo`. Before, these were refused, and the Edit code listing showed them as `.inst` words.
- They also accept post-index and pre-index loads and stores, such as `ldr x30, [sp], #16` and `str x0, [sp, #-16]!`, and the unscaled `ldur`, `stur`, `ldurb`, `sturb`, `ldurh` and `sturh`. Before, a post-index operand was ignored without an error, so `ldr x30, [sp], #16` was written as `ldr x30, [sp]`.
- `ldrb`, `strb`, `ldrh` and `strh` refuse an x register, and loads and stores with extra operands are refused. Before, both were accepted.
- Block calls and Lock value accept whole numbers that one instruction can load, such as 0x10000, 0x80000000 or -65537, and 0 for floats. Before, they refused whole numbers outside -65536 to 65535 and refused 0 for floats.
- Custom asm hooks keep `ldrsw` and float or vector literal loads working when they are in the first 16 bytes of the hooked method. Before, those loads were copied unchanged and read the wrong address.
- Load Hooks replaces a hook the project already has for the same target. Before, each of those entries failed with "already patched". If the new value cannot be applied, the earlier hook is put back and the report says so.
- A hook file with an entry that is not a hook is refused with a message that names the file, and an entry with missing fields fails with its own reason. Before, both could crash Load Hooks.
- Patch instruction and Patch bytes refuse a range that overlaps a patch already in the file. Before, the overlapping patch was written anyway, and Revert All Patches could leave bytes of the earlier patch in the file. Patching the same range again still replaces that patch.
- Decompiled code shows exclusive and atomic instructions (`ldxr`, `stxr`, `ldaxr`, `stlxr`, `ldadd`, `ldclr`, `ldeor`, `ldset`, `swp` and `cas`) as memory reads, writes and compares. Before, each was shown as inline assembly. A store-exclusive is treated as always succeeding. Exclusive pairs and the min and max atomics are still shown as assembly.
- The decompiler no longer turns a 64-bit left shift into a 32-bit shift when the amount is 32 or more or is not a constant. Before, a shift by 40 that was read as 32 bits was written as a shift by 8, which gives a different value.
- C# output writes member and parameter names that are C# keywords, such as `event` or `default`, with an `@` in front. Before, they were written bare, so the C# dump and the Unity Scripts (Assets) export had syntax errors for them. Calls to a method with such a name are still written without the `@`.
- Damaged default values and attribute data in `global-metadata.dat` are left out of the C# output. Before, they could stop it with an error.
- Export DLLs replaces path characters and Windows-reserved names in the file names, and gives repeated names a `_2` suffix. Before, the name in the metadata was used as it was, so a name with a drive letter or `..` could write outside the folder you chose, and two modules with the same name overwrote each other.
- Cross-references include `ldrsw`, `prfm` and float or vector loads from the literal pool. Before, only the 32- and 64-bit integer loads were listed.
- The update check no longer offers a release older than the running build. Before, a build newer than the latest release was offered that older release as an update.

## 0.8.8 - 2026-12-06

- Search Everything finds instructions in libraries of any size. Before, libraries with more than 24 MB of executable code were skipped, the status bar said "instruction search skipped: large library", and the Instructions filter found nothing.
- Instructions are scanned when you search instead of being indexed after a file loads, so smaller libraries build their search index with less work and memory. Symbol, string and comment matches are listed first while the scan runs, and changing the query stops the old scan.
- Instruction search reads the patched bytes. Before, it could still list the instructions from before a patch or hook.

## 0.8.7 - 2026-12-05

- Hooks can be turned off and on again from the Hooks tab's right-click menu or Hooks > Turn Hook On or Off. Turning a hook off puts the original bytes back and keeps the hook in the list, marked (off). Before, the only way to undo a hook was to remove it.
- Double-clicking a hook in the Hooks tab opens the method, class, field or string it changes.
- Field locks now handle pair stores (`stp`) that write the field and a neighbour. The store becomes a single store of the neighbour. Before, these writes were left alone, so the field could still change.
- Hooks > Hook Methods by Name... hooks every method whose name matches a pattern with `*` and `?`, such as `get_Is*Premium*`, with one return value. It lists the matches first and refuses more than 500. Methods that share code are skipped.
- Loading a hook file and hooking by name rebuild the cross-references once at the end instead of after every hook.
- Hooks > Export Frida Script... writes a `.js` file that applies the hooks' bytes in the running game with Frida. String replacements and custom asm hooks are not included. The script has not been run on a device.

## 0.8.6 - 2026-12-05

- The window stays responsive while the video background plays. Every piece of text had its own drop-shadow effect, and the video made the window redraw all of them on every frame. The shadows are gone, so text over a bright background has less contrast than before. The star field is drawn once and cached.
- Opening a class tab no longer freezes the window while the class is decompiled. Before, it could block for up to 6 seconds. The tab shows "Decompiling..." and fills in when it is done. The Pseudo C view of a function is generated in the background too.
- Switching sidebar tabs builds the Types, Scripts, Functions, Strings and Binary trees in the background. The Secrets scan also runs in the background. Before, each one blocked the window the first time it was opened.
- The glass buttons update once after each layout change instead of on every layout pass.
- The menus no longer read the hook list from the project file each time they check which commands are available.
- The video background pauses while the window is minimized.
- Hook > Block calls... on a method replaces every direct call to it with one instruction: nothing for void methods, or a fixed return value. The method itself is not changed, so this works when its code is shared with other methods. Tail calls are left alone and counted.
- Hook > Disable Unity callbacks... on a class stops only the Unity messages you name, such as Update, FixedUpdate or OnTriggerEnter. The default is the per-frame ones: Update, LateUpdate, FixedUpdate and OnGUI. Names that are not Unity messages are refused.
- Both new hooks are saved in hook files and found by name when a hook file is loaded.
- There is now a test project, `tests/CppSpy.Core.Tests`, with 52 tests for the hook encoders, the field access decoder, the trampoline relocation and the callback parser. `scripts\check.ps1` runs it.

## 0.8.5 - 2026-12-05

- Hooks > Save Hooks... writes the project's hooks to a `.hooks.json` file, and Load Hooks... applies one to the open build. Hooks are matched by name, not address, so a hook file made for one version of a game can be loaded into an update. Methods are matched by class, name and parameter types; properties and fields by class and name; scripts by class; strings by their original text. Edited code (asm) is not saved, because it is tied to its build. Hooks that cannot be applied are listed with the reason. Hooks made before this version have no names and are not saved.
- Hooks > Export Hooked Game Files... writes the patched library and the patched `global-metadata.dat` into one folder under their original names.
- Return value hooks accept enum member names, such as `Idle`, and hex numbers, such as `0x10`. A number that does not fit the return type is refused. Before, it was cut off without a message. `1`/`0`, `yes`/`no` and `on`/`off` work for bools, and `1.5f` works for floats.
- Hooking a method, property or field again shows the current value and replaces the hook. Before, it failed because the code was already patched.
- Lock value on a field also changes unscaled loads and stores (`ldur`, `stur`), and leaves loads and stores through the stack pointer alone. Before, it could change a local variable that had the same offset as the field.
- Lock value on a property says when its setter was also stopped. A property without a getter gives a message instead of doing nothing.
- Replacing a string with its original text removes the replacement.

## 0.8.4 - 2026-12-05

- A custom hook works on methods that start with a conditional branch (b.cond, cbz, cbnz, tbz or tbnz). Before, those methods were refused.

## 0.8.3 - 2026-12-03

- Right-click a tree item and its menu acts on that item. Before, it acted on the item you last clicked.
- Hook managed methods from the Functions tab, not only from the Types tab.
- New Hooks menu. Show Hooks (Alt+6) opens the Hooks tab. The hook entries act on the item selected in the sidebar.

## 0.8.2 - 2026-12-02

- Double-click a string literal to open the first code that loads it. The status bar says how many uses there are; Find Usages lists them all.

## 0.8.1 - 2026-12-02

- Right-click a method in the sidebar and choose Hook > Return value or skip, or Custom hook (asm). A custom hook runs your arm64 code instead of the method, and `bl {original}` calls the original.
- Right-click a method and choose Hook > Edit code (asm). The method's arm64 listing opens, and the edited code is written in place and padded with NOPs. It must fit in the method's existing bytes. Lines the assembler cannot write stay as `.inst` words.
- Right-click a property or field and choose Hook > Lock value. The property getter or the field reads always return the value. The field's writes are removed in the methods that use it.
- Right-click a class or script and choose Hook > Disable script. Each of its methods returns a default value.
- Right-click a string literal and choose Hook > Replace string. Export Patched global-metadata.dat writes the new strings.
- The new Hooks tab in the sidebar lists every hook. Remove hook undoes one.
- Export Patched .so writes the custom hook code into a new segment of the file. Revert All Patches undoes every hook.

## 0.8.0 - 2026-12-02

Merged from the fork by freshbreadd:

- IL2CPP > Export Unity Scripts (Assets) writes the scripts as C# into `Assets/CppSpy/Generated` inside a Unity project folder, one folder per namespace, with an assembly definition. Code that could not be recovered is written as `throw new NotSupportedException(...)` so every file parses, and each file is checked with the C# parser. Syntax errors are listed when the export ends. The normal views and exports still show the readable form.
- On ARM64, strings passed to native functions in argument registers become cross-references, and the pseudo-C shows them as literals in the call. Small constant arguments are shown too.
- Functions that start with a BTI instruction are found on ARM64 builds.
- A function with more than one symbol name keeps the others as aliases. Search and Go to Address find it by any of them.
- A call into shared code that belongs to one method, or to one generic instance, is written as a call to that method. When several methods share the code, a comment lists them before the call.
- Float operands and float parameters get the `float` type in recovered C#. Native functions get parameter and return types guessed from how the registers are used.
- The generic method table is validated before it is used, and its entry size is detected. If validation fails, the old search is used, so generic methods do not go missing.
- `break` and `continue` are no longer dropped when a branch leads straight out of a loop, and empty `else` blocks are removed.
- InternalCall methods are shown as `extern` declarations without a body.

## 0.7.9 - 2026-12-02

- On the first start after an update, CPPSpy deletes the older CPPSpy exes in its folder, such as `CppSpy (2).exe` from earlier downloads. They are recognized by their version information, whatever their file name. Newer copies, copies that are open and files in other folders are left alone. The status bar names what was deleted. Before, an update replaced only the copy you ran, and other downloads stayed.
- Each start deletes the native libraries that other versions unpacked to `%TEMP%\.net\CppSpy`, about 15 MB per version. Folders with a file in use are skipped.
- Help > Remove Older Copies of CPPSpy... lists the older copies in the folder and moves them to the Recycle Bin if you press Yes.

## 0.7.8 - 2026-12-02

- A maximized window stays inside the screen's work area. Before, it covered the taskbar, which Windows then treated as a full-screen app and showed as a blank dark bar. With an auto-hiding taskbar, a 1-pixel edge is left free so the taskbar can still slide out.
- Corners are less round: buttons, the command palette, the announcement and update popups, control-flow graph blocks, the colour squares in the sidebar and the text selection. Text boxes, menus and popups from the Windows theme use smaller radii too, where the theme allows it.

## 0.7.7 - 2026-12-02

- Recovered C# decompiles exception handlers. Code covered by a handler sits in a `try` block, followed by its `catch` or cleanup block, and a handler that rethrows ends in `throw;`. The C++ view writes `catch (Il2CppExceptionWrapper&)` or `catch (...)`. The catch block still shows the runtime's type checks rather than `catch (SomeException e)`, and `finally` shows as a cleanup handler. The handler list from 0.7.6 above the body is gone.
- `foreach` loops are recovered when the enumerator's `Dispose` runs in a cleanup handler.
- Find Usages: right-click a method, field, type, property, event or string literal in the sidebar to list the code that calls, references, reads or writes it. Double-click a row to go there. Calls and references come from the IL2CPP usage slots and the cross-references. Field reads and writes come from a scan of every method (IL2CPP > Index Field Reads and Writes), which can be cancelled and is not saved in the project.
- IL2CPP > Match Methods with Another Build opens a second build, pairs its types and methods with this one by name, shape, signature and string literals, and shows how many matched. If you apply it, the other build's type and member names are applied here as a deobfuscation map, and its function renames and comments are copied to the matching functions. Matches are structural guesses, so check the ones you rely on.
- IL2CPP > Export il2cpp.h writes the types as plain C structs: one struct per class with its object header, fields at their real offsets with padding between them, and a static-fields struct for each type that has them.
- The IDA and Ghidra scripts also apply a C prototype to each method (`this`, the parameters and the `MethodInfo*`) using the types from `il2cpp.h`, and add each string literal as a comment where it is used. Parse `il2cpp.h` in IDA or Ghidra before running the script, or the prototypes are skipped.
- Metadata versions 24 to 26 (Unity 2019 and 2020.1, metadata 24.2 and later) and 28 load. Neither has been tested against a real build. Metadata 24.0 and 24.1 (Unity 2018) are still refused, with a message saying why.
- Generic method tables with 12-byte entries (metadata before 24.5 and 27.1) are read with the right stride, and by-ref types in metadata before 27 are read from the right bit.

## 0.7.6 - 2026-12-02

- Async methods show the decompiled body of their state machine's `MoveNext()` instead of a stub, with a first line that names the state machine. Iterator methods do the same.
- Methods with exception handlers list each catch or cleanup handler, with its address and the code range it covers, above the body. The handler code itself is not decompiled yet. Before, it was left out without a note.
- `.eh_frame` records now carry their LSDA address, and a damaged `.eh_frame` no longer stops function discovery with an error.
- Buttons, the command palette, and the update and announcement popups have slightly smaller corner radii.
- IL2CPP > Apply Deobfuscation Map reads a Cpp2IL-style map (`obfuscated;deobfuscated` per line, plain or gzipped) and shows the clean names for types, namespaces, methods, fields, properties and events in dumps, exports and the sidebar. The original names stay in the function symbols for searching.
- Export Dummy DLLs and Export Normal DLLs add Cpp2IL's call analysis attributes to each method with code: `CallerCount`, `Calls`, `CallsUnknownMethods`, `CallsDeduplicatedMethods` and `DeduplicatedMethod`, in the `Cpp2ILInjected.CallAnalysis` namespace of each assembly. Calls come from the cross-references, `bl` and tail-call `b` only. The C# dump writes the same attributes when `CSharpOptions.CallAnalysis` is set, and is unchanged by default.

## 0.7.5 - 2026-12-02

- Libraries with damaged or forged section headers load from their program headers instead of failing. A broken symbol, version, or relocation table is skipped and the rest of the file still loads. What was skipped is shown in the status bar and listed under Load warnings in the build report.
- Section counts and name indexes stored in section 0 (more than 65,279 sections) are read.
- Metadata whose types, methods, or assemblies point outside their tables loads with those ranges emptied, instead of failing later in a view. The counts are listed under Load warnings.
- A damaged `.apk` or `.aab` entry gives an error that names it instead of a crash. If only the archive's `global-metadata.dat` can't be read, the library still opens without it.
- The control-flow graph resolves clang and gcc jump tables (`ldrb`, `ldrh` and `ldrsw` entries) and draws one edge for each switch case. Tables it can't resolve keep the inferred edges.
- The disassembler keeps one Capstone handle per thread instead of opening one on every call, which speeds up the search index and the decompiler.

## 0.7.4 - 2026-11-30

- The announcement popup has a glass look. Its background is the blurred view behind it, under a dark tint, the same as the buttons.

## 0.7.3 - 2026-11-30

- Announcements appear within about 10 seconds of a push to `main`. CPPSpy checks the tip of `main` every 10 seconds and downloads `docs/Announcements.md` only when it changes. Version 0.7.1 checked every 2 minutes, and GitHub's 5-minute cache could add up to 5 more minutes.
- The check uses GitHub's git endpoint, not the REST API, so it does not count against the API's hourly limit. PRIVACY.md describes what is sent.

## 0.7.2 - 2026-11-30

- The announcement popup shows its text in white. Some headings and quotes were black or grey before. Links are light blue.

## 0.7.1 - 2026-11-30

- The announcement check runs once at start and then every 2 minutes. Version 0.7.0 checked every 3 seconds, which made many requests to GitHub. A new announcement can take up to about seven minutes to appear: up to two minutes for the check, plus up to five minutes for GitHub's cache.

## 0.7.0 - 2026-11-30

- Announcements: while CPPSpy is open, it checks `docs/Announcements.md` on the `main` branch every 3 seconds. When the content changes, a popup shows it. The file is Markdown: headings, lists, tables, code, and links are rendered. Images are not loaded; each shows as a link to its address. The first check records the current content without a popup. Closing a popup records its content, so the same version does not show again.
- Help > Announcements... shows the current file on demand. Help > Watch for announcements turns the watch off or on.
- The watch makes a request every 3 seconds while CPPSpy is open. The requests are conditional, so most come back as "not changed". PRIVACY.md describes exactly what is sent.

## 0.6.0 - 2026-11-30

- Export Normal DLLs writes the same assemblies as Export Dummy DLLs, with IL for the methods it can recover: straight-line code, field access, calls and object creation between methods in the dump, integer and float arithmetic, and comparisons. Every other method keeps the `throw null` stub. `il_recovery.txt` in the output folder lists each method as emitted or stubbed, with the reason. On the test game, 59,323 methods are recovered and 157,347 are stubs. The export takes several minutes on a large game. The recovered IL is checked for stack depth and branch targets, but not with a full IL verifier, and the DLLs haven't been opened in a decompiler.
- The ELF loader reads Android packed relocations (APS2 and RELR). These are untested, because no packed sample was available.
- The C# dump writes static array fields (HasFieldRVA) with their initial bytes, such as `= new byte[] { 0x01, 0x02 }`.
- Names follow Cpp2IL's rules for shared and obfuscated names. A type whose name is unique gets `Unique`, and types that share a name get 0, 1, 2, and so on. This changes names in dumps: on the test game, 152 lines change. Enum constants with obfuscated names are named `EnumValue{value}`, with a minus sign written as `Minus`. The test game has none of these, so that path isn't exercised.
- Metadata version 38 is read with the version 39 parser, with 4-byte parameter indices. This is untested, because no version 38 sample is available. One-byte and two-byte indices are read as unsigned, so values from 128 to 254 are no longer read as negative numbers in version 39.

## 0.5.0 - 2026-11-30

- Export Dummy DLLs writes one .NET assembly for each game assembly. Each one has the types, fields, methods, properties, and events with their signatures, so a decompiler can browse the game's types. Every method body throws `null`. The dummy DLLs don't include the game's code, and the normal DLLs with recovered code aren't in this release.
- The C# dump writes `nint` and `nuint` for native-integer types, instead of `IntPtr` and `UIntPtr`.
- Fields that have a default value in the metadata show it in the C# dump, not only `const` fields.

## 0.4.0 - 2026-11-30

- The C# dump shows custom attributes above types, fields, methods, properties, and events, such as `[RequireComponent(typeof(Rigidbody))]` and `[Tooltip("...")]`. This needs metadata version 29 or later. If an argument can't be read, that attribute and the rest on the same member show only their names.
- Export Diffable C# Dump writes one file meant for diffing two builds. It leaves out addresses, tokens, and type indexes, and it sorts members and types by name.
- Builds with method table entries outside the mapped image load instead of failing, which fixes metadata version 31 builds.

## 0.3.1 - 2026-11-29

- Every build produces one `CppSpy.exe`, in Debug and in Release. The release is the same file.
- The release script publishes the same single exe, with its SHA-256 in `SHA256SUMS.txt`.

## 0.3.0 - 2026-11-29

- First public version.
- First-run page: a welcome note to pick a background, give an optional star rating, and save. A start page has buttons to open a library or a project, and a list of recent files.
- IL2CPP names for obfuscated members: types, methods, fields, properties, and events get Cpp2IL-style stable names, such as `Method_Public_Void_String` and `field_Private_Int32`. The names come only from the metadata, so the same input gives the same names on every run.
- Build Report export: IL2CPP > Export Build Report (Markdown) writes a Markdown summary of the loaded build.
- Libraries that are not arm64-v8a are refused with a message that says so.
- Update check: on start, CPPSpy compares the hash of its exe with the latest release, and offers the update with its update log. Help > Check for updates runs it on demand. The check can be turned off under Help.
- One file: a release is a single `CppSpy.exe`, with the background video inside it.
