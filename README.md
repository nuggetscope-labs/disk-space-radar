# Disk Space Radar

**See what fills your drives, and free space safely.** A small, fast disk-space analyser for Windows 10 and 11.

![Folders view](docs/screenshots/folders.png)

- **Fast:** reads the disk with the Windows API directly. A full 200 GB system drive (570,000 files) takes under a minute, and a media drive takes about a second.
- **Safe:** it only ever sends things to the Recycle Bin, never deletes permanently, always asks first, and refuses to touch Windows' own files.
- **Light:** a single 120 KB program. No admin rights, no background service, no telemetry, nothing uploaded.

## Features

| | |
|---|---|
| **Drive overview** | Every drive with a green / amber / red bar (under 20% free is amber, under 10% red). Click a drive to scan it. |
| **Folders** | Biggest first, with share bars. Double-click to look inside, Backspace to go back up. |
| **Largest files** | The 300 biggest files on the drive: usually old installers, disk images and videos. |
| **File types** | How much space goes to videos, photos, archives, installers, caches, code and more. |
| **Insta360 footage** | Finds raw 360° footage (`.insv`, `.insp`) and preview copies (`.lrv`). Move the raw footage to another drive in one click, or send the previews to the Recycle Bin. |
| **Right-click menu** | Open in File Explorer, copy the path, or send to the Recycle Bin. The installer can also add "Scan with Disk Space Radar" when you right-click a folder or drive in File Explorer. |

| Largest files | File types | Insta360 |
|---|---|---|
| ![Largest files](docs/screenshots/largest-files.png) | ![File types](docs/screenshots/file-types.png) | ![Insta360](docs/screenshots/insta360.png) |

## Install

1. Download `DiskRadar-Setup.exe` from the [Releases](../../releases) page.
2. Run it. It installs just for you in `%LocalAppData%\Programs\DiskRadar`, so no administrator password is needed.
3. Uninstall any time from **Settings > Apps > Installed apps**.

Or download `DiskRadar.exe` alone and run it without installing.

> **"Windows protected your PC"?** Click **More info**, then **Run anyway**. Windows shows this for new programs that are not code-signed; it does not mean anything harmful was found.

Needs Windows 10 or 11 (64-bit) with .NET Framework 4.7.2 or later, which Windows already includes.

## How the safety rules work

- **Recycle Bin only.** Removing files uses the Windows Recycle Bin, so everything can be restored. The space comes back once you empty the bin.
- **Windows is off limits.** The Windows folder, `pagefile.sys`, `hiberfil.sys`, `System Volume Information` and similar are refused. Program Files and AppData get a warning first.
- **Moving footage never loses a file.** Each file is copied to a `.partial` file, checked to be complete, renamed, and only then is the original removed. Folder names and dates are kept, files that already exist at the destination are left alone, and pressing Stop cleans up the half-copied file. Moving to the same drive is blocked, since it would free nothing.
- **Links are not followed.** Junctions and symbolic links are skipped so nothing is counted twice, and OneDrive or Google Drive "online-only" files are not counted as using space.

## Build from source

No Visual Studio needed: the C# compiler that ships with Windows is enough.

```powershell
.\build.ps1 -AppOnly   # build\app\DiskRadar.exe
.\build.ps1            # also dist\DiskRadar-Setup.exe (needs Inno Setup 6: winget install JRSoftware.InnoSetup)
```

Engine tests (scanning accuracy, safety rules, and the footage mover including Stop halfway through):

```powershell
$net = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
& "$net\csc.exe" /nologo /platform:x64 /win32manifest:src\app.manifest /out:build\EngineTest.exe `
    /reference:build\app\DiskRadar.exe /reference:"$net\System.Core.dll" test\EngineTest.cs
Copy-Item build\app\DiskRadar.exe build\
.\build\EngineTest.exe <empty-test-folder> <test-folder-on-another-drive>
```

The test creates and deletes its own files in the two folders you give it.

## Project layout

```
src/          the app (C# 5, WPF built in code, no XAML files)
  Scanner.cs       fast folder walk with FindFirstFileExW, sizes, categories, top files
  MainWindow.cs    the window and its views
  Safety.cs        Recycle Bin and the blocked-path rules
  FootageMover.cs  copy, verify, then remove
installer/    Inno Setup script and README for the installer
test/         engine tests and an off-screen screenshot tool
```

## License

[MIT](LICENSE)
