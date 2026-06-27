# slottool

`slottool` is a small standalone command-line tool (.NET 8 / Mutagen) that reads and writes Skyrim SE/AE
armor **biped slots** at the plugin level. It is the companion CLI for
[NIF Slot Sniper](https://github.com/HeavyMoon-nexus/NifSlotSniper) (NSS), replacing the older Synthesis
patchers [slotEXporter](https://github.com/HeavyMoon-nexus/slotEXporter) /
[slotIMporter](https://github.com/HeavyMoon-nexus/slotIMporter).

- **No Synthesis dependency** — it builds the load order with `GameEnvironment` directly.
- Designed to be launched through **Mod Organizer 2** (USVFS) so the correct load order and overrides are
  resolved. The NSS GUI runs `slottool` for you as a child process; you normally do not call it by hand.

## Usage

```
slottool export --out <file.json> [--include-vanilla]
slottool import --in  <file.json>
```

- **export** — walks the winning `Armor` overrides, resolves each `ArmorAddon` (ARMA), and writes records
  (FormKeys, EditorIDs, male/female model paths, ARMO/ARMA biped slots, and `AlternateTextures`) to JSON.
  Vanilla/CC masters are skipped unless `--include-vanilla` is given.
- **import** — reads the JSON produced by the GUI and applies the slot changes. The JSON's `output.mode`
  selects the behaviour:
  - `absolute` — write `<source>_SlotPatch.esp` to an absolute path (existing patches are loaded and merged).
  - `overwrite` — write the patch under `DataFolder/SlotPatches`.
  - `overwrite-original` — write the slots **directly into the defining plugin** (a `.bak` is created first).

Exit codes: `0` success, `64` usage error, `70` unhandled exception (diagnostics go to stderr).

## Build

```
dotnet build SlotTool.csproj -c Release
# self-contained single-file:
dotnet publish SlotTool.csproj -c Release -r win-x64 --self-contained
```

The assembly name is `slottool` (`slottool.exe` on Windows).

## License

`slottool` is licensed under the **GNU General Public License v3.0** (see [LICENSE](LICENSE)), because it
links the GPL-3.0 library Mutagen.Bethesda. Third-party notices are in
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

Copyright (c) 2026 HeavyMoon
