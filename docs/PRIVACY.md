# Privacy

CPPSpy reads the files you open and writes the files you save. It does not send anything anywhere.

## What is read

- **The file you open**: a `.so`, `.apk`, `.aab`, or `.cppspy` file, read from the path you pick. An archive is read in memory. Nothing is unpacked to disk.
- **The metadata file**: `global-metadata.dat`, from inside the archive, from a path you pick, or from a nearby folder. The app looks in the folder of the library and up to four folders above it, for `global-metadata.dat` and for `assets\bin\Data\Managed\Metadata\global-metadata.dat`.
- **A sibling project**: when you open a `.so`, the app looks for `<file>.cppspy` next to it, and loads it if it is there.
- **A script file**: a `.csx` or `.cs` file, only when you choose **Run Script**.
- **A wallpaper file**: a picture or `.mp4`, only when you choose one. The path is saved in the settings file. The picture is not copied.
- **Settings**: `%APPDATA%\CPPSpy\settings.json`.
- **The `PATH` variable**: used to look for `c++filt`, `llvm-cxxfilt`, or `aarch64-linux-android-c++filt`. If one is found, the app starts it as a local process and sends it the mangled names on standard input, so it can demangle them. It reads the names back from standard output. If none is found, names stay mangled.
- **`APPDATA`**: to find the settings folder. The app reads the user profile folder path so it can show it as `~` in the window and the status bar. This only changes how a path is displayed.

The app does not read other files or your documents, and it does not list other processes. It does not read the clipboard. It writes to the clipboard only when you choose a copy command.

## What is written

| What | Where | When |
|---|---|---|
| Settings | `%APPDATA%\CPPSpy\settings.json` | When you close the window, when you open a file (the recent list), and when you change the theme or the wallpaper. |
| Project file | The path you choose in the save dialog. The suggested name is `<file>.cppspy`, in the folder of the opened file. | When you save the project. Until then, comments, renames, bookmarks, and patches are only in memory. |
| Exports | The file or folder you choose in a save dialog or folder dialog | When you press an export command. |
| Single-file extraction | A temporary folder, made by the .NET single-file host | When the release exe starts. The build uses `IncludeNativeLibrariesForSelfExtract`, so native libraries are unpacked to a temp folder and loaded from there. Each version gets its own folder under `%TEMP%\.net\CppSpy`. On start, CPPSpy deletes the folders of other versions, skipping any with a file in use. |
| Video cache | `%TEMP%\CPPSpy\sunset-video.mp4` | When the sunset video wallpaper is shown. The video is copied out of the exe, because the player needs a file. |
| Crash log | `%APPDATA%\CPPSpy\crash.log`, 1 MB at most | When an unexpected error happens. It holds the time, the error and the place in the code. The text can hold file paths. It is never sent. Help > Open Crash Log opens it. |
| Sound and video previews | `%TEMP%\CPPSpy` | When you select a sound or video in the asset browser, because the player needs a file. The file is deleted when you select something else, and leftover sound previews older than a day are deleted the next time you select a sound. |
| Temporary save files | `%TEMP%`, and next to the file you save | While an edited bundle or APK is written. They are deleted when the save ends. |
| Update download | `%TEMP%\CPPSpy-update\CppSpy.exe` | When you press Update. The file is checked against the published hash before anything is replaced. |
| Previous exe | `CppSpy.exe.old`, next to `CppSpy.exe` | When you press Update. It is deleted on the next start. |

On the first start after an update, CPPSpy deletes the other, older CPPSpy exes in its own folder. It recognizes them by their version information, whatever their file name, and never touches a newer copy or a file outside that folder. A copy that is open is skipped. The status bar names what was deleted. Edit > Settings > Updates and News > Remove older copies lists them at any time and moves them to the Recycle Bin if you press Yes.

The exports are: C# dump, `il2cpp.h`, the DLLs, the string literals, the per-script `.cs` and `.cpp` files, the secrets and anti-cheat reports, the hook files and the Frida script, the Unity assets and packages you save, the repaired or patched `global-metadata.dat`, the patched `.so`, the Android manifest, and a function view's text.

The settings file holds: the recent file list (12 paths at most), the last folder, the theme, the wallpaper path and options, the window size and whether it is maximized, the panel widths, the code font size, whether the first-run note was done, the star rating from the first-run note, whether the automatic update check is on, the release whose update popup you dismissed, whether the announcement watch is on, a hash of the last announcement you closed, the colours and sound options you chose, the file that is open and whether CPPSpy closed normally, so that it can offer to reopen it. It holds no analysis results.

A project file stores the full path of the opened binary (and the archive path for an APK), its SHA-256, and the metadata path. Remove it or check it before you share a project.

The opened binary is never changed. Patches are made to a copy in memory. The patched file is written only when you use **Export Patched .so**, to the path you choose.

CPPSpy sends no crash report. It makes no files other than the ones in these tables.

Two developer variables exist. `CPPSPY_SHOT` makes the app save a screenshot of its own window as a PNG to the path in the variable, then use `CPPSPY_VIEW` to pick the view. `CPPSPY_UPDATE_PREVIEW=1` shows the update popup with sample text and skips the network check, for screenshots. `CPPSPY_DEBUG` adds the full exception text to a decompiler error message. None of them is set by default.

## What the scans do

The secret scan, the anti-cheat scan, and the string search match text with local patterns. A match on a webhook URL or an API key does not cause a request. The text of the match stays in the window until you export a report.

An exported report, script, or dump can contain strings from the file you opened, including keys that a scan found. Check an export before you share it.

## Network

CPPSpy has two network features: the update check and the announcements check. It has no telemetry, no accounts, and no crash upload.

- **Update check.** When CPPSpy starts, it asks GitHub for the latest release of `bloforge/cppspy` and downloads the small `SHA256SUMS.txt` file from that release. It compares the hash listed for `CppSpy.exe` with the hash of the running file. If they differ, a popup shows the release's update log and an Update button. The requests use the generic user agent `CPPSpy` and carry no identifier, no file names, and no data from your analysis.
- **Update.** Only when you press Update does CPPSpy download `CppSpy.exe` from the release. It checks the download against the published hash before it replaces anything.
- **Announcements.** While CPPSpy is open, it asks GitHub for the commit at the tip of the `main` branch of `bloforge/cppspy` at start and then about every 10 seconds. That request returns the public list of branch and tag names with their commit IDs, and sends nothing from you. CPPSpy downloads `docs/Announcements.md` only when that commit changes. When the file's content changes, a popup shows it. The requests use the generic user agent `CPPSpy` and carry no identifier. The first check after the watch is turned on records the current content without a popup, and closing a popup records its content, so the same content does not show again. Edit > Settings > Updates and News > Latest announcement downloads the file once when you ask, and shows it.
- **Images and links in announcements.** An announcement is shown as text. Images are not loaded: each image shows as a link to its address. The popup opens a link only when it is `https` and only when you press it, in your default browser.
- **Turning it off.** Edit > Settings > Updates and News has both switches. Help > Check for updates still checks when you ask it to, and Latest announcement still downloads when you ask.

The network code is in three files, `src/CppSpy.Core/AnnouncementFeed.cs`, `src/CppSpy.App/Services/UpdateChecker.cs`, and `src/CppSpy.App/MainWindow.Announcements.cs`. The search table below shows the other places the code starts a process or names a network API.

| Search | Matches |
|---|---|
| `HttpClient` | `UpdateChecker.cs`, `MainWindow.Announcements.cs`, and `AnnouncementFeed.cs` only |
| `System.Net` | `UpdateChecker.cs`, `MainWindow.Announcements.cs`, and `AnnouncementFeed.cs` only |
| `WebClient`, `WebRequest`, `Socket`, `TcpClient` | none |
| `Process.Start` | 5 |

The five `Process.Start` calls are:

1. `src/CppSpy.Core/Analysis/Demangler.cs`: starts `c++filt` or a similar local tool, with the window hidden and with input and output redirected. It is described above.
2. `src/CppSpy.App/MainWindow.xaml.cs`: opens `https://github.com/bloforge/cppspy` in your default browser. This runs only when you press the star button on the first-run note. The app does not connect. Your browser does.
3. `src/CppSpy.App/Services/UpdateChecker.cs`: starts the new `CppSpy.exe` after an update you chose to install.
4. `src/CppSpy.App/Views/AnnouncementOverlay.xaml.cs`: opens an `https` link from an announcement in your browser, when you press its Open link button.
5. `src/CppSpy.App/MainWindow.xaml.cs`: opens the crash log in your text editor, when you use Open Crash Log.

The dependencies are Capstone (disassembly), Roslyn scripting, `Microsoft.Data.Sqlite`, AvalonEdit, and Markdig.Wpf (markdown for announcements). None of them makes a network request in this code. Markdig.Wpf loads images from their addresses, so the announcement code removes image syntax before it renders.

**Run Script** and the console execute C# you type or load. That code runs with your user rights and can do anything .NET can do, including network access. CPPSpy does not limit it. Read a script before you run it.

## Check it yourself

The search above can be repeated from the repository root:

```
rg -n "HttpClient|WebClient|WebRequest|Socket|TcpClient|System\.Net" src --glob "*.cs" --glob "*.xaml" --glob "*.csproj"
```

For a running copy, the Windows Resource Monitor shows whether `CppSpy.exe` has any network connection.
