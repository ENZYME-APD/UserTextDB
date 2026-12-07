# Contributing to UserText DB

Thanks for helping! Bug reports, ideas and pull requests are all welcome.

## Reporting bugs and requesting features

Open an issue on this repository with:

- your Rhino version and OS (Windows/Mac), and the UserText DB version (Info tab);
- the steps to reproduce, what you expected and what happened;
- screenshots or a small `.3dm` file if you can share one.

## Building

Requirements: the [.NET 8 SDK](https://dotnet.microsoft.com/download) (it also builds the .NET 7 and
.NET Framework 4.8 targets). Rhino 8 to run it.

```bash
dotnet build RhinoUserTextDatabase/RhinoUserTextDatabase.csproj -c Release
```

This produces `RhinoUserTextDatabase.rhp` in `RhinoUserTextDatabase/bin/Release/net7.0/` (Rhino's default
runtime, Windows and Mac) and `.../net48/` (Rhino 8 on Windows set to .NET Framework). To try it, drag the
`.rhp` into Rhino 8, or run `PlugInManager` → Install. Open the panel with the `UserTextDB` command.

Every push and pull request is built by GitHub Actions (`.github/workflows/build.yml`); the run's
**Artifacts** contain a test `.yak` package you can drag into Rhino.

## Pull requests

1. Fork the repository and create a branch from `main`.
2. Keep changes focused: one fix or feature per pull request.
3. Make sure the **Build** check passes.
4. Describe what you changed and how you tested it in Rhino (which OS, which model size).

Code notes:

- `Models/UserTextStore.cs` is the only place that writes user text to the document: it batches writes
  into a single undo step. Go through it for any new write.
- Rows (`ObjectRowModel`) keep the object Id and a cached copy of its values, never a `RhinoObject`
  reference (Rhino replaces the object instance when its attributes change).
- Document events are queued and processed once on `RhinoApp.Idle`; avoid refreshing the grid from
  inside event handlers.
- Keep the plugin compiling for both `net48` and `net7.0` (no .NET Core-only APIs).

By contributing, you agree that your contribution is licensed under the Apache License 2.0, as
described in section 5 of the [LICENSE](LICENSE).

## Releases (maintainers)

1. Bump `version` in `RhinoUserTextDatabase/manifest.yml` and `<Version>` in the `.csproj`.
2. Push to `main` and check the **Build** run.
3. Run the **Publish to Rhino Package Manager** workflow. It also archives the `.yak` on the
   `packages` branch.
4. Copy the `.yak` from the `packages` branch into the `release/` folder (replacing the previous one)
   and add the version to the changelog in `README.md`.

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
| `build/` | Yak packaging and package archiving scripts |
| `release/` | The latest `.yak` for manual installation |
| `Resources/MP4/` | Videos used in the README |
