# Changelog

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
