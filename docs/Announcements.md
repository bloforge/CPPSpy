# Announcements

## 2026-12-02: 0.8.0

0.8.0 is out. CPPSpy should offer the update on start, or use Help > Check for updates. Most of this release comes from freshbreadd's fork, thanks!

- IL2CPP > Export Unity Scripts (Assets) writes the scripts as C# into a Unity project's Assets folder, with an assembly definition and a syntax check
- strings passed to native functions show up in cross-references and as literals in the pseudo-C
- more functions are found on ARM64 builds, and functions with several symbol names can be searched by any of them
- more calls into shared code are shown as the method they call, and float values get the right types
- fixes for dropped `break`/`continue` in loops and empty `else` blocks

[Release notes](https://github.com/bloforge/cppspy/releases/tag/v0.8.0)

## 2026-12-02: 0.7.9

0.7.9 is out. CPPSpy should offer the update on start, or use Help > Check for updates.

- updating now removes the older CPPSpy exes in the same folder, like `CppSpy (2).exe` from earlier downloads
- the temp files old versions left behind (about 15 MB each) are cleaned up on start
- Help > Remove Older Copies of CPPSpy... does the same cleanup on demand

[Release notes](https://github.com/bloforge/cppspy/releases/tag/v0.7.9)

## 2026-12-02: 0.7.8

0.7.8 is out. CPPSpy should offer the update on start, or use Help > Check for updates.

- maximizing CPPSpy no longer blanks the taskbar
- buttons, popups and menus are less rounded

[Release notes](https://github.com/bloforge/cppspy/releases/tag/v0.7.8)

## 2026-12-02: 0.7.7

0.7.7 is out. CPPSpy should offer the update on start, or use Help > Check for updates.

- try/catch is decompiled: recovered C# shows try blocks with their catch and cleanup code, and `throw;` for rethrows
- Find Usages: right-click a method, field, type or string to see where it is called, read, written or referenced
- IL2CPP > Match Methods with Another Build carries names, renames and comments over from an older build
- IL2CPP > Export il2cpp.h, and the IDA and Ghidra scripts now apply method prototypes and string comments
- metadata from Unity 2019 and 2020.1 (versions 24 to 26) and version 28 now load (untested, so report anything odd)

[Release notes](https://github.com/bloforge/cppspy/releases/tag/v0.7.7)

## 2026-12-02: 0.7.6

0.7.6 is out. CPPSpy should offer the update on start, or use Help > Check for updates.

- async and iterator methods now show their real code (the state machine's MoveNext) instead of a stub
- methods with try/catch list their exception handlers above the body
- IL2CPP > Apply Deobfuscation Map loads a Cpp2IL-style name map
- the DLL exports carry Cpp2IL's call analysis attributes (CallerCount, Calls and more)
- buttons and popups are a little less rounded

[Release notes](https://github.com/bloforge/cppspy/releases/tag/v0.7.6)
