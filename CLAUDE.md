# Tarkov Helper

A Windows desktop app (WPF, .NET 8) for Escape from Tarkov: quest tracking,
hideout/ammo lookup, and a live map overlay showing extracts, loot, and
quest objective markers relative to the player's actual in-raid position.

Repo: https://github.com/JD-ZY/tarkov-helper (public). Distributed as a
self-contained zip attached to GitHub Releases; installed copies
auto-update themselves (see "Self-update" below).

## Solution layout

- `src/TarkovHelper.Core` - all logic with no UI dependency: tarkov.dev API
  clients, quest/hideout/ammo repositories (fetch + local cache + local
  progress persistence), EFT log parsing, map coordinate transforms, the
  self-updater. This is the project with test coverage.
- `src/TarkovHelper.App` - WPF UI (see "The window" below), screen capture /
  OCR for the item-lookup hotkey feature, global input hook.
- `tests/TarkovHelper.Core.Tests` - xUnit tests for Core only. Run with
  `dotnet test tests/TarkovHelper.Core.Tests/TarkovHelper.Core.Tests.csproj`.
  A crash also ends with "Passed!", so look for "Aborted" too.
- `tools/` - one-off standalone diagnostic console apps used while building
  screen-capture/OCR/icon-matching features (not part of the shipped app,
  not referenced by the solution's normal build/test flow).

## Data sources

- `json.tarkov.dev` static files (`JsonTarkovDevClient`) are the only source
  for quests, hideout, ammo, items, extracts and loot. The old GraphQL API
  (`api.tarkov.dev/graphql`) has been retired and answers HTTP 410 - don't
  reintroduce it.
- Map images/calibration come from `maps.json` in the-hideout/tarkov-dev
  (`MapDataRepository`). Its `svgBounds`, when present, is the area the SVG
  covers and differs from `bounds`; use `MapCalibration.ImageBounds` for
  marker placement.
- Numbers can be missing (`null`) where they never were before. One like that kept
  every PvE quest from loading, so `BlankNumberConverter` reads those as 0.
- Fetched data is cached in `%LocalAppData%\TarkovHelper\*.json` through
  `JsonCache`: refetched after 24 hours, falling back to the old copy if that
  fails. A `CacheSchemaVersion` bump in a repository forces a refetch when a
  cached shape goes stale. `QuestStepTests` has the quest one's number in it.
- `JsonTarkovDevClient` is split by topic (`.Traders.cs`, `.QuestNotes.cs`...).

- Item pictures come with the app (`icons/`, made by `tools/IconDownloader`) and
  are also what item recognition matches against. `ItemPictureRepository`
  downloads the ones for items added since.

## The window

One `MainWindow` with a page per topic, each in its own
`MainWindow.<Page>.cs`. Colours, fonts and control styles are all in
`Theme.xaml`; `AppWindow` is the base with our own title bar.

- `MapView` (`.Markers`, `.Quests`, `.Raid`) is the map. The same one is shown
  as a page or moved into a window of its own (`MainWindow.Map.cs`).
- The quest tree is a page without a button of its own on the left: it opens from
  the quests page. `QuestTree` (Core) lays it out, `QuestTreeView` draws it.
- `MapPicture` draws a map's floors to bitmaps in the background, because
  drawing the SVG on every frame is far too slow. `MapScene` draws the markers
  and is shared with `OverlayMap`.
- `OverlayMap` and `OverlayCard` are ordinary click-through windows over the
  game, off (the map) until the player turns it on. Don't hide them from screen
  capture or otherwise from the anti-cheat.
- `GlobalInputHook` runs on a thread of its own. On the UI thread, any slow
  moment in the app made the player's mouse lag in game.
- The player can make everything bigger (`AppWindow.SetScale`). The map picture is
  scaled back (`MapView.SetTextScale`), or it would go blurry.
- A tick box in a `DataGrid` needs `UpdateSourceTrigger=PropertyChanged`, or its
  change isn't passed on until the row is left.
- `LinkButton` shows its `Content` as text, so bind that and don't put a
  `TextBlock` in it.
- Large grids must stay virtualized, grouping included, or a page takes a
  second to open.

`TarkovHelper.App.exe --data <folder>` runs the app on a copy of the data
folder, for trying things without touching the player's own progress.
`MainWindow(folder, watchInput: false)` does the same without the input hook.

## PvE vs PvP/PvP Season

These are genuinely separate in-game characters with independent progress -
not a filter on one dataset. `GameMode` has all three (`Regular`, `Pve`,
`PvpSeason`). tarkov.dev has separate data for each (`regular`, `pve`,
`pvp-season`), and each mode has its own cache files. Only the hideout and loot
are shared, because those are the same everywhere (checked December 2026).

The season's own rules:

- Its flea market only takes euros, and `avg24hPrice` is in them. It's converted
  with the euro's base price. Few items have a season price; the normal PvP one
  is then shown, but always labelled as that (`NormalFleaPriceRub`).
- `low24hPrice` in the season's items is the normal market's, in roubles. Don't use it.
- It has its own "UN" extracts, and those replace the normal car extracts. Only one
  of the two sets is right for a mode (`IsHeldByUn`).
- `UntarSeason` (Core) has what tarkov.dev doesn't say about this season, by hand:
  the UN's quests (under the game's own IDs, and tarkov.dev's version wins once it
  has one) and what each extract asks for. It stops by itself when the season ends.
  What guides disagree on or only some say is shown as "Players say". Quests whose
  steps nobody has published (Roll Call and later) only show once accepted.
- The season page's text about UNTAR is by hand too, and hidden in other seasons.
- Extracts for a PMC and a Scav together are switched off in this season.
- The "UN" car extracts cost euros. The ones shut all season
  are left out of the data, but not every raid has all the others.
- UNTAR soldiers (four `untar*` mobs) are one entry in the boss list. Some of
  their areas have stray spots far from the rest (`BossLocation.Split`).

- `GameLogWatcher` parses EFT's own `application.log` "Session mode: ..."
  line to detect which mode is currently live, and fires `GameModeChanged`.
- `QuestRepository` persists both the task cache AND local progress
  (active/completed quest IDs) in mode-scoped files (`tasks-cache-pve.json`
  vs `tasks-cache.json`, `quest-progress-season.json`, etc.) - Regular keeps the original unsuffixed
  names for backward compatibility with existing installs.
- A wipe or new season means a fresh character, but the profile ID doesn't
  change and old logs stay on disk. The only reliable sign is the
  `client/game/profile/create` request in `backend_000.log`
  (`GameLogWatcher.CharacterCreated`). `QuestRepository.StartNewCharacter`
  then clears that mode (keeping a `.before-*.json` backup), and quest events
  older than the character are ignored on replay.
- Things the player types in (hideout levels in `HideoutRepository`; level,
  faction and trader level in `PlayerCharacterRepository`) are per mode too.
  They're cleared when the file is older than the character
  (`ModeFiles.ClearIfOlderThan`), so don't rewrite those files without reason.
- A new file with progress in it has to be added to `ProgressCopy.PerMode`, or it's
  left out when the player saves their progress to a file.
- `mode` is a required parameter on every `QuestRepository` method on purpose:
  a default value once let PvE progress be saved to the PvP files unnoticed.
- `MainWindow` reloads quest data whenever `GameModeChanged` fires, so the
  quest list and the map's objective markers both reflect whichever mode
  is actually live.
- `ReplayHistory` (startup quest-progress recovery from past sessions) has
  to reset its internal mode-tracking after finishing, otherwise the live
  tailer's first "Session mode: ..." line can look like "no change" and
  silently fail to fire `GameModeChanged` - see the regression test
  `ReplayHistory_ThenLiveSessionModeLine_StillFiresGameModeChangedEvenIfSameModeAsLastReplayedSession`
  in `GameLogWatcherHistoryTests.cs` for the exact failure mode this guards.

## Planning features

Logic is in Core (`KeepList`, `RaidPlanner`, `AmmoGuide`,
`QuestAvailability.CanStart`), UI in `MainWindow.Planning.cs`. Things about
tarkov.dev's data that are easy to get wrong:

- "Find 3 X" and "hand over 3 X" are separate objectives about the same items.
- Many hand-ins accept any one of several items; show those as one choice.
- About 170 quests have a requirement tarkov.dev can't describe
  (`otherRequirements` of type `globalVariable`). Never claim those are open.
- 23 quests are in the data once for USEC and once for BEAR. Until the player fills
  in their side, only one of the two may be counted.
- Every Customs extract has `switch` set, so that field means nothing.
- What the season asks for at an extract isn't in tarkov.dev's data (`UntarSeason`).
- The logs only record whole quests, never individual objectives. See
  "Quest steps".

## What the player has, and gear

- `Stash` holds how many the player has of things on the keep list, and which keys.
  They enter it themselves. When the keep list needs fewer of something, a quest or
  hideout level took it, so the count goes down too. That may only be done while
  quests, hideout and stash are all from the same mode.
- Loyalty levels are per trader (`PlayerCharacter.LevelWith`). The single
  `TraderLevel` is from before that and only a fallback.
- Which headsets fit under a helmet comes from both items' `conflictingItems`.
  `blocksHeadphones` is false for nearly every helmet that does block them.
- Shotgun damage in the data is per pellet.
- `WeaponBuilder` finds the best parts for a weapon, or ones within a Gunsmith
  quest's limits (`BuildLimits`). Its sums match tarkov.dev's 395 presets: recoil
  percentages add up, and a quest's recoil limit is for up and sideways together.
  It solved all 30 build quests, but none was tried in the game. Outside a raid,
  Insert shows the parts to get (`_shoppingList`).
- A part's root `recoilModifier` is in percent, the one in `properties` a fraction.

## Quest steps

Which objectives are done isn't in EFT's logs, registry or any other local
file we could find (searched December 2026); the game gets it from its server.
Don't read game memory or network traffic for it. It comes from the player:

- A key (default End) reads the quest that's open in game.
  `QuestScreenReader` (App) finds the objective bars by colour and OCRs them,
  `QuestScreenMatcher` (Core) works out the quest and steps. Anything unclear
  is reported and left alone, because a step wrongly marked done vanishes from
  the map. A clear "not done" does untick a step.
- Tick boxes in the quest's details panel.
- Pop-ups at the bottom right of the game's screen, checked once a second
  while Tarkov is the foreground window (`MainWindow.QuestPopups.cs`,
  `QuestPopupTracker` in Core). "Task X is ready to be completed" means every
  step is done. "Subtask completed: X" doesn't say which step, so it's only
  used when just one is possible on that map; otherwise the player is asked to
  press the key. "Find" steps count for that raid only and aren't saved, since
  dying loses the item and the logs don't say whether the player survived.

Saved per mode in `quest-steps*.json` as quest ID -> objective IDs (a few PvE
objective IDs are shared between quests). The game lists steps in a different
order from tarkov.dev, so never match them by position. Only one
`DxgiScreenCapture` can be open per display, so it's shared with item lookup.
Counters ("3/5") are stripped from the text but were never tested on a real
screen, and neither was the quest view on a trader's page.

## Raid info on the map, and item value

`MapView.Raid.cs` (position, bosses), `MapScene` (hazards), `ExtractRow` (distances), and in
Core `MapDetailsRepository`, `CurrentRaid`, `RelativePosition`, `ItemValue`.
The player only wants things that inform or display: nothing may touch the
game's code or memory.

- `MapDetails` is keyed by tarkov.dev's variant names (`night-factory`), unlike
  everything else, which uses `MapNames.BaseName`. Night Factory has its own
  bosses. Use `MapNameResolver.ToVariantName` for it.
- Some bosses only come when triggered (`spawnTrigger`, or a `spawnTime` past
  the end of the raid). Don't show those as ordinary chances.
- A Scav raid has a different profile ID from the PMC's. PvE doesn't log it, so
  there it's the missing countdown (`GameStarting`) that says so. A PMC who
  rejoins a raid has no countdown either, so the ID goes first.
- A raid timer was built and taken out again because the player didn't want it
  (December 2026).
- Distances come from the last screenshot, and only for the map being played.
  Which extracts are open this raid is read off the screen, see below.
- The flea fee formula follows tarkov.dev's `flea-market-fee.mjs`, with rates
  from the data's `fleaMarket`. Items can need a higher level than the flea
  itself (`minLevelForFlea`).

- Where a quest step counts is an area with an outline, a floor and a ceiling
  (`ObjectiveZone`). A marker goes on one of the real spots, never on the average of
  several. "Extract through X" steps only have the exit's internal name, and some
  transit steps only their description (`ParseExits`).
- A screenshot gives the height of the player's head, 1.45 m up (measured on 90 real
  ones). An extract's height is the middle of its area, which can be 50 m high, so
  don't say how far up those are.
- `BossSpawn.MobIds` ties a boss to the quests that want it killed.
- A boss's `items` have a chance each, its `equipment` is only about 15 sample outfits
  in one long list. So the app says who usually wears something, never how often.

## The briefing while a map loads

`MainWindow.Briefing.cs` shows `RaidBriefing` (Core, a short `RaidPlan` plus
bosses) on a card over the game.

- `scene preset path:` is the first line about a raid, 30 seconds to several
  minutes before it starts. It names the map by its file, see
  `MapNameResolver.FromScenePath`. In PvE it's the only line that names it.
- Nothing says that early whether it's a Scav raid. The profile ID in the later
  `profileStatus` line does (a Scav's is one off the PMC's), and then the card
  goes away. PvE doesn't have that line.
- The same card shows what's left to do when the player presses a key (default
  Insert), see `RaidBriefing.DuringRaid`.
- Checked against 214 real raids in the logs. Where the card sits on the
  loading screen was never tried on the real game.

## Which extracts the player has

Neither tarkov.dev nor the logs say. The game lists them at the top right when
a raid starts and on a double-tap of O, so `ExtractListReader` (App) looks for
the green header once a second while Tarkov is in front, and `RaidExtractList`
(Core) matches the names. Built on 44 real 1920x1080 lists: other resolutions
and most Lighthouse, Reserve, Lab and Ground Zero names are untested.

- "??:??:??" means it may be closed. A red label means it has closed (a car
  that left), and those are left out.
- The list slides open and shut, so part of one must never replace a full one.
- `EXFIL01` is a PMC's list, `EXIT01` a Scav's. PMCs do get some extracts that
  tarkov.dev marks as Scav ones (Crossroads, Emercom Checkpoint).
- Some names differ from tarkov.dev's: add those to `GameNames`. The font's
  slashed zero gets read as 2, which matters for Gate 0 and Gate 2.

## Quests and PMC spawns on the map

`MapView.Quests.cs` lists the active quests, with tick boxes for the steps on
the map being shown. A suggested walking route was built and taken out again
because the player didn't want it (December 2026).

PMC spawns (`PmcSpawns`, `MapView.Raid.cs`) are listed per squad member,
about five to a group. Checked against 40 real raids: 34 first screenshots were
within 5m of one. Only shown for the first 5 minutes, and not by itself in PvE,
where other PMCs are bots.

## EFT log sessions

EFT creates a new log folder every launch. `GameLogWatcher.Start` tails the
newest one and rechecks every 5 seconds, so this app can be opened before EFT
and survives EFT restarts.

The app reads the logs while the game is writing them. `LogFileTailer` passes on
whole lines only, and `GameLogWatcher` waits for the rest of a notification:
without that, accepted quests were missing until the next launch.

Tarkov sometimes gives a quest a new ID that tarkov.dev doesn't have yet
(Burning Rubber, December 2026). Then it's only counted as "not in tarkov.dev's
data". `QuestIds` says which old quest it is.

The end of a raid is `BEClient exit successfully` in application.log. The
`UserMatchOver` notification is hardly ever logged any more.

## Self-update

`UpdateChecker` (Core) polls GitHub's releases API
(`repos/JD-ZY/tarkov-helper/releases/latest`, unauthenticated - repo is
public) on every app launch, comparing the running build's
`<Version>` (in `TarkovHelper.App.csproj`) against the release tag
(`vX.Y.Z`). If newer, it downloads the release's `TarkovHelper.zip` asset
in the background, checks it against GitHub's SHA-256, and `MainWindow` shows a
banner with a "Restart to update" button.

`SelfUpdater` (Core) does the actual swap: a running .exe can't overwrite
itself on Windows, so it unpacks the zip into the temp folder and writes a
short PowerShell script that waits for the current process to exit, copies the
files over the install directory with robocopy, relaunches the exe, then
deletes itself. Files the new version no longer has are left behind. User data
lives in `%LocalAppData%\TarkovHelper`, separate from the install directory, so
it's never touched by an update.

**Releasing a new version to everyone who has it installed**: see
`RELEASING.md` for the exact steps - version bump, publish, zip, tag,
`gh release create`. The release asset MUST be named exactly
`TarkovHelper.zip` and the tag MUST be `vX.Y.Z` matching the csproj
version, or `UpdateChecker` won't recognize it.

## Build / test / publish

```
dotnet build TarkovHelper.sln
dotnet test tests/TarkovHelper.Core.Tests/TarkovHelper.Core.Tests.csproj
dotnet publish src/TarkovHelper.App/TarkovHelper.App.csproj -c Release -r win-x64 --self-contained true -o publish/TarkovHelper
```

Publish must be `--self-contained true` - a framework-dependent publish
produces a ".NET must be installed" error dialog on machines without the
.NET 8 runtime, which is most players' machines.

If `TarkovHelper.App.exe` is currently running, `dotnet publish` fails
with a file-lock error (MSB3026/MSB3027) since publish overwrites the
running exe's own files - kill the process first (check with
`tasklist //FI "IMAGENAME eq TarkovHelper.App.exe"`, kill with
`taskkill //PID <pid> //F`).

## GitHub CLI

`gh` is installed but not on PATH by default in a fresh shell here - use:
```
export PATH="$PATH:/c/Program Files/GitHub CLI"
```
Already authenticated as `JD-ZY`.
