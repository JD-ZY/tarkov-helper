# Tarkov Helper

A free Windows app for Escape from Tarkov. Open it next to the game: it follows
your quests and raids by itself, and shows you where you are on the map.

**[Download the latest version](https://github.com/JD-ZY/tarkov-helper/releases/latest/download/TarkovHelper.zip)**
(Windows 10 or 11, 64-bit)

![The map during a raid](docs/map.png)

## What it does

**During a raid**
- Take a screenshot (Print Screen) and the map shows where you are, which way
  you're facing, and how far away each extract and quest step is, also when it's on
  another floor.
- Double-tap O and it shows only the extracts you've been given this raid.
- The areas your quest steps count in, bosses, mines and snipers, locked doors and
  which of them you have the key for, where items can lie around, and where other
  PMCs may have started.
- Press **Insert** to see what's left to do on this map over the game, nearest first.
- While a map loads, a card shows your quests there, what to bring and which bosses
  there may be.
- An optional small map on top of the game, for people with one screen. It's off
  until you turn it on, with **Home** or in Settings.
- Quest steps tick themselves off when the game says you've finished one.

**Between raids**
- **Quests:** what's active, what you can start next, rewards, what each one needs
  and what makes it fail, and a tree of which quests lead to which.
- **Raid plan:** pick a map to see what to do there, what to bring and which bosses
  your quests want.
- **Items:** point at an item in Tarkov and press **Alt+Left Click** to see what it's
  worth and whether a quest or your hideout needs it.
- **Keep list:** everything you shouldn't sell yet, how many you have and
  where to get the rest.
- **Keys, ammo and hideout:** what each key opens, which rounds go through which
  armour, and which upgrades you can build now.
- **Gear:** compare weapons, armour, helmets, headsets, bags, medicine and more, and
  see who sells them to you.
- **Builds:** the best parts for any weapon out of the ones you can get, and a build
  that passes for each weapon quests like Gunsmith ask for. **Insert** can show the
  parts over the game while you're buying them.
- **Traders:** what the next loyalty level takes and gives.
- **Season:** what's different in PvP Season, with a planner for its perks. The UN's
  quests are in the quest list, and the map says what each extract asks for.
- Search everything with **Ctrl+F**, make the text bigger, or save your progress to a
  file for another PC.

PvP, PvP Season and PvE each have their own progress, quests, bosses and prices.

| | |
| --- | --- |
| ![Quests](docs/quests.png) | ![Items](docs/item.png) |
| ![Weapon builds](docs/builds.png) | ![The quest tree](docs/quest-tree.png) |
| ![Ammo](docs/ammo.png) | ![The small map](docs/overlay.png) |

## Installing

1. Download `TarkovHelper.zip` from the link above.
2. Right-click it, choose **Extract All**, and put the folder anywhere you like.
   Somewhere in your own user folder is best, so the app can update itself.
3. Open the folder and run `TarkovHelper.App.exe`.

Windows may say it doesn't recognise the app, because it isn't signed with a paid
certificate. Choose **More info**, then **Run anyway**.

New versions are downloaded in the background, and the app asks before it restarts.

## Is it safe to use?

The app only reads things you can see or open yourself: Tarkov's log files, the names
of your screenshots, and your own screen. It doesn't read or change the game's memory,
files or network traffic, and it never presses anything for you.

It isn't made or approved by Battlestate Games, and they don't approve apps like this
one, so using it is your own decision.

Your progress and settings stay on your PC, in `%LocalAppData%\TarkovHelper`. The app
only goes online for game data and maps (tarkov.dev, and GitHub for the list of maps)
and for its own updates (GitHub). It sends nothing about you.

## If something doesn't work

- **The map doesn't move:** Settings shows whether your screenshots folder was found.
- **Item lookup or quest reading finds nothing:** run Tarkov in borderless mode. It's
  been tried most at 1920x1080 with the game in English.
- **The small map doesn't show:** it needs borderless mode too, and appears after your
  first screenshot in a raid.
- Anything else: [report it](https://github.com/JD-ZY/tarkov-helper/issues). It helps to
  attach `app.log`, which you'll find through **Open data folder** in Settings.

## Building it

You need the .NET 8 SDK.

```
dotnet run --project src/TarkovHelper.App
dotnet test tests/TarkovHelper.Core.Tests/TarkovHelper.Core.Tests.csproj
```

`CLAUDE.md` explains how it's put together and `RELEASING.md` how to publish a version.

## Thanks

Game data, prices, maps and pictures come from [tarkov.dev](https://tarkov.dev). Item
recognition is based on [RatEye](https://github.com/RatScanner/RatEye). Everything else
it's built on is in [the notices](src/TarkovHelper.App/assets/THIRD_PARTY_NOTICES.md).
