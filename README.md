<p align="center"><img src="assets/icon.png" width="96" alt="RibbonFeed"></p>

# RibbonFeed

A slim news ribbon that stays on top of your windows and scrolls the latest headlines from your RSS and Atom feeds, the way a news channel runs its ticker.

**Stay in the loop without leaving your work.** Part of [OpusGrade](https://github.com/AntreasKouloumis/OpusGrade).

## Download

**[Download RibbonFeed.exe](https://github.com/AntreasKouloumis/RibbonFeed/releases/latest/download/RibbonFeed.exe)** for Windows 10 and 11.

Run it and click **Install**. It installs for you only, with no admin rights, adds a Start Menu entry and shows up in **Settings > Apps** with an uninstaller. Running a newer exe later updates it.

The exe is not code signed yet, so Windows may show "Windows protected your PC". Click **More info**, then **Run anyway**.

## How it works

The ribbon reads every feed you have switched on, keeps the newest headlines of each and deals them out in turn, so one busy feed never hides the others. Each headline runs in italics, led by its source's name, and the list refreshes every 10 minutes.

- **Click** a headline to open the story in your browser.
- **Hover** over the ribbon to pause it.
- **Drag** the mark on the left, or the ribbon itself, to move it.
- **Right-click** for Refresh now, Pause, Feeds, Settings and Close.

## Feeds

| Feed | Source |
|---|---|
| General news | BBC News, World |
| Tech news | Ars Technica |
| Crypto news | CoinDesk |
| Investment news | CNBC, Investing |

Add any RSS or Atom feed with a name and its address. Untick a feed to hide it for now: it stays in the list, ready to switch back on. Standard feeds can only be hidden; your own can be removed too. **Right-click > Feeds** shows or hides a feed without opening Settings.

## Settings

Click the gear or right-click the ribbon for:

- **Position:** Top or Bottom of the screen, or Free: wherever you drag it. Dropped near the top or bottom edge, it docks there. Each docked position also sets the side the ribbon folds to: left or right.
- **Fold:** the arrow next to the gear folds the ribbon into a small tab with its mark, name and buttons, at the chosen side. Docked, it keeps its screen strip, so windows stay clear of it. The same arrow unfolds it.
- **Keep other windows clear:** when docked, maximised windows stop at the ribbon instead of sliding under it.
- **Text size:** Small, Normal, Large, Larger or Largest. The ribbon grows with the text.
- **Theme:** Default, Darcula, Dark Modern, Dracula, Nord, Catppuccin Mocha, Solarized Light. The same themes as [LaunchWick](https://github.com/AntreasKouloumis/LaunchWick).
- **Headlines:** scrolling speed, how often to refresh, and how many headlines to take from each feed.
- **Start with Windows.**

## Build from source

RibbonFeed is one C# file. `build.bat` compiles it with the C# compiler that ships with Windows (.NET Framework 4.8), so there is nothing to install. It then starts the new exe, which installs or updates itself. With the .NET SDK, `dotnet publish -c Release -o bin/out` builds the same app from `RibbonFeed.csproj`.

## Uninstall

**Settings > Apps > RibbonFeed > Uninstall.** It asks whether to keep your feeds and settings.

## License

MIT. Made by [Antreas Kouloumis](https://www.antreaskouloumis.com).
