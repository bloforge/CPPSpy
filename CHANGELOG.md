# Changelog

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
