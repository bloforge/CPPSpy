# Announcements

## 2026-12-07

CPPSpy 0.8.9 is out: https://github.com/bloforge/CPPSpy/releases/tag/v0.8.9
The assembler accepts about 20 more instructions, such as csel, mul, udiv and lsl, plus pre-index and post-index loads and stores.
Block calls and Lock value accept more numbers, including 0 for floats.
Load Hooks replaces hooks you already have, and broken hook files no longer crash it.
Overlapping patches are refused, so Revert All Patches restores the file properly.
The decompiler shows most atomic instructions as normal code and gets large bit shifts right.
C# output handles names like event and default, and skips damaged metadata values.
