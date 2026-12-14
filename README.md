# Disk Space Radar

**See what fills your drives, and free space safely.** A small, fast disk-space analyser for Windows 10 and 11, with a live system monitor that sits in your taskbar.

![Folders view](docs/screenshots/folders.png)

![Taskbar widget](docs/screenshots/widget.png)

- **Fast:** reads the disk with the Windows API directly. A full 200 GB system drive (570,000 files) takes under a minute, and a media drive takes about a second.
- **Safe:** your files only ever go to the Recycle Bin, it always asks first, and it refuses to touch Windows' own files. The only permanent deletes are the ones you ask for by name: cleaning temporary files and emptying the Recycle Bin.
- **Light:** a single small program. No admin rights, no telemetry, nothing uploaded.
- **Windows 11 look:** Mica background, follows your light or dark mode.

More free Windows tools: [nuggetscope-labs.github.io](https://nuggetscope-labs.github.io)

## New in 2.1.1

- **Starts reliably with Windows:** on some PCs the app could miss its start at sign-in when the taskbar was not ready yet. It now waits for the taskbar (up to two minutes), tries again if starting fails, and writes a small `startup.log` in `%AppData%\DiskSpaceRadar` to help with any problem.

## New in 2.1

- **Auto-sort Downloads:** keeps your Downloads folder tidy. New downloads stay where they are for a week (you can choose 1 to 30 days), then move into folders by type: Videos, Images, Audio, Programs, Compressed, Scripts & Misc and Other, with documents going to `Documents\Downloads-Docs`. See exactly what will move before you click **Sort now**, or turn on daily sorting. Nothing is deleted or replaced (a name that is taken becomes `name (2)`), downloads still in progress and files in use are left alone, and **Undo last sort** puts everything back. Daily sorting is off until you turn it on.
- **Quieter widget:** hovering over the widget no longer pops up a tooltip. Click it for the details panel, which now says which drive is the right or left nugget.

![Auto-sort Downloads](docs/screenshots/auto-sort.png)

## New in 2.0

- **Taskbar widget:** RAM, processor, real temperature and download speed, right inside the taskbar next to the tray icons. Or float it on the desktop, or hide it. When app icons fill the taskbar, it shrinks to RAM and processor, then floats just above the clock if there is still no room, and moves back once there is.
- **Drive nuggets:** the widget's border is split into two nuggets. The right nugget is the Windows drive (C:), the left nugget is the computer's other internal drives. Each fills from the gap at the top (empty) to the dot at the bottom (full), with a bright tip where it has got to, and turns amber at 80% and red at 90%. External and cloud drives are left out. Click the widget for the details (hovering shows nothing, so it never gets in the way).
- **Details panel:** click the widget for RAM, processor, temperature, network, every drive, the apps using the most RAM, and **Free up RAM**.
- **Clean up:** a sidebar section for temporary files, the Recycle Bin, and downloads older than six months.
- **File types you can open up:** click a type, such as Videos, to list its biggest files, then move them to another drive or send them to the Recycle Bin.
- **Every drive:** internal and external drives in the sidebar, with cloud drives (such as Google Drive) in their own group.
- **Drive-full alert:** a Windows notification when a drive passes the red level, at most once a day per drive.
- **Update check:** once a week it asks GitHub for the latest version number and tells you if there is a newer one. Nothing about you or your PC is sent, and nothing is downloaded unless you click Download. Turn it off in Settings.
- **Tray icon and settings:** choose where the widget sits, the text size, which readings to show, the ring colours and warning levels, and start with Windows. The installer asks for the place and text size too.
- **Redesigned scanner:** drives in a sidebar, a clickable folder path, and light and dark themes.

| Clean up: temporary files | Settings |
|---|---|
| ![Temporary files](docs/screenshots/clean-up.png) | ![Settings](docs/screenshots/settings.png) |

## Features

| | |
|---|---|
| **Drive overview** | Every drive in the sidebar with a usage bar (amber under 20% free, red under 10%): internal and external drives, then cloud drives. Click a drive to scan it. |
| **Folders** | Biggest first, with share bars. Double-click to look inside, Backspace to go back up. |
| **Largest files** | The 300 biggest files on the drive: usually old installers, disk images and videos. |
| **File types** | How much space goes to videos, photos, archives, installers, caches, code and more. Click a type to see its biggest files. |
| **Move to another drive** | Select files (Ctrl or Shift to pick several) and move them to another drive in one go, for example raw camera footage. |
| **Temporary files** | Shows what apps left in your temp folder and cleans it. Anything changed in the last 24 hours or still in use is kept. |
| **Recycle Bin** | Shows how much space the bin holds, opens it so you can look first, and empties it after asking. |
| **Old downloads** | Files in Downloads older than six months, biggest first, ready to recycle or move. |
| **Auto-sort Downloads** | Sorts loose downloads into folders by type, by hand or once a day, with a preview first and an undo afterwards. Works on any downloads folder you choose. |
| **Right-click menu** | Open in File Explorer, copy the path, move to another drive, or send to the Recycle Bin. The installer can also add "Scan with Disk Space Radar" when you right-click a folder or drive in File Explorer. |

| Largest files | File types | A type's biggest files |
|---|---|---|
| ![Largest files](docs/screenshots/largest-files.png) | ![File types](docs/screenshots/file-types.png) | ![Videos](docs/screenshots/type-files.png) |

| Light mode |
|---|
| ![Light mode](docs/screenshots/folders-light.png) |

## Install

1. Download `DiskRadar-Setup.exe` from the [Releases](../../releases) page.
2. Run it. It installs just for you in `%LocalAppData%\Programs\DiskRadar`, so no administrator password is needed.
3. Uninstall any time from **Settings > Apps > Installed apps**.

Or download `DiskRadar.exe` alone and run it without installing.

> **"Windows protected your PC"?** Click **More info**, then **Run anyway**. Windows shows this for new programs that are not code-signed; it does not mean anything harmful was found. Some antivirus programs are also wary of new, unsigned programs that move and delete files. The full source code is here for anyone to check and build.

Needs Windows 10 or 11 (64-bit) with .NET Framework 4.7.2 or later, which Windows already includes.

## How the safety rules work

- **Recycle Bin first.** Removing your files uses the Windows Recycle Bin, so everything can be restored. The space comes back once you empty the bin.
- **Permanent deletes only when you ask.** Cleaning temporary files deletes them for good (nothing needs them), but only inside your temp folder, never through links, and never files changed in the last 24 hours or still open. Emptying the Recycle Bin asks first.
- **Windows is off limits.** The Windows folder, `pagefile.sys`, `hiberfil.sys`, `System Volume Information` and similar are refused. Program Files and AppData get a warning first.
- **Moving files never loses one.** Each file is copied to a `.partial` file, checked to be complete, renamed, and only then is the original removed. Folder names and dates are kept, files that already exist at the destination are left alone, and pressing Stop cleans up the half-copied file. Moving to the same drive is blocked, since it would free nothing.
- **Sorting never replaces or deletes.** Auto-sort moves files within the drive by renaming them (documents going to another drive use the same copy-check-remove steps), gives a taken name a `(2)`, skips anything still downloading or open, writes every move to a log, and can undo the last sort.
- **Links are not followed.** Junctions and symbolic links are skipped so nothing is counted twice, and OneDrive or Google Drive "online-only" files are not counted as using space.

## Build from source

No Visual Studio needed: the C# compiler that ships with Windows is enough.

```powershell
.\build.ps1 -AppOnly   # build\app\DiskRadar.exe
.\build.ps1            # also dist\DiskRadar-Setup.exe (needs Inno Setup 6: winget install JRSoftware.InnoSetup)
```

Engine tests (scanning accuracy, safety rules, the file mover including Stop halfway through, temp clean-up on a fake temp folder, and the update check):

```powershell
$net = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
& "$net\csc.exe" /nologo /platform:x64 /win32manifest:src\app.manifest /out:build\EngineTest.exe `
    /reference:build\app\DiskRadar.exe /reference:"$net\System.Core.dll" test\EngineTest.cs
Copy-Item build\app\DiskRadar.exe build\
.\build\EngineTest.exe <empty-test-folder> <test-folder-on-another-drive>
```

The test creates and deletes its own files in the two folders you give it (and in a `FakeTemp` folder next to the first one). It never touches your real temp folder or Recycle Bin.

## Project layout

```
src/          the app (C# 5, WPF built in code, no XAML files)
  Scanner.cs       fast folder walk with FindFirstFileExW, sizes, categories, top files
  MainWindow.cs    the scanner window, its views and the clean-up pages
  Cleanup.cs       temporary files, Recycle Bin and old downloads
  AutoSort.cs      sorting Downloads into folders by type, with undo
  TrayApp.cs       tray icon, menu, alerts, update check and the single running copy
  WidgetWindow.cs  the taskbar / floating widget
  TaskbarIcons.cs  where the taskbar's app icons are, so the widget never covers them
  DriveRings.cs    the two drive nuggets around the widget
  Metrics.cs       RAM, processor, temperature, network and drive readings
  Updates.cs       the weekly "is there a newer version?" check
  AppInfo.cs       name, version, author and project links
  Theme.cs         Windows 11 styles, light and dark
  Safety.cs        Recycle Bin and the blocked-path rules
  FootageMover.cs  copy, verify, then remove
installer/    Inno Setup script and README for the installer
test/         engine tests and an off-screen screenshot tool
```

## License

[MIT](LICENSE). Made by [NuggetScope](https://github.com/nuggetscope-labs).
