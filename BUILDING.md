# Building slottool

`slottool` is a .NET 8 console application — the companion CLI for
[NIF Slot Sniper](https://github.com/HeavyMoon-nexus/NifSlotSniper). The GUI launches it
as a child process; you normally do not run it by hand.

## Requirements

- .NET 8 SDK — https://dotnet.microsoft.com/download

## Dependency

- **Mutagen.Bethesda.Skyrim 0.52** — restored automatically from NuGet during the build.
  It is licensed under GPL-3.0, so `slottool` is also distributed under GPL-3.0 (see [LICENSE](LICENSE)).

## Steps

```
git clone https://github.com/HeavyMoon-nexus/slottool
cd slottool
dotnet build SlotTool.csproj -c Release
```

To produce a self-contained single executable:

```
dotnet publish SlotTool.csproj -c Release -r win-x64 --self-contained
```

## Output

- `bin/Release/net8.0/slottool.exe`
- self-contained build: `bin/Release/net8.0/win-x64/publish/slottool.exe`

## Usage

Launch through Mod Organizer 2 (USVFS) so the correct load order is resolved.

```
slottool export --out <file.json> [--include-vanilla]
slottool import --in  <file.json>
```

Exit codes: `0` success, `64` usage error, `70` unhandled exception (diagnostics on stderr).
