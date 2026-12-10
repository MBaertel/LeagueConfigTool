# leaguecfg — Specification

A .NET console tool that saves, switches and shares League of Legends configuration profiles. File formats and safe-editing rules are in [CLAUDE.md](CLAUDE.md); this spec builds on them.

Status: ready for implementation. All open questions are resolved (section 12).

---

## 1. Summary of decisions

| Topic | Decision |
|---|---|
| Executable name | `leaguecfg.exe`, flat verb commands (`leaguecfg switch <name>`) |
| Runtime | .NET 10 (LTS), self-contained single-file exe, `win-x64` |
| Profile contents | Everything in `Config\`, recursively |
| `backup` / `create` | Same operation; `backup` is an alias of `create` |
| `restore` / `switch` | Same operation; `restore` is an alias of `switch` |
| Before overwriting live config | Refuse if League is running → show diff (files + INI keys) → warn about live files not in the profile and offer to add them → confirm → safety backup → write |
| Safety backups | Full snapshot of the live config, filed under the profile that was active; the 5 newest per profile are kept; `switch --backup` loads one |
| Patch mismatch | Different `CfgVersion` between profile and live config shows a warning only |
| Read-only lock | Not in v1 |
| Active profile | Tracked, with drift detection by file hash |
| Storage | Configurable, defaults to `%LOCALAPPDATA%\leaguecfg`; tool settings live in the same folder |
| Export | Copies the profile zip; default target is the Desktop; `import` adds a zip as a profile |
| Cloud | Manual `push`/`pull`; providers: OneDrive (local synced folder), FTPS, SFTP; newer wins |
| Cloud privacy | Cloud folder is for the user's own PCs only; zips are uploaded unchanged |
| Credentials | Encrypted with DPAPI (current Windows user) in the settings file |
| Install | Silent self-install on first run: machine-wide to Program Files, system PATH, auto-upgrade |
| League path | Auto-detect, with a manual override setting |

---

## 2. Commands

General syntax: `leaguecfg <command> [arguments] [options]`.

| Command | Alias | Description |
|---|---|---|
| `list` | | List local profiles: name, created/updated time, patch (`CfgVersion`), active marker, number of safety backups. `--backups [<name>]` lists the safety backups (all, or for one profile) with their index and timestamp. |
| `create <name>` | `backup` | Snapshot the live `Config\` folder into a new profile. |
| `switch <name>` | `restore` | Apply a profile to the live `Config\` folder (see §5). `--backup [<n>]` applies safety backup *n* of that profile instead (1 = newest, the default). |
| `delete <name>` | | Delete a local profile. Asks for confirmation. `--remote` also deletes the cloud copy. |
| `status` | | Show League path, storage path, active profile, drift state, whether League is running, cloud provider. |
| `export <name>` | | Copy the profile zip to `--out <dir>` (default: setting `exportPath`, which defaults to the Desktop). |
| `import <zip>` | | Add a zip as a local profile. `--name <name>` overrides the name in the manifest. |
| `push <name>` | | Upload a local profile to the cloud folder (see §7). |
| `pull <name>` | | Download a profile from the cloud folder. |
| `remote` | | List profiles in the cloud folder, with timestamps and whether a local copy is newer, older or the same. |
| `get [<key>]` | | Show one tool setting, or all of them. Secrets are shown as `***`. |
| `set <key> <value>` | | Change a tool setting (see §4). |
| `install` | | Run the self-install explicitly (see §8). |
| `uninstall` | | Remove the installed exe and the PATH entry. Asks whether to delete the storage folder too (default: keep). |
| `--version`, `--help` | | Standard. |

### Profile names
- Allowed characters: letters, digits, space, `-`, `_`, `.`. Maximum 64 characters. Case-insensitive for lookup; the original casing is kept for display.
- The file on disk is `<name>.zip`, so names must also be valid Windows file names (reject `CON`, `NUL` and similar).

### Exit codes
| Code | Meaning |
|---|---|
| 0 | Success |
| 1 | General error |
| 2 | Invalid arguments |
| 3 | League is running (write refused) |
| 4 | Profile not found |
| 5 | User cancelled at a prompt |
| 6 | Cloud provider error (connection, authentication, path) |

---

## 3. Profile format

A profile is one zip file: `<storage>\profiles\<name>.zip`.

```
<name>.zip
├── manifest.json
└── config\
    ├── game.cfg
    ├── input.ini
    ├── PersistedSettings.json
    ├── LeagueClientSettings.yaml
    ├── ... (every file under Config\, folder structure preserved)
    └── Global\Recommended\...
```

`manifest.json`:
```json
{
  "formatVersion": 1,
  "name": "Ranked",
  "createdAt": "2026-12-10T21:00:00Z",
  "updatedAt": "2026-12-10T21:00:00Z",
  "toolVersion": "1.0.0",
  "cfgVersion": "<value of game.cfg [General] CfgVersion>",
  "files": [
    { "path": "game.cfg", "sha256": "…", "size": 12345 }
  ]
}
```

Rules:
- Files are stored byte for byte. `create` does not parse or normalise them.
- `PersistedSettings.json` is stored in the zip for reference, but `switch` never writes it (CLAUDE.md rule 6).
- `updatedAt` is the timestamp used to decide "newer wins" in cloud sync (§7).
- `accountId` is present in the zip contents. The tool never prints file contents that could contain it, and never writes it to logs (CLAUDE.md rule 5).

---

## 4. Storage and tool settings

### Layout
```
%LOCALAPPDATA%\leaguecfg\       (default storage root)
├── settings.json               tool settings
├── state.json                  active profile + hashes (§6)
├── profiles\<name>.zip
├── backups\<profile>\<yyyyMMdd-HHmmss>.zip   safety backups taken before every switch (§5a)
└── logs\
```

### Moving the storage root
Settings live inside the storage root, so the tool needs a fixed place to find the root after it has moved. `%LOCALAPPDATA%\leaguecfg\location.json` always exists and contains `{ "storageRoot": "<path>" }`. `set storagePath <path>` moves `settings.json`, `state.json`, `profiles\` and `backups\` to the new folder and updates `location.json`.

### Settings (`settings.json`)
| Key | Default | Description |
|---|---|---|
| `storagePath` | `%LOCALAPPDATA%\leaguecfg` | Storage root (see above). |
| `leaguePath` | *(auto-detected)* | League install root. When empty, it is auto-detected (§9). |
| `exportPath` | Desktop (`Environment.SpecialFolder.Desktop`) | Default target folder for `export`. |
| `cloud.provider` | `none` | `none`, `onedrive`, `ftps` or `sftp`. |
| `cloud.path` | | OneDrive: a local folder path. FTP: the remote directory. |
| `cloud.host`, `cloud.port`, `cloud.user` | | FTPS/SFTP only. |
| `cloud.password` | | Encrypted with DPAPI (`DataProtectionScope.CurrentUser`); stored base64. Set via `set cloud.password` with hidden input when no value is given. |
| `cloud.sftpHostKey` | | SFTP host key fingerprint, pinned on first connection after the user confirms it. |

All paths in settings accept environment variables (`%USERPROFILE%`) and are expanded at use.

---

## 5. Switch (restore) flow

`leaguecfg switch <name>`:

1. **Process check.** If `LeagueClient`, `LeagueClientUx` or `League of Legends` is running, print a message asking the user to close it and exit with code 3. No waiting, no killing.
2. **Load** the profile zip and check its manifest hashes. Abort if the zip is corrupt.
3. **Diff** the profile against the live `Config\` folder:
   - Per file: `changed`, `added` (in profile, not live) or `unchanged`.
   - For `game.cfg` and `input.ini`: list changed keys as `[Section] Key: old → new`, and added or removed keys. Parse with the invariant culture.
   - For YAML/JSON files: show `changed` only.
   - `PersistedSettings.json` is excluded from the diff.
   - Long key lists are truncated to 20 lines with a note; `--verbose` shows all of them.
   - If `game.cfg`'s `CfgVersion` in the profile differs from the live one, show a warning: `Profile was saved on patch <x>, live config is <y>. Settings may be outdated.` The switch is not blocked.
4. **Files not in the profile.** Live files that the profile does not contain (e.g. a file added by a newer patch) are never deleted or changed. The tool warns about them:
   ```
   Warning: 2 live files are not in profile "Ranked" and will be left as they are:
     NewFeaturePreferences.yaml
     Global\Recommended\foo.json
   Add them to profile "Ranked"? [y/N]
   ```
   On `y`, the live copies are added to the profile zip and the manifest gets a new `updatedAt`. (Skipped with `--backup`, because backups are not edited.)
5. **Confirm**: `Overwrite your current League settings with profile "<name>"? [y/N]`. Anything but `y`/`yes` cancels (exit code 5). If nothing differs, print "Already up to date" and stop.
6. **Safety backup** (CLAUDE.md rule 3, details in §5a). Abort if the backup fails.
7. **Write**: replace the files, except `PersistedSettings.json`. Write each file to a temp file in the same folder, then use `File.Replace`/move, so a crash never leaves a half-written file. Read-only target files are checked for before step 6; if any are found, report them and abort before writing anything.
8. **Update state** (§6) and print a summary. Remind the user that server sync may restore some settings on next login (CLAUDE.md rule 2).

### 5a. Safety backups

- **What:** a full snapshot of the live `Config\` folder, in the same zip format as a profile (§3), with `"kind": "backup"` and `"sourceProfile": "<name>"` added to the manifest.
- **Where:** `<storage>\backups\<profile>\<yyyyMMdd-HHmmss>.zip`, where `<profile>` is the profile that was active **before** the switch. That is the profile whose state is being overwritten. If no profile was active, the folder is `backups\_none\`.
- **Retention:** the 5 newest backups per profile are kept; older ones are deleted after a new backup is written successfully.
- **Loading:** `switch <name> --backup [<n>]` applies backup *n* from `backups\<name>\` (1 = newest, default). It runs the same flow as a normal switch (process check, diff, warning, confirm). That includes taking a new safety backup first, so loading a backup can itself be undone. After loading a backup, `activeProfile` is set to `<name>`, and `status` shows `(restored from backup <timestamp>)`.
- **Deleting a profile** asks whether to delete its backups too (default: keep).

`create <name>` when the name exists: prompt `Profile "<name>" exists. Overwrite? [y/N]`. Overwriting keeps `createdAt` and sets a new `updatedAt`. `create` reads files only, so it does not need the process check. It does warn if League is running, because the files may be about to change.

---

## 6. Active profile and drift

`state.json`:
```json
{
  "activeProfile": "Ranked",
  "switchedAt": "2026-12-10T21:00:00Z",
  "fileHashes": { "game.cfg": "sha256…", "input.ini": "sha256…" }
}
```

- Written after a successful `switch`, and after `create` (the live config then equals the new profile).
- `status` and `list` compare the current live hashes with `fileHashes`, excluding `PersistedSettings.json`:
  - `Active: Ranked (unchanged)`
  - `Active: Ranked (modified since switch: game.cfg, input.ini)`
- Deleting the active profile clears `activeProfile`.

---

## 7. Cloud integration

### Provider abstraction
All cloud access goes through one interface, so a dedicated sync server can be added later without changing commands:

```csharp
interface ICloudProvider
{
    Task<IReadOnlyList<RemoteProfile>> ListAsync(CancellationToken ct);   // name, updatedAt, size
    Task UploadAsync(string name, Stream zip, CancellationToken ct);
    Task<Stream> DownloadAsync(string name, CancellationToken ct);
    Task DeleteAsync(string name, CancellationToken ct);
}
```

`updatedAt` on the remote side is read from the zip's `manifest.json`, not from file system timestamps, because OneDrive and FTP servers change mtimes. To avoid downloading every zip for `remote`, each provider also keeps an `index.json` in the cloud folder (name → updatedAt, sha256). That index is rebuilt from the manifests if it is missing or damaged.

### Providers
| Provider | Implementation |
|---|---|
| `onedrive` | Plain file I/O on a local folder inside the user's OneDrive directory. The OneDrive client does the syncing. No API and no login. Warn if the folder does not exist. |
| `ftps` | Explicit FTPS (TLS) via FluentFTP. Plain FTP is rejected. |
| `sftp` | SSH.NET. Host key pinned on first use after the user confirms it. |

### Push / pull rules ("newer wins")
- `push <name>`: if there is no remote copy, or the local `updatedAt` is newer, upload. If the remote copy is newer, don't upload; print `Remote copy is newer (<time>); not uploaded.` If they are equal (same hash), print `Already up to date`.
- `pull <name>`: the same rule in the other direction. Pulling never touches the live config; the user runs `switch` afterwards.
- Uploads go to a temp name and are then renamed, so a half-uploaded zip is never visible.

---

## 8. Self-install

Goal: running the exe from anywhere installs or upgrades it machine-wide without asking.

**Install target:** `%ProgramFiles%\leaguecfg\leaguecfg.exe`, and that folder is added to the **system** PATH (`HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment`). Broadcast `WM_SETTINGCHANGE` afterwards.

**On every start:**
1. If the exe is running from the install folder, continue normally.
2. Otherwise compare versions:
   - Not installed, or the installed version is older → start `leaguecfg.exe install --from "<current path>"` elevated (`runas` verb). Windows shows its UAC prompt; the tool itself asks nothing.
   - Same or newer installed → no action.
3. Whatever the install outcome, run the requested command from the current exe.
4. If UAC is declined or fails, run the command anyway; the install is tried again on the next run.

**Install step (elevated):** copy the exe to a temp name in the install folder, swap it in, add the PATH entry if missing, and register an uninstall entry in Apps & Features (`HKLM\...\Uninstall\leaguecfg`). If the installed exe is in use (another instance running), retry briefly, then give up silently; it will try again next run.

**Note:** PATH changes only apply to terminals opened afterwards. After a first install, print one line: `Installed. Open a new terminal to use 'leaguecfg' from anywhere.`

**`uninstall`:** elevated; removes the exe, the PATH entry and the Apps & Features entry. Asks whether to delete the storage folder (default: keep).

---

## 9. League path detection

Order:
1. `leaguePath` setting, if set.
2. Riot Client metadata: `C:\ProgramData\Riot Games\Metadata\league_of_legends.live\league_of_legends.live.product_settings.yaml` → `product_install_full_path` (verified 2026-12-10; the value uses forward slashes, e.g. `"C:/Riot Games/League of Legends"`, so normalise it).
3. Default: `C:\Riot Games\League of Legends`.

The resolved path must contain `Config\game.cfg`; otherwise print an error that suggests `leaguecfg set leaguePath <path>`.

---

## 10. Implementation notes

- **Project:** `net10.0`, `<PublishSingleFile>true</PublishSingleFile>`, `<SelfContained>true</SelfContained>`, `<RuntimeIdentifier>win-x64</RuntimeIdentifier>`. Add an `app.manifest` with `asInvoker`; only the `install`/`uninstall` child process is elevated.
- **Libraries:** System.CommandLine (parsing), FluentFTP (FTPS), SSH.NET (SFTP), `System.IO.Compression` (zip), `System.Text.Json`. A YAML library is not needed in v1, because YAML files are only compared by hash.
- **INI diff parser:** read-only, preserves order and casing, tolerates leading blank lines and duplicate keys; invariant culture.
- **Logging:** `<storage>\logs\leaguecfg-<date>.log`. Never log file contents, `accountId` or credentials.
- **Prompts:** if stdin is redirected (not interactive), a prompt counts as "no" and the command exits with code 5.

---

## 11. Out of scope for v1

- Read-only locking of `game.cfg`/`input.ini`.
- Editing individual settings or keybinds (the tool works with whole profiles only).
- Partial profiles (only some files).
- Microsoft Graph / OneDrive API access.
- Plain (unencrypted) FTP.
- Dedicated sync server (prepared for by `ICloudProvider`).
- Stripping private data from exports.

---

## 12. Open questions

None.

### Resolved

| # | Question | Decision |
|---|---|---|
| Q1 | How long are safety backups kept? | The 5 newest per profile (§5a). |
| Q2 | How is a safety backup restored? | `switch <name> --backup [<n>]` (§5a). |
| Q3 | Live files not in the profile? | Left alone, with a warning and an offer to add them to the profile (§5 step 4). |
| Q4 | Profile from a different patch? | Warning only (§5 step 3). |
| Q5 | Can the automatic self-install be turned off? | No. |
| Q6 | Should `win-arm64` builds be produced as well? | No, `win-x64` only. |
| Q7 | Should `delete --remote` work for a profile that only exists remotely? | Yes. |
| Q8 | `%APPDATA%` (Roaming) or `%LOCALAPPDATA%` as the default storage root? | `%LOCALAPPDATA%` (zips and backups are machine-local data; cloud sync covers multi-PC use). |
| Q9 | Should the tool support a `rename` command? | No. |
| Q10 | Should safety backups be pushed to the cloud too? | No, local only. |
