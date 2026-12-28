# Handover: UserText DB

Context for anyone (person or AI assistant) picking up work on this plugin. Last updated 28 Dec 2026. For how to contribute and the code tour, see [CONTRIBUTING.md](CONTRIBUTING.md). For the original requirements, see [REQUIREMENTS_AND_ARCHITECTURE.md](REQUIREMENTS_AND_ARCHITECTURE.md).

## Status
- **Live version:** 1.2.0-beta on the Rhino Package Manager as `RhinoUserTextDatabase` (61 downloads).
- **Open source since 7 Dec 2026** under Apache 2.0. The Enzyme name and logos are excluded (see `NOTICE`). The former public docs repo (UserTextDB-Public) has been merged in, so code, docs and releases now live here.
- **Open issue:** [#1](https://github.com/ENZYME-APD/UserTextDB/issues/1) Grid content becomes unreadable at narrow floating-panel widths. Fixes went into 1.1.48 and 1.1.49, but the issue is still open.

| Date | Version / change |
|---|---|
| 26 Dec 2026 | `release/` folder restored with the 1.2.0-beta package |
| 8 Dec 2026 | CI also compiles against the Rhino 9 SDK |
| 7 Dec 2026 | 1.2.0-beta: open source (Apache 2.0), repos merged, beta time limit and unlock key removed |
| 21 Oct 2026 | 1.1.49-beta: grid priority in very short panels |
| 17 Oct 2026 | 1.1.48-beta: grid usable in narrow or short panels |
| 16 Oct 2026 | 1.1.47-beta: group totals, calculated geometry columns, natural sort, formula values, audit legend |

## What it is
A spreadsheet-style panel for Rhino User Text. It offers a live data grid, batch editing, calculated `@` columns and group totals, a 3D Audit mode that colours the viewport by value, view states, a search syntax (AND / OR / NOT / column / regex), and two-way CSV / Excel sync. Command: `UserTextDB`. The README is the user documentation and holds the changelog.

## Code map
See the project layout table in CONTRIBUTING.md. In short:

| Path | Role |
|---|---|
| `RhinoUserTextDatabase/RhinoUserTextDatabase.csproj` | net48 + net7.0, RhinoCommon `$(RhinoCommonVersion)` (default 8.35.26251.13001), `<Version>` |
| `RhinoUserTextDatabase/manifest.yml` | Yak name `RhinoUserTextDatabase` and version |
| `RhinoUserTextDatabase/PlugIn.cs` | Entry point; plug-in GUID `5E4B2F8A-7C1D-4E9B-9A8C-3D2F1B0A9C8D`: never change it |
| `RhinoUserTextDatabase/UI/UserTextDatabasePanel.cs` | The panel (panel GUID `A1B2C3D4-E5F6-4789-9A0B-1C2D3E4F5A6B`) |
| `RhinoUserTextDatabase/UI/DatabaseDisplayConduit.cs` | 3D Audit colouring and legend |
| `RhinoUserTextDatabase/Models/UserTextStore.cs` | In-memory index of user text; every write is one undo step |
| `RhinoUserTextDatabase/Models/ComputedColumns.cs` | Calculated columns and group totals |
| `build/` | Yak packaging (`package-yak.ps1`) and archive script |
| `release/` | The latest `.yak` for manual installs |

## How it differs from the other Enzyme plugins
UserText DB predates the Enzyme ID Passes template, so it does not use the shared `release.yml`.
- **Releases are manual,** not triggered by a version bump. Bump `version` in `manifest.yml` and `<Version>` in the `.csproj`, push, and check the **Build** run. Then run **Publish to Rhino Package Manager**, either by hand (workflow_dispatch) or by publishing a GitHub Release. It pushes the `.yak` with the `YAK_TOKEN` organisation secret and archives it on the `packages` branch. Finally, copy that `.yak` into `release/` and add the version to the README changelog.
- **Build** (`build.yml`) runs on every push to `main`. It also compiles against the Rhino 9 SDK (`-p:TargetFrameworks=net8.0 -p:RhinoCommonVersion=9.*`) and uploads a test `.yak` as a run artifact.
- **Licence:** Apache 2.0, not MIT. Authors: Enzyme APD, Jorge Beneitez.
- **Naming:** the package is `RhinoUserTextDatabase` and the command is `UserTextDB`, not the `Enzyme…` pattern. Don't rename either: installed users would lose updates.

## Open items
- [ ] Add a "buy me a coffee" style donation link (planned when it was open-sourced; not in the README yet).
- [ ] Close or follow up issue #1.
- [ ] Test on Rhino 9 in Rhino itself (CI only checks that it compiles).
- [ ] Decide whether 1.2.0 leaves beta.
- [ ] Check that the old UserTextDB-Public repo is archived or points here.

## Shared workflow notes for Enzyme Rhino plugins
- **Yak token:** organisation secret `YAK_TOKEN` on ENZYME-APD, shared by all plugin repos. To renew: `"/Applications/Rhino 8.app/Contents/Resources/bin/yak" login --ci` (quotes needed: the path has a space), then paste the token into the organisation secret. Never paste it into a chat or a file.
- **Check what's live:** `https://yak.rhino3d.com/packages/<PackageName>` returns the current version as JSON.
- **AI sessions in the cloud:** can build, commit, push and read workflow results through the GitHub REST API (GraphQL and Actions secrets are blocked). They can't run Rhino, so every change must be tested in Rhino by a person before a release is announced.

| Plugin | Repo | Live (28 Dec 2026) |
|---|---|---|
| UserText DB | [UserTextDB](https://github.com/ENZYME-APD/UserTextDB) | 1.2.0-beta (`RhinoUserTextDatabase`) |
| Enzyme Quick Layers | [Enzyme-Quick-Layers](https://github.com/ENZYME-APD/Enzyme-Quick-Layers) | 0.2.0 |
| Enzyme Clipping Manager | [Enzyme-Clipping-Manager](https://github.com/ENZYME-APD/Enzyme-Clipping-Manager) | 0.1.0-beta.8 |
| Enzyme Align View | [Enzyme-Align-View](https://github.com/ENZYME-APD/Enzyme-Align-View) | 0.1.1 |
| Enzyme ID Passes | [Enzyme_ID_passes](https://github.com/ENZYME-APD/Enzyme_ID_passes) | 0.2.2 |
