# Contributing

Thanks for looking at CPPSpy. This file says how to build it, how to check it, and what a change needs.

## Set up

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download). `global.json` asks for 10.0.100 or newer.
2. Pick one way to build:
   - Visual Studio 2022 17.12 or newer, with the .NET desktop development workload.
   - The `dotnet` command line.
3. Clone the repository and build it:

   ```
   dotnet build CppSpy.sln
   ```

The app (`src\CppSpy.App`) is a WPF program and needs Windows. The Core library (`src\CppSpy.Core`) has no WPF references and builds on any OS.

## Run the checks

On Windows:

```
scripts\check.ps1
```

This runs `dotnet format --verify-no-changes` when it is available, builds the solution in Release, and runs the tests when a test project exists. There is no test project yet, so that step is skipped with a message. It stops at the first failure. CI runs the same checks from `.github/workflows/ci.yml`.

## House style

Read these points before you change code:

- Plain names. `PascalCase` for types and members, `camelCase` for locals and parameters, `_camelCase` for private fields.
- Expected failures return a `Result`. Unexpected ones throw. Messages are lowercase with no trailing period.
- Comments are rare. Write one only when the code alone does not say why.
- The Core library has no WPF references.
- No emoji and no exclamation marks.
- Keep changes small. Do not reformat code you did not change.
- Do not add a dependency without asking first.

## What a change needs

- `scripts\check.ps1` passes.
- A line in the `Unreleased` section of [CHANGELOG.md](CHANGELOG.md) if the change alters behavior.
- Small commits with short, factual messages.
- For a change to IL2CPP metadata handling, say which Unity version and which IL2CPP build type you tried it on.

## Release builds

`scripts\build_release.ps1` publishes the single-file `CppSpy.exe` for win-x64 and writes `SHA256SUMS.txt` next to it, both in `dist\`. `scripts\verify_release.ps1` checks a downloaded exe against that file.

## Announcements

To tell users about a change, edit `docs/Announcements.md` and push it to `main`. Every running copy of CPPSpy checks the file every 2 minutes and shows a popup when its content changes. The file is Markdown, so headings, lists, tables, code, and links work. Images are not loaded.

- Write the file as a whole. Each change replaces what users see, so keep the newest announcement at the top, and keep it short.
- A new popup appears only when the content changes. Changing one word shows the popup again, so change the file once per announcement.
- Links must be `https`. Other links show as text.
- GitHub caches the raw file for about five minutes. A change can take up to that long to reach a running copy.
- Test the Markdown on a fork or in a preview before you push it to `main`, because every running copy reads it.

## Pull requests

- Say in the pull request what you changed and what you did not test.
- Keep one change in each pull request.
