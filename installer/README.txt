Disk Space Radar 1.0 - see what fills your drives, and free space safely
========================================================================

OPTION 1 - Install (recommended)
  Double-click DiskRadar-Setup.exe and click Next.
  - No administrator password needed. It installs only for you, in
    %LocalAppData%\Programs\DiskRadar
  - Adds a Start menu entry, a desktop shortcut, and (optional)
    "Scan with Disk Space Radar" when you right-click a folder or drive.
  - Uninstall any time from Settings > Apps > Installed apps > Disk Space Radar.
  - Needs Windows 10 or 11 (64-bit); .NET Framework 4.7.2+ is already part of Windows.

OPTION 2 - Run from the pendrive (no install)
  Open the "Portable" folder and double-click DiskRadar.exe.

If Windows shows "Windows protected your PC" (SmartScreen):
  click "More info" > "Run anyway". This appears because the program is new
  and not code-signed. It does not mean a virus was found.

HOW TO USE
  Click a drive card to scan it (green = healthy, amber = under 20% free,
  red = under 10% free). "Scan a folder..." scans just one folder.

  Folders         biggest first. Double-click to look inside, Backspace = up.
  Largest files   the 300 biggest files on the drive.
  File types      space used by videos, photos, installers, caches and more.
  Insta360        your .insv / .insp footage and .lrv preview files.

  Right-click any item: Open in File Explorer, Copy path, Send to Recycle Bin.

SAFETY
  - Nothing is changed unless you click a button and confirm.
  - Removing only ever sends to the Recycle Bin, never deletes permanently.
    The space comes back once you empty the Recycle Bin.
  - Windows' own files (Windows folder, pagefile.sys and similar) are refused.
  - "Move raw footage to another drive" copies each file, checks the copy is
    complete, and only then removes the original. Folder names and dates are
    kept. Pressing Stop never loses a file. Keep both drives connected.

PRIVACY
  Everything stays on this computer. Disk Space Radar never uploads anything
  and stores no data of its own.
