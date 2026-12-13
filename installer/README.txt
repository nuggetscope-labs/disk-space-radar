Disk Space Radar 2.1 - see what fills your drives, and free space safely
Made by NuggetScope - https://github.com/nuggetscope-labs/disk-space-radar
========================================================================

OPTION 1 - Install (recommended)
  Double-click DiskRadar-Setup.exe and click Next.
  - No administrator password needed. It installs only for you, in
    %LocalAppData%\Programs\DiskRadar
  - Adds a Start menu entry, a desktop shortcut, the taskbar widget, and
    (optional) "Scan with Disk Space Radar" when you right-click a folder or drive.
  - Uninstall any time from Settings > Apps > Installed apps > Disk Space Radar.
  - Needs Windows 10 or 11 (64-bit); .NET Framework 4.7.2+ is already part of Windows.

OPTION 2 - Run from the pendrive (no install)
  Open the "Portable" folder and double-click DiskRadar.exe.

If Windows shows "Windows protected your PC" (SmartScreen):
  click "More info" > "Run anyway". This appears because the program is new
  and not code-signed. It does not mean a virus was found.

HOW TO USE
  Click a drive in the sidebar to scan it (amber = under 20% free,
  red = under 10% free). "Scan a folder..." scans just one folder.

  Folders         biggest first. Double-click to look inside, Backspace = up.
  Largest files   the 300 biggest files on the drive.
  File types      space used by videos, photos, installers, caches and more.
                  Click a type to see its biggest files.

  Select files (Ctrl or Shift for several) to move them to another drive
  or send them to the Recycle Bin. Right-click any item for more.

  CLEAN UP (sidebar)
  Temporary files  what apps left in your temp folder; clean it in one click.
  Recycle Bin      how much it holds; open it or empty it.
  Old downloads    files in Downloads older than six months.

  ORGANISE (sidebar)
  Auto-sort Downloads  moves downloads older than a week (you choose) into
                  folders by type: Videos, Images, Audio, Programs, Compressed,
                  Scripts & Misc, Other; documents go to Documents\Downloads-Docs.
                  Preview first, Sort now or once a day, Undo last sort.
                  Nothing is deleted or replaced. Daily sorting is off until
                  you turn it on.

  The taskbar widget shows RAM, processor, temperature and download speed.
  Its border is two "nuggets": right = C: (Windows), left = your other
  internal drives. Each fills from the gap at the top (empty) to the dot at
  the bottom (full). Hovering shows nothing; click it for details, and
  right-click the tray icon for settings.

SAFETY
  - Nothing is changed unless you click a button and confirm.
  - Your files only ever go to the Recycle Bin. The only permanent deletes are
    cleaning temporary files and emptying the Recycle Bin, and both ask first.
    Temp files changed in the last 24 hours or still in use are kept.
  - Windows' own files (Windows folder, pagefile.sys and similar) are refused.
  - "Move to another drive" copies each file, checks the copy is complete, and
    only then removes the original. Folder names and dates are kept. Pressing
    Stop never loses a file. Keep both drives connected.

PRIVACY
  Everything stays on this computer. The only thing Disk Space Radar sends is a
  weekly question to GitHub, "what is the latest version number?", which you
  can turn off in Settings. Nothing about you or this PC is sent.
