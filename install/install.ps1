# Install or update Jourfin for the current user on Windows. Kept in step with Jourfold's install.ps1.
#
#   irm https://github.com/travelrepo-org/jourfin/releases/latest/download/install.ps1 | iex
#
# With options:
#   & ([scriptblock]::Create((irm https://github.com/travelrepo-org/jourfin/releases/latest/download/install.ps1))) -Version v0.2.0
#   & ([scriptblock]::Create((irm https://github.com/travelrepo-org/jourfin/releases/latest/download/install.ps1))) -Uninstall
#
# Environment variables JOURFIN_REPO, JOURFIN_VERSION, JOURFIN_DOWNLOAD_BASE and JOURFIN_ARCH work as well,
# which is convenient with `irm ... | iex`. No administrator rights are needed. The installer adds the Start menu
# entry, the .jourfin file type, jourfin:// links and the `jourfin` command on the user's PATH.
param(
    [string]$Version = $(if ($env:JOURFIN_VERSION) { $env:JOURFIN_VERSION } else { 'latest' }),
    [string]$Repo = $env:JOURFIN_REPO,
    [string]$DownloadBase = $env:JOURFIN_DOWNLOAD_BASE,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# Release builds replace this marker with the repository that published them.
$DefaultRepo = '@JOURFIN_REPOSITORY@'
# The AppId of eng/windows.iss; Inno Setup appends _is1.
$UninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{6B2E1C3D-58A4-4F7B-9D0E-2C7A1F4E8B90}_is1'

function Fail([string]$Message) {
    Write-Host "Jourfin installer: $Message" -ForegroundColor Red
    throw $Message
}

# x64 or arm64. The system environment in the registry names the native processor even when this PowerShell
# runs under x64 emulation on an ARM64 PC. JOURFIN_ARCH=x64 or arm64 overrides the detection.
function Get-Architecture {
    if ($env:JOURFIN_ARCH -in 'x64', 'arm64') { return $env:JOURFIN_ARCH }
    $names = @($env:PROCESSOR_ARCHITECTURE, $env:PROCESSOR_ARCHITEW6432)
    $names += (Get-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment' -Name PROCESSOR_ARCHITECTURE -ErrorAction SilentlyContinue).PROCESSOR_ARCHITECTURE
    if ($names -contains 'ARM64') { return 'arm64' }
    return 'x64'
}

# "0.2.0-rc.1" compares as 0.2.0; anything unreadable as 0.0.
function Get-NumericVersion([string]$Text) {
    $parsed = $null
    if ([version]::TryParse(($Text -replace '[-+].*$', ''), [ref]$parsed)) { return $parsed }
    return [version]'0.0'
}

function Install-Jourfin {
    if ($Uninstall) { Uninstall-Jourfin; return }

    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { Fail 'this installer is for Windows. On Linux and macOS use install.sh.' }
    if (-not [Environment]::Is64BitOperatingSystem) { Fail 'Jourfin builds are available for 64-bit Windows only.' }
    $Setup = "jourfin-setup-win-$(Get-Architecture).exe"
    if ([Environment]::OSVersion.Version.Major -lt 10) { Fail 'Jourfin needs Windows 10 or Windows 11.' }
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

    if ($DownloadBase) {
        $base = $DownloadBase.TrimEnd('/')
    }
    else {
        $name = if ($Repo) { $Repo } else { $DefaultRepo }
        if ($name.StartsWith('@') -or -not $name) {
            Fail 'this copy of the installer does not name a repository. Use the install.ps1 attached to a Jourfin release, or set JOURFIN_REPO=owner/name.'
        }
        if ($name -notmatch '^[^/\s]+/[^/\s]+$') { Fail "JOURFIN_REPO must look like owner/name, not '$name'." }
        $base = if ($Version -eq 'latest') { "https://github.com/$name/releases/latest/download" } else { "https://github.com/$name/releases/download/$Version" }
    }

    $temp = Join-Path ([IO.Path]::GetTempPath()) ('jourfin-install-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $temp | Out-Null
    try {
        Write-Host "Downloading Jourfin ($Version)..."
        $installer = Join-Path $temp $Setup
        $sums = Join-Path $temp 'SHA256SUMS'
        Invoke-WebRequest -UseBasicParsing -Uri "$base/$Setup" -OutFile $installer
        Invoke-WebRequest -UseBasicParsing -Uri "$base/SHA256SUMS" -OutFile $sums

        Write-Host 'Verifying the download...'
        $line = Get-Content $sums | Where-Object { $_ -match "^\s*([0-9a-fA-F]{64})\s+\*?$([regex]::Escape($Setup))\s*$" } | Select-Object -First 1
        if (-not $line) { Fail "SHA256SUMS does not list $Setup." }
        $expected = ($line -split '\s+')[0].ToLowerInvariant()
        $actual = (Get-FileHash -Algorithm SHA256 -Path $installer).Hash.ToLowerInvariant()
        if ($expected -ne $actual) { Fail 'checksum mismatch. The download is incomplete or was altered; nothing was installed.' }

        # The setup records its version in the uninstall entry (DisplayVersion), before and after.
        $old = (Get-ItemProperty -Path $UninstallKey -ErrorAction SilentlyContinue).DisplayVersion
        if ($old) { Write-Host "Installing over Jourfin $old..." } else { Write-Host 'Installing...' }
        $process = Start-Process -FilePath $installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CLOSEAPPLICATIONS' -Wait -PassThru
        if ($process.ExitCode -ne 0) { Fail "the installer exited with code $($process.ExitCode)." }

        $entry = Get-ItemProperty -Path $UninstallKey -ErrorAction SilentlyContinue
        $new = $entry.DisplayVersion
        $location = $entry.InstallLocation
        $summary = if (-not $new) { 'Jourfin is installed.' }
        elseif (-not $old) { "Jourfin $new is installed." }
        elseif ($old -eq $new) { "Jourfin $new was reinstalled." }
        elseif ((Get-NumericVersion $new) -ge (Get-NumericVersion $old)) { "Jourfin was updated from $old to $new." }
        else { "Jourfin $old was replaced with $new." }
        Write-Host ''
        Write-Host "$summary Start it from the Start menu." -ForegroundColor Green
        if ($location) { Write-Host "Location: $location" }
        Write-Host "The 'jourfin' command works in new terminal windows."
    }
    finally {
        Remove-Item -Recurse -Force -Path $temp -ErrorAction SilentlyContinue
    }
}

function Uninstall-Jourfin {
    $entry = Get-ItemProperty -Path $UninstallKey -ErrorAction SilentlyContinue
    if (-not $entry) { Write-Host 'Jourfin is not installed for this user.'; return }
    $uninstaller = ($entry.UninstallString -replace '^"|"$', '')
    if (-not (Test-Path $uninstaller)) { Fail "the uninstaller was not found at $uninstaller." }
    $process = Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
    if ($process.ExitCode -ne 0) { Fail "the uninstaller exited with code $($process.ExitCode)." }
    Write-Host 'Jourfin was removed. Your projects and settings were not touched.'
}

Install-Jourfin
