# BatLedColours

<img src="assets/icon-256.png" width="96" align="right" alt="BatLedColours icon">

A Windows configuration app for **LEDBlinky**: wire up your LED buttons, choose the button colours of **every game an emulator runs**, and pick animations, all saved straight into the files LEDBlinky reads. LEDBlinky still does the lighting. It is the colour companion to [BatLedBlinky](https://github.com/glassbox-sco/BatLedBlinky), which tells LEDBlinky which game **RetroBat** is starting.

```
BatLedColours  ->  LEDBlinkyControls.xml  <-  LEDBlinky reads it  <-  BatLedBlinky: "sf2" "MAME"
```

**Status: first beta.** Tested with RetroBat, LEDBlinky and an I-PAC Ultimate I/O. Any number of players (up to 4), buttons per player (up to 12) and menu buttons.

## Get the app

1. Open the **Actions** tab on GitHub, open the latest green `build` run, and download **BatLedColours-win-x64** from Artifacts. (Or download `BatLedColours.exe` from Releases once a release exists.)
2. Unzip it and double-click `BatLedColours.exe`. It is one self-contained file.
3. Windows will probably show a blue **"Windows protected your PC"** screen, because the app isn't code-signed. Click **More info**, then **Run anyway**. The [BatLedBlinky README](https://github.com/glassbox-sco/BatLedBlinky#why-windows-smartscreen-warns-about-this-app) explains why.

## Use it

1. **Setup:** pick your LEDBlinky folder and your RetroBat folder (or press *Find it*). If BatLedBlinky is installed the app borrows its folders on first run.
   - **Your cabinet** is read from LEDBlinky's wiring file, `LEDBlinkyInputMap.xml` (written by LEDBlinky's configuration wizard): players, buttons, Start, Coin and menu buttons. If you don't have that file, or want it drawn differently, tick *Set my cabinet up by hand* and choose the number of players, then each player's buttons, Start and Coin, and the names of your menu buttons.
   - A button that LEDBlinky's wiring lists without input codes is still drawn (with an amber dashed ring), but LEDBlinky can't light it in games until it gets its key in LEDBlinky's configuration wizard. The Setup tab says which.
   - **Create missing default layouts** gives every system that hasn't got one a default with all your buttons and starter colours, so you never need LEDBlinky's Controls Editor.
2. **Games:** pick a system from the dropdown at the top. Its games come from your RetroBat roms folder, with names from `gamelist.xml`.
3. Pick a game, several games (Ctrl or Shift click, or *Select all*), or **Default for all games**.
4. Pick a colour, then click buttons on the picture of your control panel to paint them: menu buttons in a strip along the top, then one area per player. Right-click a button to mark it as not used in that game.
5. Press **Save to LEDBlinky**.

**Wiring** (replaces LEDBlinky's configuration wizard for day-to-day changes): every LED port of your controller, which button it lights (its label, like `P1B1`), its colour channel (R, G, B) and its input code. Press *Press...* on a row and then the button on your cabinet, and its key becomes the input code, for all three ports of that button at once. *Light selected ports* lights them on the real cabinet (through LEDBlinky), so you can see which LED each port is; select ports and type a label to name a new button. The app points out buttons without input codes and keys used twice, then saves `LEDBlinkyInputMap.xml` with a backup. (Setting up a brand-new LED controller still needs LEDBlinky's wizard once.)

**Animations** (replaces the animation choices in LEDBlinky's configuration): pick the animation LEDBlinky plays when your front end starts, while you browse, when a game is selected, during the screen saver, when the front end quits, when a game starts, while playing and when paused. Each animation previews on the picture of your own control panel, using your wiring, and *Play on the cabinet* has LEDBlinky play it on the real buttons. The list is LEDBlinky's `lwa` folder. The same tab sets what happens while you browse: whether each game's buttons light as you move through the list, how long LEDBlinky waits after you stop scrolling (set 0 for no lag behind the menu), and how long they stay lit. Choices are saved to LEDBlinky's `Settings.ini` (only those lines change, with a backup first).

*Show on the cabinet* lights the real buttons as painted, before you save; *Test as LEDBlinky will* asks LEDBlinky to light the saved game exactly as it will when the game starts.

Shortcuts: *Paint all player buttons*, *Copy Player 1 to the other players*, *Copy layout* / *Paste layout* between games, and *Go back to the default*.

The **Colours** tab lists the colours in LEDBlinky's `Color-RGB.ini` and lets you add your own (0 to 48 for each of red, green and blue).

## Where the colours go

- Everything is saved to `LEDBlinkyControls.xml` in your LEDBlinky folder: the same file LEDBlinky's own **Controls Editor** uses. Each game gets a control group under the emulator name BatLedBlinky sends for its system.
- A game without its own colours uses its system's **default** layout. MAME games also fall back to LEDBlinky's `Colors.ini` (original cabinet colours), which the app shows but never changes.
- Every button carries **input codes**, which tell LEDBlinky which LED it is. They differ from cabinet to cabinet, so the app never guesses them: it takes them only from your own LEDBlinky files (the same button elsewhere in that emulator, then your wiring file), and never from another emulator. A button with none is left out of new defaults, because LEDBlinky couldn't light it. A new game's colours start as a copy of its system's default, codes and all. MAME needs none: LEDBlinky reads MAME's own settings.
- A game with no colours of its own uses its system's default, then LEDBlinky's all-emulators default (the `OTHER` entry, shown as *All other emulators*).
- Start and Coin are saved as `START1` and `COIN1` (and so on), the names LEDBlinky uses.
- MAME-family systems (`fbneo`, `neogeo`, `cps1/2/3` and so on) are saved under **MAME**, because LEDBlinky treats any emulator whose name contains "MAME" as MAME. You can turn this off on the Setup tab.
- Only colours are changed. Input codes, spoken names, front-end settings and everything else in the file stay as they were.

## Updates

When it starts, the app asks GitHub whether a newer release exists (it only reads the public release page; nothing is downloaded or installed by itself). If there is one, an *Update* button appears in the top right: it shows what's new and opens the download page, or lets you skip that version. You can check by hand, or turn the start-up check off, on the About tab.

## Safety

- Before every save the old `LEDBlinkyControls.xml` is copied to `%AppData%\BatLedColours\backups` (the newest 20 are kept). *Open backups folder* is on the Setup tab.
- The new file is checked by reading it back, then written to a temporary file that replaces the real one, so a failed save can't leave LEDBlinky with half a file.
- Close LEDBlinky's Controls Editor while you use this app, or the two may save over each other.
- If the app crashes it saves `crash.log` in `%AppData%\BatLedColours`.

## Building it yourself

```
dotnet publish BatLedColours/BatLedColours.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o out
dotnet run --project BatLedColours.SelfTest
```

Version 0.2.0 (beta). Made in 2026 by Calum Roberts and Claude (Anthropic) (see [CONTRIBUTORS](CONTRIBUTORS.md)). The version and author live in `Directory.Build.props`. To release, push a tag such as `v0.2.0` and the workflow attaches `BatLedColours.exe` to a GitHub release.

Layout: `BatLedColours` is the window, `BatLedColours.Core` is the logic (reading and saving LEDBlinky's files, finding games), `BatLedColours.SelfTest` checks it, `assets` holds the icon, `docs` is the website.

BatLedColours is an independent project. It is not made by, affiliated with or endorsed by LEDBlinky, RetroBat or Ultimarc.
