# FileRouter

**Rule-driven file routing for Windows.** Watch a folder or run on a schedule, then copy, unzip, filter and fan out incoming files to several downstream systems — with every execution recorded in an auditable log.

English | [简体中文](README.zh-CN.md)

![FileRouter main window](docs/screenshot-main.png)

FileRouter is built for machine-to-machine file pipelines, not for tidying up your Downloads folder. Upstream systems drop files at fixed times under fixed names; several downstream consumers each need them in a different shape — some want the raw archive, some want it unzipped and filtered, some want it on a remote server. FileRouter expresses that as **rules** grouped into **scheduled tasks**, and records what actually happened.

## Features

| Area | What it does |
| --- | --- |
| **Routing rules** | Source path with date placeholders (`[yyyyMMdd]`, `[Add]`, …), file-name wildcards, and one or more routing targets per rule |
| **Multi-target fan-out** | One source file can be delivered to many targets, each with its own path, unzip setting, keep-archive flag and include/exclude file filter |
| **Folder-type rules** | Copy or *move* files matching a list of patterns out of a watched folder; per-pattern "keep source" switch |
| **Archive handling** | zip / rar / 7z / tar / gz / bz2 / xz via SharpCompress — no WinRAR or 7-Zip installation needed. Optional unzip-then-route, with the archive itself optionally deleted |
| **Remote sources** | SMB, FTP, FTPS (explicit and implicit) and SFTP sources are materialised locally first, then routed by the same rules |
| **Triggers** | Realtime (`FileSystemWatcher`, path-segment aware), interval, and fixed time-of-day — the last two evaluated against a trading/business calendar |
| **Business calendars** | Two independent calendars (exchange and interbank) with public holidays and make-up workdays, plus a business-date offset in natural or working days |
| **Audit trail** | Every execution written to SQLite: business date, rule, source, matched files, per-file result, elapsed ms. Query, filter, export, summarise |
| **Desktop behaviour** | Tray-resident, single-instance, crash logging, optional scheduled self-restart, delete-to-recycle-bin with throttling to stay clear of AV heuristics |

Below is a folder-type rule — the file patterns it cares about on top, the routing targets underneath. Each target carries its own destination, unzip switch and include/exclude filter, so one incoming archive can feed several consumers in different shapes at once.

![Rule editor — file patterns and routing targets](docs/screenshot-rule.png)

## How it works

Two layers, deliberately separated:

```
Task (when)  ──►  Rule (what)  ──►  Target(s) (where, and in what shape)
  schedule          source path         destination + unzip + filter
  calendar          file patterns
```

- A **task** decides *when* to fire: a cron-like time, a fixed interval, or a filesystem event.
- A **rule** decides *which files* are in scope, by source path pattern.
- Each **target** decides *where* those files go and whether they are unzipped or filtered on the way.

Rules can be attached to several tasks, and one task can hold several rules — a typical deployment has several rules sharing one inbound directory, each forwarding to a different consumer.

Design notes worth knowing before reading the code:

- Realtime triggering matches on **path segments**, not on a glob over the whole path, so `*` never crosses a directory separator. Folder-type rules additionally check the changed file against the rule's own file list and target filters — a stray `.tmp` in the watched directory does not wake the rule up.
- The file filter used at trigger time and the one used at execution time are the **same code path**, so "woke up but found nothing to do" cannot happen by construction.
- Runtime data (databases, logs, unpack/backup staging) lives **next to the executable**, never in `%APPDATA%`, the registry, or the system temp directory.
- Long-running work never touches the filesystem on the scheduler thread or inside a lock.

Architecture, layering and the full directory map: [docs/ARCHITECTURE.zh-CN.md](docs/ARCHITECTURE.zh-CN.md) (Chinese).

## How it compares

| | **FileRouter** | Hazel | DropIt | FolderFresh |
| --- | --- | --- | --- | --- |
| Platform | Windows (.NET Framework 4.8) | macOS | Windows | Windows (.NET) |
| Trigger | time-of-day / interval / realtime | realtime | realtime + periodic scan | realtime |
| Several targets per source | yes, each with its own unzip + filter | single action chain | yes | single destination |
| Unzip → re-filter → fan out | yes | partial | yes | no |
| Remote source (SMB/FTP/SFTP) | yes | no | upload only | no |
| Business calendar (holidays, make-up days) | yes, two independent calendars | no | no | no |
| Execution audit database | yes, queryable and exportable | log file | log file | undo history |
| Status | active | active, paid | unmaintained since 2018 | active |

The gap FileRouter fills is the combination of *scheduled enterprise file delivery* and *Hazel-style realtime rules*: calendars, remote sources, audit trail and multi-consumer fan-out in one desktop app.

## Build

Requirements: Visual Studio 2022 (or the .NET Framework 4.8 targeting pack) on Windows.

```bash
git clone <repository-url>
cd FileRouter
dotnet build FileRouter/FileRouter.csproj -c Release
```

The output lands in `FileRouter/bin/Release/net48/`. To run it, the folder needs `FileRouter.exe`, `SQLite.Interop.dll` (x64) and the managed dependencies next to it — `tools/package_release.py` assembles exactly that set into a release zip.

The offline user manual (`使用手册.html`, Chinese) is generated rather than committed: `python tools/build_manual.py` inlines `docs/manual/` — HTML plus screenshots — into a single file. Run it before packaging: `tools/package_release.py` copies the file into the release folder, and stops with a hint if it is missing.

Code signing is optional. `tools/package_release.py` looks for a certificate via `tools/signing/signer.json` (not committed) or the `FR_SIGN_PFX` environment variable, and falls back to an unsigned package with a warning. Pass `--no-sign` to skip it explicitly.

On first start the application creates `Data/`, `Logs/` and `Temp/` beside the executable. No installer, no registry writes; copying the folder to another machine carries the configuration with it.

## Repository layout

```
FileRouter/
├── FileRouter/                 C# source (WinForms, .NET Framework 4.8)
│   ├── Common/                 path matching, date placeholders, archive, file policies
│   ├── Models/                 rule / task / target models
│   ├── Data/                   SQLite access, schema migration, repositories
│   ├── Core/                   scheduler, rule executor, watcher runtime, remote providers
│   └── UI/                     main window, dialogs, custom widgets, theme
├── docs/
│   ├── ARCHITECTURE.zh-CN.md   layering, runtime logic, thread model
│   ├── CHANGELOG.md            per-version change records
│   └── manual/                 offline user manual source
├── tools/                      build, packaging, UI automation, E2E harness (Python + C#)
└── libs/                       local NuGet fallback packages
```

## Testing

The project is verified two ways, both runnable from a checkout:

- `tools/ui_auto.py` — drives the real window via Win32 messages and asserts on UI state and on source-level invariants (e.g. "no code path may read the system temp directory").
- `tools/_e2e/` — a C# harness that creates isolated databases and exercises the executor, scheduler and matchers directly: routing, filters, archive extraction, retry behaviour, trigger decisions.

```bash
python tools/ui_auto.py --only v2.9      # UI + invariant checks

# E2E harness: build it, then run it beside FileRouter.exe (it loads the app's types)
dotnet build tools/_e2e/FileRouterE2E.csproj -c Release
cp tools/_e2e/bin/FileRouterE2E.exe* FileRouter/bin/Release/net48/
cd FileRouter/bin/Release/net48 && ./FileRouterE2E.exe
```

## Contributing

Issues and pull requests are welcome. A few conventions that keep the codebase coherent:

- Comments and UI strings are in Chinese; identifiers are English. Please match the surrounding style.
- Every behavioural change needs an assertion in `tools/ui_auto.py` or a case in `tools/_e2e/`, plus an entry in `docs/CHANGELOG.md` describing *symptom → root cause → change → verification*.
- UI layout follows the existing `TableLayoutPanel` + `UiTheme.RowHeight` pattern; colours come from `UiTheme` only.
- Never place I/O on the scheduler thread or inside a lock, and never route runtime data through environment variables.

## License

Copyright (C) 2026 FileRouter contributors.

GPL-3.0. See [LICENSE](LICENSE). Third-party components and their licenses: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

In short: you may use, modify and redistribute this software, including commercially, but if you distribute a modified version you must make its source available under the same license. Selling a closed-source fork is not permitted.
