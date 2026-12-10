# LeagueSettingsTool

A tool for reading and editing League of Legends configuration files. This document describes those files: where they are, their formats, and the rules for editing them safely.

## Config location

```
C:\Riot Games\League of Legends\Config\
```

This is the default install path. Don't hardcode it; let the user configure it. All files below are relative to this folder.

## File reference

### In-game settings (read by the game process during a match)

| File | Format | Purpose |
|---|---|---|
| `game.cfg` | INI | Main in-game options. Sections include `[General]` (resolution `Width`/`Height`, `WindowMode`, camera, `CfgVersion`), `[Performance]` (graphics, `FrameCapType`), `[HUD]`, `[Volume]`, `[Voice]`, `[Chat]`, `[FloatingText]` (`*_Enabled=0/1` toggles), `[LossOfControl]`, `[ItemShop]`, `[Replay]`, `[Highlights]`, `[GameModes]`, `[MapSkinOptions]`, and mode-specific sections `[TFT]`, `[Swarm]`, `[Mobile]`. The in-game Esc menu edits this file. |
| `input.ini` | INI | Keybinds. Sections: `[GameEvents]`, `[HUDEvents]`, `[ShopEvents]`, `[Quickbinds]`, `[WASD]`. |
| `PersistedSettings.json` | JSON | A server-synced copy of a subset of `game.cfg` and `input.ini`. **Generated automatically; do not write to it.** |

### Client settings (read by the LeagueClient lobby/launcher, "LCU")

| File | Format | Purpose |
|---|---|---|
| `LeagueClientSettings.yaml` | YAML | Install-level settings under `install:`: `globals.locale`, `globals.region`, crash reporting, patcher state. |
| `LCUAccountPreferences.yaml` | YAML | Client UI preferences tied to the account. Top-level keys are client modules (`lol-champ-select`, `lol-chat`, `lol-collection-*`, `lol-notifications`, `lol-perks`, `ranked-eos-notification-*`, etc.). Mostly UI state such as "seen" flags and filters. |
| `LCULocalPreferences.yaml` | YAML | Client preferences for this PC only: `lol-audio` (client master volume, music, ambience), `lol-clash`, `lol-premade-voice`, `lol-replays`, `lol-skins-viewer`, `lol-user-experience`. |
| `PerksPreferences.yaml` | YAML | Saved rune pages under `page-settings.data.pages[]`. |
| `ItemSets.json` | JSON | Custom item sets: `{"accountId": <int>, "itemSets": [...], "timestamp": <epoch ms>}`. |
| `TFTPreferences.yaml` | YAML | Small TFT UI state (`VersionsSeen`). |
| `TFTTeamPlansPreferences.yaml` | YAML | Saved TFT team plans under `team-data`. |
| `Global\Recommended\` | directory | Location for recommended item sets. Usually empty. |

## Format details

### INI files (`game.cfg`, `input.ini`)
- Plain `Key=Value` lines under `[Section]` headers. The files may start with blank lines.
- Booleans are `0`/`1`. Floats use a `.` decimal separator, for example `0.5000`. Parse them with the invariant culture, because the dev machine's locale is German.
- Keys are case-sensitive in practice. Keep the original key spelling and order.
- `game.cfg` `[General] CfgVersion` holds the game patch version. Don't change it.

### Keybind syntax (`input.ini`)
- Each key goes in brackets: `evtUseItem1=[1]`, `evtSysMenu=[Esc]`.
- Modifiers are chained brackets: `evtSmartCastSpell1=[Shift][q]`.
- Unbound is `[<Unbound>]` or an empty value (`evtToggleMinionHealthBars=`).
- Multiple bindings for one action are comma-separated, for example `[q],[F1]`.
- Action names use an `evt` prefix. Ability, item and cast-mode variants follow patterns like `evtCastSpell1..4`, `evtSmartCastSpellN`, `evtSmartPlusSelfCastWithIndicatorSpellN` and `evtUseItem1..7`.

### `PersistedSettings.json` schema
```json
{
  "description": "...",
  "files": [
    { "name": "Game.cfg",  "sections": [ { "name": "<Section>", "settings": [ { "name": "<Key>", "value": "<string>" } ] } ] },
    { "name": "Input.ini", "sections": [ ... ] }
  ]
}
```
All values are strings. File names here are capitalised (`Game.cfg`, `Input.ini`), but on disk they are lowercase.

### YAML files
- Indented with 4 spaces. Most modules follow the shape `<module>: { data: {...}, schemaVersion: <int> }`.
- Some values are JSON stored inside YAML strings, for example `activity-center.data.tabsViewed`. Leave them as strings.
- Keep `schemaVersion` and any keys you don't recognise when you write a file back. Do a round-trip edit, not a regeneration.

## Editing rules (important)

1. **The client must be closed before writing.** LeagueClient and the game rewrite these files on exit and overwrite external edits. Before writing, check that the `LeagueClient`, `LeagueClientUx` and `League of Legends` processes are not running.
2. **Server sync can undo edits.** On login, settings listed in `PersistedSettings.json` can be restored from Riot's servers, which overwrites local edits to `game.cfg`/`input.ini`. Users often work around this by marking the file read-only after editing. If the tool offers that, it must be opt-in and reversible.
3. **Back up before every write.** Make a timestamped copy of each file before modifying it.
4. **Preserve unknown content.** Riot adds keys every patch. Never drop sections, keys or comments the tool doesn't model.
5. **Treat the account ID as private.** `accountId` appears in `ItemSets.json` and `LeagueClientSettings.yaml`. Don't log it, print it or send it anywhere. Exception: profile zips may be pushed unchanged to the user's own configured cloud folder (OneDrive/FTPS/SFTP), even though they contain it.
6. Never modify `PersistedSettings.json`. Its own description points to a `SettingsToPersist.json`, which controls what gets synced. That file is not in `Config\`.

## Environment

- Windows 11. Install root: `C:\Riot Games\League of Legends\`. Neighbouring folders include `Game\`, `Logs\` and `DATA\`.
- Region EUW, locale `en_GB`.

## This repository

- `leaguecfg` implements [SPEC.md](SPEC.md); the build plan is [PLAN.md](PLAN.md). User docs: `README.md`.
- Layout: `src/LeagueCfg` (exe; folders `Cli`, `Core`, `Storage`, `League`, `Profiles`, `Diff`, `Switching`, `Cloud`, `Install`, `Services`), `tests/LeagueCfg.Tests` (xUnit).
- Build and test: `dotnet test`. Release exe: `.\publish.ps1` → `publish\leaguecfg.exe`.
- Release builds self-install on start (UAC prompt); Debug builds skip it. Use the Debug exe for manual runs, with `LEAGUECFG_HOME` set to a scratch folder so the user's real profiles are not touched.
- Tests use synthetic Config folders. Never copy the real `Config\` into the repo or fixtures (rule 5).
- `nuget.config` pins nuget.org as the only package source; central package versions are in `Directory.Packages.props`.
