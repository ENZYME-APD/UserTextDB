# <img src="RhinoUserTextDatabase/yak_icon.png" width="40" align="top" /> UserText DB

[![Build](https://github.com/ENZYME-APD/UserTextDB/actions/workflows/build.yml/badge.svg)](https://github.com/ENZYME-APD/UserTextDB/actions/workflows/build.yml)
![Platform](https://img.shields.io/badge/platform-Rhino_8_(Windows_%7C_Mac)-black.svg)
[![License](https://img.shields.io/badge/license-Apache_2.0-blue.svg)](LICENSE)

**UserText DB** is a free, open-source Rhino 8 plugin by [Enzyme APD](https://www.weareenzyme.com/) that
turns Rhino User Text into an Excel-style database: an editable grid of every object's key/value data,
two-way selection with the viewport, batch editing, grouping with totals, calculated geometry columns
(area, volume, length, layer…), CSV round-trips with Excel, and a 3D Audit mode that colour-codes the
model by any column.

- **Install:** Rhino 8 → `PackageManager` → search **UserTextDatabase** (tick *Include pre-releases*
  while in beta), then run the `UserTextDB` command.
- **User guide, videos and changelog:** [UserTextDB-Public](https://github.com/ENZYME-APD/UserTextDB-Public#readme)
- **Bugs and ideas:** [open an issue](https://github.com/ENZYME-APD/UserTextDB/issues)

## Building from source

```bash
dotnet build RhinoUserTextDatabase/RhinoUserTextDatabase.csproj -c Release
```

Needs the .NET 8 SDK. The project targets `net7.0` (Rhino 8's default runtime on Windows and Mac) and
`net48` (Rhino 8 on Windows running .NET Framework); both builds go into one Yak package via
`build/package-yak.ps1`. See [CONTRIBUTING.md](CONTRIBUTING.md) for details and the release process.

## Project layout

| Path | What it is |
| --- | --- |
| `RhinoUserTextDatabase/PlugIn.cs` | Plugin entry point; registers the panel |
| `RhinoUserTextDatabase/Commands/` | The `UserTextDB` command |
| `RhinoUserTextDatabase/UI/UserTextDatabasePanel.cs` | The panel: grid, filters, grouping, batch edit, CSV, settings |
| `RhinoUserTextDatabase/UI/DatabaseDisplayConduit.cs` | 3D Audit viewport colouring and legend |
| `RhinoUserTextDatabase/Models/UserTextStore.cs` | In-memory index of user text; all writes, as single undo steps |
| `RhinoUserTextDatabase/Models/ComputedColumns.cs` | Calculated `@` columns and group totals |
| `.github/workflows/` | Build on every push; publish to the Rhino Package Manager |

## License

Copyright 2026 Enzyme APD. Licensed under the [Apache License 2.0](LICENSE). The Enzyme name and logos
are not covered by the license; see [NOTICE](NOTICE).
