# leaguecfg

Save, switch and share League of Legends configuration profiles from the command line.
A profile is a snapshot of the whole `Config\` folder (`game.cfg`, `input.ini`, the client YAML files, …).

## Install

Run `leaguecfg.exe` once from anywhere. It installs itself to `%ProgramFiles%\leaguecfg`, adds that folder to the
system PATH and registers in *Apps & Features* (Windows shows one admin prompt). Newer versions upgrade the same way.
Open a new terminal afterwards to use `leaguecfg` from anywhere. `leaguecfg uninstall` removes it again.

## Usage

```
leaguecfg create Ranked          save the current settings as "Ranked"   (alias: backup)
leaguecfg list                   list profiles; * marks the active one
leaguecfg switch ARAM            apply a profile (shows a diff, asks, backs up first)   (alias: restore)
leaguecfg status                 League path, storage, active profile and whether it was changed since
leaguecfg delete ARAM            delete a profile (--remote also deletes the cloud copy)
leaguecfg export Ranked          copy the profile zip to the Desktop (or --out <dir>)
leaguecfg import Ranked.zip      add a zip as a profile (--name <name> to rename)
```

**Close the League client before switching.** The client rewrites these files when it exits, and `switch` refuses
to run while `LeagueClient`, `LeagueClientUx` or `League of Legends` is running.

Riot's server sync may restore some `game.cfg`/`input.ini` settings when you log in (the ones listed in
`PersistedSettings.json`). `leaguecfg` never writes `PersistedSettings.json`.

### Safety backups

Every `switch` first saves the live config as a safety backup, filed under the profile that was active.
The 5 newest per profile are kept.

```
leaguecfg list --backups               show backups with their index (1 = newest)
leaguecfg switch Ranked --backup       load the newest backup of "Ranked"
leaguecfg switch Ranked --backup 3     load backup 3
leaguecfg switch _none --backup        backups taken while no profile was active
```

### Cloud sync between your PCs

`push` and `pull` copy profiles to a cloud folder; the newer copy wins (by the profile's `updatedAt`).
`pull` never changes your live settings; run `switch` afterwards. The cloud folder is meant for your own PCs only:
profile zips contain your account ID.

```
leaguecfg set cloud.provider onedrive
leaguecfg set cloud.path "%USERPROFILE%\OneDrive\leaguecfg"

leaguecfg set cloud.provider sftp          # or ftps (explicit TLS; plain FTP is not supported)
leaguecfg set cloud.host example.org
leaguecfg set cloud.port 22
leaguecfg set cloud.user me
leaguecfg set cloud.password               # asks without echo; stored encrypted for your Windows user (DPAPI)
leaguecfg set cloud.path /leaguecfg

leaguecfg push Ranked
leaguecfg remote                           # compare cloud and local copies
leaguecfg pull Ranked
```

For SFTP, the server's host key fingerprint is shown and pinned on the first connection.

### Settings

`leaguecfg get` lists all settings; `leaguecfg set <key> <value>` changes one (`""` clears it).

| Key | Default |
|---|---|
| `storagePath` | `%LOCALAPPDATA%\leaguecfg`; `set storagePath <dir>` moves profiles, backups and settings |
| `leaguePath` | auto-detected from the Riot Client, else `C:\Riot Games\League of Legends` |
| `exportPath` | Desktop |
| `cloud.provider`, `cloud.path`, `cloud.host`, `cloud.port`, `cloud.user`, `cloud.password`, `cloud.sftpHostKey` | see above |

### Exit codes

0 success · 1 error · 2 invalid arguments · 3 League is running · 4 profile not found · 5 cancelled · 6 cloud error.
Prompts answer "no" when input is redirected, so non-interactive runs of commands that need confirmation exit with 5.

## Development

```
dotnet test                 # unit tests
.\publish.ps1               # tests + single-file exe in .\publish\leaguecfg.exe
```

- Debug builds never self-install; Release builds always do. Don't run a Release exe casually: it shows a UAC prompt.
- `LEAGUECFG_HOME=<dir>` makes the tool keep `location.json` (and so, by default, all its data) in `<dir>` instead of
  `%LOCALAPPDATA%\leaguecfg`, which is handy for trying things without touching your real profiles.
- File formats and editing rules: [.claude/CLAUDE.md](.claude/CLAUDE.md). Specification: [.claude/SPEC.md](.claude/SPEC.md).

### Manual test checklist (not covered by unit tests)

- **Self-install** (VM or spare account): first run installs and prints the "open a new terminal" line; a newer
  build upgrades; the same version does nothing; declining UAC still runs the command; `uninstall` removes the exe,
  the PATH entry and the Apps & Features entry, and asks about the storage folder.
- **FTPS**: against a server with a valid certificate; a self-signed certificate must be rejected.
- **SFTP**: e.g. `docker run -p 2222:22 atmoz/sftp me:pass:::leaguecfg`; first connect asks to pin the key; a changed
  key is refused with exit 6.
- **Real config**: with the client closed, `create` a profile, change a setting in game, `switch` back, and check it in game.

### Releases

Publishing a GitHub release builds the exe and attaches `leaguecfg.exe` and its SHA-256 checksum to that release
(`.github/workflows/release.yml`). The release's tag sets the version that self-install compares, so name it like
`1.0.0` or `1.1.0-beta.1` (a leading `v` is fine too):

```
gh release create 1.0.0 --generate-notes      # or: GitHub → Releases → Draft a new release
```

GitHub runs the workflow as it is in the tagged commit, so the tag must point at a commit that has the workflow
(usually the latest `main`). For an existing release, run it by hand: Actions → Release → Run workflow, enter the tag.
