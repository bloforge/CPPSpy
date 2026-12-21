# Platform

CPPSpy is a Windows app. It targets Windows 10 and Windows 11.

## Windows versions

| Version | Status |
|---|---|
| Windows 11 | Target. Development is done on Windows 11. |
| Windows 10 | Target. Not tested. |
| Windows 8 and older | Not targeted. |

The app is a WPF program built for `net10.0-windows`. It runs on the Windows versions that .NET 10 supports. Windows 10 has not been checked, so any difference there is unknown.

## Runtime

| Build | What you need |
|---|---|
| Release exe | The .NET 10 Desktop Runtime (x64), or a newer major version. The exe is one framework-dependent `win-x64` file, built with `PublishSingleFile`; Windows offers the runtime download the first time if it is missing. There is no installer. |
| Build from source | The .NET SDK 10. `global.json` asks for `10.0.100` and allows a later major version (`rollForward: latestMajor`). `CppSpy.Core` targets `net8.0`. `CppSpy.App` targets `net10.0-windows`. |

The release exe is x64 only. The exe is large because it carries the runtime and the WPF libraries. It unpacks its native libraries to a temp folder when it starts.

Windows on ARM is not a target. The release exe is `win-x64` only.

## What can be analysed

| Input | Supported |
|---|---|
| ELF shared object (`.so`) | 64-bit, little-endian, arm64-v8a. x86_64 libraries open for types, strings and dumps only. |
| `.apk`, `.aab`, `.xapk`, `.apks` and `.apkm` | The `arm64-v8a` and `x86_64` `.so` files inside are listed, split APKs and OBB files included. `libil2cpp.so` is opened by default. If there are several to choose from, you choose one. |
| Unity IL2CPP | `global-metadata.dat` versions 24.2 to 39 and 104 to 107. Versions 24 to 26 (Unity 2019 and 2020.1), 28, 35 to 38 and 104 to 107 load but are untested against a real build. Version 39 is partial. Version 108 is refused. Metadata 24.0 and 24.1 (Unity 2018) are rejected. |
| Project files | `.cppspy`, made by CPPSpy. |

The metadata is read from the archive, from the folder of the library, or from a file you pick.

## What is not supported

- **Other architectures.** ELF files for ARM 32-bit, x86 and other machines are rejected. x86_64 libraries open, but nothing that needs machine code works on them.
- **32-bit and big-endian ELF files.** Rejected.
- **Other platforms.** Windows PE, macOS Mach-O, and iOS binaries are not ELF and are rejected.
- **A `.so` from `armeabi-v7a` or `x86` folders** inside an archive. Only `arm64-v8a` and `x86_64` entries are listed.
- **Encrypted metadata.** If `global-metadata.dat` does not have the standard header, the app says it may be encrypted. It repairs some obfuscation (see [FEATURES.md](FEATURES.md)) but does not decrypt.
- **Code virtualization.** The decompiler works on arm64-v8a machine code. It does not undo code that a protector has turned into a custom virtual machine.
- **Other metadata versions.** See the table above.
- **Running or debugging the app.** CPPSpy is a static tool. It does not run the code it opens, and it has no debugger.
- **Other operating systems.** The app does not run on Linux or macOS. `CppSpy.Core` targets `net8.0` with no Windows API, but only the Windows app is built and shipped.
- **Decompiler accuracy.** The output is a best effort. Some methods show a stub or a note, and pseudo C says it is a guess. Check against the disassembly.

## Optional tools

- `c++filt`, `llvm-cxxfilt`, or `aarch64-linux-android-c++filt` on the `PATH`. If present, the app uses it to demangle C++ names. If not, names stay mangled and everything else works.

## Administrator rights

CPPSpy runs as the current user. It does not ask Windows for administrator rights, and it does not need them. It reads the files you pick, and it writes to `%APPDATA%\CPPSpy` and to the places you choose in a save dialog. It does not change services, drivers, the registry, or system settings.

## Display

The window is resizable and keeps its size between runs. The app uses Segoe Fluent Icons or Segoe MDL2 Assets for some icons, and falls back if the first is missing. A wallpaper video (`.mp4`) is played with the media support of WPF.
