# Credits

CPPSpy uses ideas and code from Cpp2IL, which is MIT licensed.

CPPSpy writes its dummy DLLs with [AsmResolver](https://github.com/Washi1337/AsmResolver), which is MIT licensed.

CPPSpy shows announcements as markdown with [Markdig.Wpf](https://www.nuget.org/packages/Markdig.Wpf), which is MIT licensed, and [Markdig](https://www.nuget.org/packages/Markdig), which is BSD-2-Clause licensed.

## Cpp2IL

- Project: https://github.com/SamboyCoding/Cpp2IL
- Author: Sam Byass (SamboyCoding)
- License: MIT (full text below)

### What CPPSpy takes from Cpp2IL

- Stable names for obfuscated types, methods, fields, properties, events and parameters. The naming rules (`Method_Public_Static_Void_String`, `field_Private_Int32`, `prop_...`, `event_...`, `ClassPublicSealed...`, `param_N`) and the name-building code are ported from Cpp2IL's StableNameDotNet and its StableRenamingProcessingLayer. The port is in `src/CppSpy.Core/Naming/StableNames.cs`.
- Unnamed function naming (`unnamed_function_XXXXXXXX`), following the unnamed-function style in Cpp2IL. Implemented in `src/CppSpy.Core/Naming/NativeNames.cs`.
- Build report: a summary of what takes up space in an IL2CPP build (types, methods, metadata, shared code), after Cpp2IL's build report output. Written for CPPSpy in `src/CppSpy.Core/Analysis/BuildReport.cs`.
- Shared-address methods: flagging methods the compiler merged onto one code address, the idea behind Cpp2IL's deduplicated-method attribute from its call analysis layer.
- Deobfuscation maps: the `obfuscated;deobfuscated` line format, gzip detection, and the type and member matching rules are ported from Cpp2IL's DeobfuscationMapProcessingLayer. The port is in `src/CppSpy.Core/Il2Cpp/DeobfuscationMap.cs`.
- Call analysis: the `CallerCount`, `Calls`, `CallsUnknownMethods`, `CallsDeduplicatedMethods` and `DeduplicatedMethod` attributes in the `Cpp2ILInjected.CallAnalysis` namespace, with their counting rules, follow Cpp2IL's CallAnalysisProcessingLayer. The port is in `src/CppSpy.Core/Analysis/CallAnalysisProcessingLayer.cs`.

## Contributors

- [freshbreadd](https://github.com/freshbreadd): native string cross-references, ARM64 BTI function entries, symbol aliases, generic method table validation, native signature inference, structuring fixes and the Unity Scripts export, merged in 0.8.0.

## Background images and video

The premade themes use photos and one video from Wikimedia Commons and Pixabay. Each file's author, licence and source link is in [src/CppSpy.App/Backgrounds/CREDITS.txt](src/CppSpy.App/Backgrounds/CREDITS.txt).

## MIT license (Cpp2IL)

MIT License

Copyright (c) 2020 Sam Byass

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
