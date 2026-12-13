# Builds DiskRadar.exe (with the C# compiler that ships with Windows), the installer and the pendrive package.
#   .\build.ps1            -> app + dist\DiskRadar-Setup.exe + ..\DiskRadar_Pendrive
#   .\build.ps1 -AppOnly   -> just build\app\DiskRadar.exe
param([switch]$AppOnly)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$Root   = $PSScriptRoot
$Net    = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$Csc    = Join-Path $Net 'csc.exe'
$Wpf    = Join-Path $Net 'WPF'
$OutDir = Join-Path $Root 'build\app'
$Exe    = Join-Path $OutDir 'DiskRadar.exe'
$Icon   = Join-Path $Root 'src\DiskRadar.ico'

New-Item -ItemType Directory -Force $OutDir | Out-Null
if (-not (Test-Path $Icon)) { & (Join-Path $Root 'make-icon.ps1') -OutPath $Icon }

$Sources = Get-ChildItem (Join-Path $Root 'src\*.cs') | ForEach-Object { $_.FullName }
$Refs = @(
    "$Wpf\PresentationFramework.dll", "$Wpf\PresentationCore.dll", "$Wpf\WindowsBase.dll",
    "$Wpf\UIAutomationClient.dll", "$Wpf\UIAutomationTypes.dll",
    "$Net\System.Xaml.dll", "$Net\System.Windows.Forms.dll", "$Net\System.Core.dll",
    "$Net\Microsoft.VisualBasic.dll", "$Net\System.Drawing.dll", "$Net\System.Management.dll", "$Net\System.dll"
)
$cscArgs = @('/nologo', '/target:winexe', '/optimize+', '/platform:x64', '/warn:3',
             "/win32icon:$Icon", "/resource:$Icon,DiskRadar.ico", "/win32manifest:$(Join-Path $Root 'src\app.manifest')", "/out:$Exe")
foreach ($r in $Refs) { $cscArgs += "/reference:$r" }
$cscArgs += $Sources

Write-Host 'Compiling DiskRadar.exe...' -ForegroundColor Cyan
& $Csc @cscArgs | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with code $LASTEXITCODE" }
Write-Host "Built $Exe" -ForegroundColor Green
if ($AppOnly) { return }

# Installer (Inno Setup)
$DistDir = Join-Path $Root 'dist'
New-Item -ItemType Directory -Force $DistDir | Out-Null
$Iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $Iscc) { throw 'Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup' }
Write-Host 'Building installer...' -ForegroundColor Cyan
& $Iscc /Q (Join-Path $Root 'installer\DiskRadar.iss')
if ($LASTEXITCODE -ne 0) { throw "Installer build failed with code $LASTEXITCODE" }
$SetupExe = Join-Path $DistDir 'DiskRadar-Setup.exe'
Write-Host ("Installer ready: {0} ({1:N1} MB)" -f $SetupExe, ((Get-Item $SetupExe).Length / 1MB)) -ForegroundColor Green

# Pendrive package: installer + portable exe + README
$Pendrive = Join-Path (Split-Path $Root -Parent) 'DiskRadar_Pendrive'
$Portable = Join-Path $Pendrive 'Portable'
New-Item -ItemType Directory -Path $Portable -Force | Out-Null
Get-ChildItem $Portable -File | Remove-Item -Force
Copy-Item $Exe $Portable -Force
Copy-Item $SetupExe $Pendrive -Force
Copy-Item (Join-Path $Root 'installer\README.txt') (Join-Path $Pendrive 'README.txt') -Force
Write-Host "Pendrive package updated: $Pendrive" -ForegroundColor Green
