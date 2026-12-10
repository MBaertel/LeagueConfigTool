# leaguecfg — Implementation plan

Based on [SPEC.md](SPEC.md) (all open questions resolved 2026-12-10) and [CLAUDE.md](CLAUDE.md).
Each phase ends in a working, tested state. Section references (§) point to SPEC.md.

Environment checked on 2026-12-10: .NET SDK 10.0.203 is installed; the Riot metadata file from §9 exists and holds `product_install_full_path: "C:/Riot Games/League of Legends"` (forward slashes).

---

## Solution layout

```
LeagueSettingsTool\
├── leaguecfg.sln
├── Directory.Build.props          Version, Nullable, TreatWarningsAsErrors, LangVersion
├── Directory.Packages.props       central package versions
├── src\LeagueCfg\
│   ├── LeagueCfg.csproj           net10.0, win-x64, single-file, self-contained, app.manifest (asInvoker)
│   ├── Program.cs                 self-install hook → command dispatch → exit code
│   ├── Cli\                       System.CommandLine setup, one file per command, Prompter, ConsoleOutput
│   ├── Core\                      ExitCode, LeagueCfgException(code), ProfileName, Clock, Hashing
│   ├── Storage\                   StorageLocator (location.json), SettingsStore, StateStore, Secrets (DPAPI)
│   ├── League\                    LeaguePathResolver, LeagueProcessChecker, LiveConfig (enumerate + hash)
│   ├── Profiles\                  Manifest, ProfileZip (read/write/verify), ProfileStore, BackupStore
│   ├── Diff\                      IniDocument (read-only parser), ConfigDiff, DiffRenderer
│   ├── Switching\                 SwitchService (§5 flow), AtomicFileWriter
│   ├── Cloud\                     ICloudProvider, RemoteIndex, OneDriveProvider, FtpsProvider, SftpProvider, SyncService
│   ├── Install\                   SelfInstaller, PathEnvironment, UninstallRegistry
│   └── Logging\                   FileLogger (no contents, no accountId, no secrets)
└── tests\LeagueCfg.Tests\         xUnit; fixtures are synthetic Config folders built in temp dirs
```

Packages: `System.CommandLine` (2.x), `FluentFTP`, `SSH.NET`, `System.Security.Cryptography.ProtectedData` (DPAPI is a separate package on .NET 10), `xunit`. No YAML library.

### Cross-cutting design rules
- **Testability:** services take their roots (storage root, Config folder) and small interfaces (`IProcessChecker`, `IPrompter`, `IClock`) via constructors. Tests use real temp folders, not a mocked file system.
- **Errors → exit codes:** throw `LeagueCfgException(ExitCode, message)`; `Program` maps it to the §2 exit codes. Anything unexpected is code 1, logged with the stack trace but no file contents.
- **Prompts:** `IPrompter.Confirm(text)`; if `Console.IsInputRedirected`, return "no" → exit 5 (§10).
- **Timestamps:** UTC, ISO 8601 round-trip format, for both manifest and state.
- **Zip paths:** forward slashes inside the zip (`config/Global/Recommended/x.json`). On read, reject absolute paths and `..` segments (zip slip), since imported and pulled zips are untrusted.
- **Privacy (CLAUDE.md rule 5):** no code path prints or logs file contents. Diffs print only `game.cfg`/`input.ini` keys and values, which never contain `accountId`.
- **Real config in tests:** never copy the user's live `Config\` into the repo or test fixtures (it contains `accountId`). Fixtures are hand-written minimal files.

---

## Phase 0 — Scaffolding

1. `git init`, `.gitignore` (bin/obj/publish), create sln, `src` and `tests` projects.
2. csproj: `net10.0`, `RuntimeIdentifier=win-x64`, `PublishSingleFile`, `SelfContained`, `EnableCompressionInSingleFile`, `IncludeNativeLibrariesForSelfExtract`, **no trimming** (FluentFTP/SSH.NET use reflection). `app.manifest` with `asInvoker`.
3. Version from `Directory.Build.props` (`Version`, `FileVersion`), exposed via `AssemblyInformationalVersion` for `--version` and the install comparison.
4. `Program.cs` with an empty command tree; `--version` and `--help` work.
5. `publish.ps1`: `dotnet publish -c Release` → `publish\leaguecfg.exe`.

**Done when:** `dotnet test` passes (empty) and the published exe prints its version.

## Phase 1 — Core infrastructure

1. `ExitCode` enum and `LeagueCfgException`.
2. `ProfileName.Validate`: allowed chars, ≤ 64, reserved device names (`CON`, `PRN`, `AUX`, `NUL`, `COM1-9`, `LPT1-9`, also with an extension), no trailing dot or space. Case-insensitive lookup that keeps the display casing.
3. `StorageLocator`: reads or creates `%LOCALAPPDATA%\leaguecfg\location.json`; default root is `%LOCALAPPDATA%\leaguecfg`. Creates `profiles\`, `backups\` and `logs\` on demand.
4. `SettingsStore`: `settings.json` load/save (atomic write), dotted keys (`cloud.host`), env var expansion at use, defaults (Desktop for `exportPath`). Unknown keys are rejected by `set`.
5. `Secrets`: DPAPI `CurrentUser` protect/unprotect → base64. `get` masks secrets as `***`.
6. `FileLogger`: `logs\leaguecfg-<yyyy-MM-dd>.log`, command name, outcome, exit code, timings.
7. `LeaguePathResolver` (§9): setting → Riot metadata YAML (read the single `product_install_full_path:` line with a regex and normalise slashes; no YAML library) → default. Validate that `Config\game.cfg` exists.
8. `LeagueProcessChecker`: `Process.GetProcessesByName` for `LeagueClient`, `LeagueClientUx`, `League of Legends`.
9. Commands: `get`, `set` (hidden password input when the value is omitted), `status` (without drift for now).

**Tests:** name validation, settings round-trip, DPAPI round-trip, path resolution order (with a fake metadata file), env var expansion.

## Phase 2 — Profiles: create, list, delete, export, import

1. `LiveConfig`: recursively enumerate `Config\` (relative paths, stable order), SHA-256 and size per file. Open files with `FileShare.ReadWrite` so a running client doesn't block `create`.
2. `Manifest` (System.Text.Json source-generated context): `formatVersion`, `name`, timestamps, `toolVersion`, `cfgVersion`, `files[]`, optional `kind`/`sourceProfile`.
3. `IniDocument` (needed here for `CfgVersion`): read-only, order-preserving, case-preserving, tolerates leading blank lines, duplicate keys and lines without `=`.
4. `ProfileZip.Write`: write to `<name>.zip.tmp` then move over the target, so a crash never leaves a broken profile. `ProfileZip.Open/Verify`: check manifest and every hash; a mismatch means "corrupt".
5. `ProfileStore`: `create` (overwrite prompt, keeps `createdAt`; warns if League is running), `list` (name, times, patch, active marker, backup count; `--backups [<name>]`), `delete` (confirm; ask whether to delete backups; clear `activeProfile` if needed), `export` (copy zip to `--out` or `exportPath`), `import` (verify, zip-slip check, `--name` override and rewrite of the manifest name, overwrite prompt).
6. `backup` alias for `create`.

**Tests:** create→verify round-trip including the `Global\Recommended` subfolder; corrupt zip detection; zip-slip rejection; overwrite keeps `createdAt`; import with `--name`.

## Phase 3 — State and drift

1. `StateStore`: `state.json` (`activeProfile`, `switchedAt`, `fileHashes`, optional `restoredFromBackup`).
2. Written after `create` and (later) after `switch`.
3. Drift = live hashes vs `fileHashes`, excluding `PersistedSettings.json`. New or missing files count as modified.
4. `status` and `list` show `(unchanged)` / `(modified since switch: …)` / `(restored from backup <ts>)`.

**Tests:** drift detection for changed, added and removed files; `PersistedSettings.json` ignored.

## Phase 4 — Diff engine

1. `ConfigDiff`: per file `changed`/`added`/`unchanged`, plus the list of live-only files (needed by §5 step 4). Exclude `PersistedSettings.json`.
2. For `game.cfg`/`input.ini`: key-level diff by `(section, key)`; output `[Section] Key: old → new`, added and removed keys. Duplicate keys: compare by occurrence index.
3. YAML/JSON and other files: `changed` only, by hash.
4. `CfgVersion` mismatch warning.
5. `DiffRenderer`: truncate key lists to 20 lines with a note unless `--verbose`. Make sure the console uses UTF-8 so `→` prints correctly (fall back to `->` if the output encoding can't show it).

**Tests:** key diffs with added/removed/changed keys, culture independence (run a test under `de-DE`), truncation.

## Phase 5 — Switch and safety backups

Implement `SwitchService` following §5 exactly:

1. Process check → exit 3.
2. Open and verify the profile (or backup *n* from `backups\<name>\` for `--backup`; profile not found / backup index out of range → exit 4).
3. Diff, then print it. Nothing differs → "Already up to date", exit 0.
4. Live-only files: warn, offer to add them to the profile (rewrite the zip atomically, new `updatedAt`). Skipped for `--backup`.
5. Read-only check on all target files → abort before anything is written.
6. Confirm → exit 5 on anything other than `y`/`yes`.
7. `BackupStore.Create`: full live snapshot into `backups\<previous active or _none>\<yyyyMMdd-HHmmss>.zip` with `kind: backup`; on failure abort. Then prune to the 5 newest. Handle two backups in the same second with a `-2` suffix.
8. `AtomicFileWriter`: per file write `<file>.leaguecfg.tmp` in the same folder, then `File.Replace` (existing target) or `File.Move` (new target). Never write `PersistedSettings.json`. Create missing subfolders.
9. Update state; print summary and the server-sync reminder (CLAUDE.md rule 2).
10. `restore` alias; `delete` offers to remove backups.

**Tests:** full flow on a temp Config folder with a fake process checker and scripted prompter: running League → 3; decline → 5 and nothing changed; success writes files, leaves `PersistedSettings.json` and live-only files alone, creates a backup, prunes to 5; `--backup 2` loads the right zip and itself takes a backup; read-only target aborts with nothing written.

**Manual check on the real install** (client closed): create a profile, change one setting in game, switch back, verify in game.

## Phase 6 — Cloud

1. `ICloudProvider` as in §7, plus `RemoteIndex` (`index.json`: name → updatedAt, sha256). Rebuild from the zips' manifests if missing or unreadable. Update the index after each upload/delete.
2. `OneDriveProvider`: file I/O on `cloud.path`; warn if missing. Upload as `<name>.zip.tmp` → rename.
3. `FtpsProvider` (FluentFTP): explicit TLS only (`FtpEncryptionMode.Explicit`, validate certificate normally), temp upload + rename. Map connection, auth and path errors to exit 6.
4. `SftpProvider` (SSH.NET): `HostKeyReceived` handler; if no `cloud.sftpHostKey` is pinned, show the SHA-256 fingerprint and ask; store it on `y`. A mismatch with the pinned key is a hard error (exit 6). Temp upload + rename.
5. `SyncService`: `push`, `pull` (newer wins by `updatedAt`; equal hash → "Already up to date"; pulled zips are verified and zip-slip checked before they replace a local profile), `remote` (list with newer/older/same/remote-only/local-only), `delete --remote` (works for remote-only profiles too, Q7).
6. Safety backups are never uploaded (Q10).

**Tests:** all sync rules against `OneDriveProvider` on a temp folder; index rebuild. FTPS/SFTP: manual test against a local server (e.g. a Docker SFTP container), documented in the README.

## Phase 7 — Self-install

1. `Program` start: resolve the current exe with `Environment.ProcessPath` (`Assembly.Location` is empty in single-file builds). If not running from `%ProgramFiles%\leaguecfg\` and the installed `FileVersion` is missing or older → start `leaguecfg.exe install --from "<path>"` with `Verb = "runas"`, `UseShellExecute = true`, wait for it; catch `Win32Exception` (UAC declined) and continue. Then run the requested command.
2. Skip the hook when the command itself is `install`/`uninstall`, and in Debug builds (`#if DEBUG`), otherwise every `dotnet run` during development would trigger UAC. Release builds always self-install (Q5).
3. `install`: copy to `leaguecfg.exe.new` in the install folder, swap with `File.Replace` (retry a few times if the target is in use, then give up silently), add the folder to the system PATH in `HKLM\...\Session Manager\Environment` (preserve `REG_EXPAND_SZ`, don't duplicate), write the Apps & Features key (`DisplayName`, `DisplayVersion`, `Publisher`, `UninstallString`, `InstallLocation`, `NoModify`, `NoRepair`), broadcast `WM_SETTINGCHANGE` via `SendMessageTimeout` P/Invoke. Print the "open a new terminal" line on first install only.
4. `uninstall`: re-launch elevated if needed; remove the PATH entry and registry key; ask about the storage folder (the question is asked in the non-elevated parent, so it uses the user's `%LOCALAPPDATA%`, not the admin's). A running exe can't delete itself: schedule deletion of the install folder with `cmd /c timeout 2 & rmdir /s /q` or `MoveFileEx(DELAY_UNTIL_REBOOT)`.

**Tests:** version comparison and PATH string editing as unit tests. The rest is a manual checklist on a VM or test account: fresh install, upgrade, same version, UAC declined, uninstall.

## Phase 8 — Storage move and polish

1. `set storagePath <path>`: copy `settings.json`, `state.json`, `profiles\`, `backups\` to the new root, verify, update `location.json`, then delete the old copies. Refuse if the target already contains a leaguecfg store.
2. Help texts and examples for every command; consistent message style.
3. README: install, commands, cloud setup, server-sync caveat.
4. End-to-end manual test against the real `C:\Riot Games\League of Legends\Config\` with the client closed.

---

## Suggested order and checkpoints

| Milestone | Phases | Usable result |
|---|---|---|
| M1 | 0–3 | Local profiles: create, list, delete, export, import, status with drift |
| M2 | 4–5 | `switch` with diff and safety backups. This is the core feature. |
| M3 | 6 | Cloud push/pull via OneDrive, FTPS, SFTP |
| M4 | 7–8 | Self-install, storage move, docs, release build |

## Risks to watch

- **Client rewriting files on exit:** covered by the process check, but a client that starts during a switch could still race. Keep the write window short (all temp files written first, then the swaps).
- **Locked files during `create`:** opening with `FileShare.ReadWrite` should work; if a file is locked exclusively, report which one and abort rather than storing a partial profile.
- **`File.Replace` on OneDrive-synced or AV-scanned folders** can fail transiently; retry a few times before giving up.
- **Self-install surprise:** elevation on every unversioned dev run is avoided by the Debug guard; make sure CI/test runs use Debug or call commands in-process.
