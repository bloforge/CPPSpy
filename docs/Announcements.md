# Announcements

## 2026-12-05

CPPSpy 0.8.5 is out: https://github.com/bloforge/CPPSpy/releases/tag/v0.8.5
Hooks > Save Hooks and Load Hooks: keep your hooks in a file and load them into a game update. Hooks are matched by name, not address.
Hooks > Export Hooked Game Files writes the patched library and global-metadata.dat into one folder.
Return value hooks take enum names like Idle and hex like 0x10, and refuse numbers that do not fit.
Hooking the same method, property or field again replaces the old hook.
Field locks catch more reads and writes and no longer touch local variables.
