# Credits

CPPSpy uses ideas and code from Cpp2IL, which is MIT licensed.

CPPSpy writes its dummy DLLs with [AsmResolver](https://github.com/Washi1337/AsmResolver), which is MIT licensed.

CPPSpy shows announcements as markdown with [Markdig.Wpf](https://www.nuget.org/packages/Markdig.Wpf), which is MIT licensed, and [Markdig](https://www.nuget.org/packages/Markdig), which is BSD-2-Clause licensed.

The robot next to packages on the start page is the Android robot, redrawn as a simple shape. The Android robot is reproduced or modified from work created and shared by Google and used according to terms described in the [Creative Commons 3.0 Attribution License](https://creativecommons.org/licenses/by/3.0/).

## Cpp2IL

- Project: https://github.com/SamboyCoding/Cpp2IL
- Author: Sam Byass (SamboyCoding)
- License: MIT (full text below)

### What CPPSpy takes from Cpp2IL

- Stable names for obfuscated types, methods, fields, properties, events and parameters. The naming rules (`Method_Public_Static_Void_String`, `field_Private_Int32`, `prop_...`, `event_...`, `ClassPublicSealed...`, `param_N`) and the name-building code are ported from Cpp2IL's StableNameDotNet and its StableRenamingProcessingLayer. The port is in `src/CppSpy.Core/Naming/StableNames.cs`.
- Unnamed function naming (`unnamed_function_XXXXXXXX`), following the unnamed-function style in Cpp2IL. Implemented in `src/CppSpy.Core/Naming/NativeNames.cs`.
- Shared-address methods: flagging methods the compiler merged onto one code address, the idea behind Cpp2IL's deduplicated-method attribute from its call analysis layer.
- Deobfuscation maps: the `obfuscated;deobfuscated` line format, gzip detection, and the type and member matching rules are ported from Cpp2IL's DeobfuscationMapProcessingLayer. The port is in `src/CppSpy.Core/Il2Cpp/DeobfuscationMap.cs`.
- Call analysis: the `CallerCount`, `Calls`, `CallsUnknownMethods`, `CallsDeduplicatedMethods` and `DeduplicatedMethod` attributes in the `Cpp2ILInjected.CallAnalysis` namespace, with their counting rules, follow Cpp2IL's CallAnalysisProcessingLayer. The port is in `src/CppSpy.Core/Analysis/CallAnalysisProcessingLayer.cs`.

- Metadata layouts: the record layouts, index widths and section order of metadata versions 35 to 108 were worked out from LibCpp2IL, as were the version 108 metadata registration, method spec and generic method tables, and usage kinds. The code in `src/CppSpy.Core/Il2Cpp/Metadata.cs`, `MetadataV39.cs`, `Registration.cs` and `Il2CppProgram.cs` was written for CPPSpy.

## AssetStudio

- Project: https://github.com/Perfare/AssetStudio
- Copyright (c) 2016 Radu, Copyright (c) 2016-2020 Perfare
- License: MIT (the same terms as the Cpp2IL license below)

The BC4 to BC7, EAC and crunch decoders follow the bit layouts in AssetStudio's Texture2DDecoder, with its partition tables. The ETC2 and ASTC decoders follow the structure of AssetStudio's Texture2DDecoder, and the ASTC lookup tables and the list of common type names are copied from it. The texture, sound, mesh and type tree layouts were learned from it.

## Other projects learned from

These projects were read to learn file formats. No code was copied from them, except the data named here.

- [AssetsTools.NET](https://github.com/nesrak1/AssetsTools.NET) by nesrak1 (MIT): the UnityFS and serialized file formats, and the rules for script fields, used by the Unity asset browser. The idea of the browser comes from [UABEANext](https://github.com/nesrak1/UABEANext) by the same author.
- [UnityPy](https://github.com/K0lb3/UnityPy) by K0lb3 (MIT): texture formats and mesh fields.
- [python-fsb5](https://github.com/HearthSim/python-fsb5) by HearthSim (MIT): the FSB5 sound bank format. Its table of Vorbis setup headers is included as `FsbVorbisSetups.gz`, with its license next to it.
- [TypeTreeDumps](https://github.com/AssetRipper/TypeTreeDumps) by AssetRipper: the field layouts of Unity's classes. `NativeLayouts.gz` is made from them.
- [vgmstream](https://github.com/vgmstream/vgmstream): how FMOD stores ADPCM and MPEG sound.
- The [Vorbis I specification](https://xiph.org/vorbis/doc/Vorbis_I_spec.html) by Xiph.Org, and FFmpeg to check the decoder.
- [Il2CppDumper](https://github.com/Perfare/Il2CppDumper) by Perfare (MIT): the type definition record in metadata versions up to 35.

## Contributors

- [freshbreadd](https://github.com/freshbreadd): native string cross-references, ARM64 BTI function entries, symbol aliases, generic method table validation, native signature inference, structuring fixes and the Unity Scripts export, merged in 0.8.0. After 1.0.0: separate folders and time limits in script export, limits for the C++ view, and cleaner numbers, casts, jumps and loops in decompiled code.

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
