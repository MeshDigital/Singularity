# Installs an earlier Singularity release, gives it settings and a library, installs a new one over it and checks that both
# are still there and the app starts; then starts it once more as on a new PC. It deletes Singularity's data for the
# current Windows user, so it only runs on a build machine (CI is set).
param(
    [Parameter(Mandatory)][string]$OldInstaller,
    [Parameter(Mandatory)][string]$NewInstaller,
    [Parameter(Mandatory)][string]$Version,
    [string]$Screenshots = "screenshots"
)
$ErrorActionPreference = "Stop"
if (-not $env:CI) { throw "This deletes Singularity's settings and library: it only runs on a build machine." }

$exe = "$env:LOCALAPPDATA\Programs\Singularity\Singularity.exe"
$roaming = "$env:APPDATA\Singularity"
$local = "$env:LOCALAPPDATA\Singularity"
$db = "$roaming\library.db"
$config = "$roaming\config.ini"
New-Item -ItemType Directory -Force $Screenshots | Out-Null
$Screenshots = (Resolve-Path $Screenshots).Path

function Install([string]$setup) {
    $p = Start-Process (Resolve-Path $setup).Path "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=`"`"" -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw "$setup ended with $($p.ExitCode)" }
}

function Run([string]$name, [int]$seconds, [string]$expect = "", [switch]$online) {
    $p = if ($online) { Start-Process $exe -PassThru } else { Start-Process $exe "--offline" -PassThru }
    Start-Sleep $seconds
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $size = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $picture = [System.Drawing.Bitmap]::new($size.Width, $size.Height)
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen($size.Location, [System.Drawing.Point]::Empty, $size.Size)
    $picture.Save("$Screenshots\$name.png")
    $p.Refresh()
    if ($p.HasExited) {
        Get-ChildItem "$local\logs" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1 | Get-Content -Tail 60
        throw "$name`: Singularity stopped by itself with $($p.ExitCode)"
    }
    if (-not $p.MainWindowHandle) { throw "$name`: no window" }
    # What the window says, so the log alone shows which screen came up.
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $texts = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) |
        ForEach-Object { $_.Current.Name } | Where-Object { $_ } | Select-Object -Unique
    Write-Host "On screen, $name`: $($p.MainWindowTitle) | $($texts -join ' | ')"
    if ($expect -and -not ($texts -match [regex]::Escape($expect))) { throw "$name`: '$expect' isn't on screen" }
    Stop-Process $p -Force
    $p.WaitForExit()
}

function Database([string]$code) {
    $file = New-TemporaryFile
    Set-Content $file $code
    python $file $db
    if ($LASTEXITCODE -ne 0) { throw "The library check failed" }
}

Install $OldInstaller
Run "1-old" 40
if (-not (Test-Path $db)) { throw "The old version made no library" }
Database @'
import sqlite3, sys
db = sqlite3.connect(sys.argv[1])
row = {}
for _, name, kind, notnull, default, key in db.execute("PRAGMA table_info(LibraryEntries)"):
    if name in ("Artist", "Title", "UniqueHash", "FilePath"): row[name] = "Upgrade test " + name
    elif notnull and default is None: row[name] = 1 if any(k in kind.upper() for k in ("INT", "REAL")) else "2026-01-01 00:00:00" if "At" in name else "1" if key else ""
db.execute(f"INSERT INTO LibraryEntries ({','.join(row)}) VALUES ({','.join('?' * len(row))})", list(row.values()))
db.commit()
print("Added", row)
'@
$settings = if (Test-Path $config) { Get-Content $config } else { @() }
$settings = @($settings | Where-Object { $_ -notmatch '^Player1Name\s*=' })
$at = [array]::IndexOf($settings, "[Karaoke]")
if ($at -lt 0) { $settings += "[Karaoke]", "Player1Name = Upgrade Tester" }
else { $settings = $settings[0..$at] + "Player1Name = Upgrade Tester" + $settings[($at + 1)..($settings.Count)] }
Set-Content $config $settings

Install $NewInstaller
$installed = (Get-Item $exe).VersionInfo.ProductVersion
if (-not $installed.StartsWith($Version)) { throw "Installed $installed, not $Version" }
if (-not (Test-Path "$(Split-Path $exe)\inference\pyproject.toml")) { throw "The AI part's setup files are missing" }
Run "2-updated" 60
if (-not (Select-String -Path $config -Pattern '^Player1Name = Upgrade Tester$' -Quiet)) { throw "The settings were lost" }
Database @'
import sqlite3, sys
db = sqlite3.connect(sys.argv[1])
assert db.execute("PRAGMA integrity_check").fetchone()[0] == "ok", "damaged"
found = db.execute("SELECT Artist, Title FROM LibraryEntries WHERE UniqueHash = 'Upgrade test UniqueHash'").fetchall()
assert found == [("Upgrade test Artist", "Upgrade test Title")], found
print("The library is intact")
'@

Remove-Item $roaming, $local -Recurse -Force -ErrorAction SilentlyContinue
# Not offline: that leaves the first-start setup out.
Run "3-new-pc" 60 -online -expect "Get ready to sing"
if (-not (Test-Path $db)) { throw "No library was made on a new PC" }
Write-Host "Updating and starting fresh both work: $installed"
