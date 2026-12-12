# Windows PowerShell 5.1; local Steam detection and per-user path cache.
# No networking, elevation, or permanent execution-policy changes.
param([switch]$Remember)

$ErrorActionPreference = 'Stop'
$cacheDir = Join-Path $env:LOCALAPPDATA 'GK2.SmartStock'
$cache = Join-Path $cacheDir 'game-path.txt'

function Test-GameFolder([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        return (Test-Path -LiteralPath (Join-Path $Path 'GraveyardKeeper2.exe') -PathType Leaf) -and
               (Test-Path -LiteralPath (Join-Path $Path 'GraveyardKeeper2_Data\Managed\Assembly-CSharp.dll') -PathType Leaf)
    } catch { return $false }
}

function Normalize-GamePath([string]$Path) {
    return (Get-Item -LiteralPath $Path -ErrorAction Stop).FullName.TrimEnd('\')
}

function Save-GamePath([string]$Path) {
    try {
        if (-not (Test-GameFolder $Path)) { return }
        New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null
        [System.IO.File]::WriteAllText($cache, (Normalize-GamePath $Path), [System.Text.Encoding]::UTF8)
        Write-Host "Zapamietano folder gry."
    } catch {
        Write-Warning ("Nie mozna zapamietac folderu: " + $_.Exception.Message)
    }
}

# The normal CMD calls this only after checking the actual game and BepInEx.
# Read the existing environment variable, not interpolated PowerShell code.
if ($Remember) {
    Save-GamePath $env:GAME
    exit 0
}

function Find-SteamGames {
    $roots = New-Object 'System.Collections.Generic.List[string]'
    $libs = New-Object 'System.Collections.Generic.List[string]'
    $found = New-Object 'System.Collections.Generic.List[string]'

    foreach ($key in @('HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam')) {
        $reg = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
        if ($null -eq $reg) { continue }
        foreach ($name in @('SteamPath', 'InstallPath')) {
            $value = $reg.$name
            if ($value) {
                $path = ([string]$value).Replace('/', '\')
                if (-not $roots.Contains($path)) { $roots.Add($path) }
            }
        }
    }
    foreach ($pf in @([Environment]::GetEnvironmentVariable('ProgramFiles(x86)'), $env:ProgramFiles)) {
        if ($pf) {
            $path = Join-Path $pf 'Steam'
            if (-not $roots.Contains($path)) { $roots.Add($path) }
        }
    }
    foreach ($root in $roots) {
        if (-not $libs.Contains($root)) { $libs.Add($root) }
        $vdf = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (-not (Test-Path -LiteralPath $vdf -PathType Leaf)) { continue }
        try {
            $data = Get-Content -LiteralPath $vdf -Raw -Encoding UTF8
            # Current Steam VDF: "path" "D:\\SteamLibrary".
            foreach ($m in [regex]::Matches($data, '(?im)^\s*"path"\s+"([^"]+)"')) {
                $path = $m.Groups[1].Value.Replace('\\', '\').Replace('/', '\')
                if ($path -and -not $libs.Contains($path)) { $libs.Add($path) }
            }
        } catch { Write-Verbose $_.Exception.Message }
    }
    # Search only immediate subfolders of registered Steam libraries.
    # No full-drive scan and no dependency on the exact Steam folder name.
    foreach ($lib in $libs) {
        $common = Join-Path $lib 'steamapps\common'
        if (-not (Test-Path -LiteralPath $common -PathType Container)) { continue }
        foreach ($dir in (Get-ChildItem -LiteralPath $common -Directory -ErrorAction SilentlyContinue)) {
            if (Test-GameFolder $dir.FullName) {
                $path = Normalize-GamePath $dir.FullName
                if ($found -notcontains $path) { $found.Add($path) }
            }
        }
    }
    return $found.ToArray()
}

function Select-GameFolder([string]$InitialFolder) {
    try {
        Add-Type -AssemblyName System.Windows.Forms
        $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
        $dialog.Description = 'Wybierz folder gry Graveyard Keeper 2 (z plikiem GraveyardKeeper2.exe).'
        $dialog.ShowNewFolderButton = $false
        if ($InitialFolder -and (Test-Path -LiteralPath $InitialFolder -PathType Container)) {
            $dialog.SelectedPath = $InitialFolder
        }
        try {
            while ($true) {
                if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) { return $null }
                if (Test-GameFolder $dialog.SelectedPath) { return (Normalize-GamePath $dialog.SelectedPath) }
                [void][System.Windows.Forms.MessageBox]::Show(
                    'Nie znaleziono plikow Graveyard Keeper 2. Wybierz folder gry, nie BepInEx.',
                    'GK2 Smart Stock')
            }
        } finally { $dialog.Dispose() }
    } catch {
        Write-Warning 'Nie mozna otworzyc okna wyboru folderu. Mozesz wkleic sciezke.'
        do {
            $p = Read-Host 'Folder gry (Enter = anuluj)'
            if ([string]::IsNullOrWhiteSpace($p)) { return $null }
            $p = $p.Trim().Trim('"')
            if (Test-GameFolder $p) { return (Normalize-GamePath $p) }
            Write-Host 'Nie znaleziono plikow gry.'
        } while ($true)
    }
}

try {
    $game = $null
    $initial = $null
    if (Test-Path -LiteralPath $cache -PathType Leaf) {
        try {
            $saved = (Get-Content -LiteralPath $cache -Raw -Encoding UTF8).Trim()
            if (Test-GameFolder $saved) { $initial = Normalize-GamePath $saved }
        } catch { Write-Verbose $_.Exception.Message }
    }
    if ($env:GK2_SMARTSTOCK_FORCE_PICK -ne '1') {
        if ($initial) {
            $game = $initial
            Write-Host "Uzywam zapamietanego folderu: $game"
        } else {
            $candidates = @()
            try { $candidates = @(Find-SteamGames) }
            catch { Write-Warning 'Nie udalo sie odczytac bibliotek Steam. Wybierz folder gry.' }
            if ($candidates.Count -eq 1) {
                $game = $candidates[0]
                Write-Host "Wykryto gre Steam: $game"
            } elseif ($candidates.Count -gt 1) {
                $initial = $candidates[0]
                Write-Host 'Wykryto kilka instalacji. Wybierz wlasciwa.'
            }
        }
    }
    if (-not $game) { $game = Select-GameFolder $initial }
    if (-not (Test-GameFolder $game)) {
        Write-Host 'Anulowano instalacje. Nie zmieniono plikow gry.'
        exit 1
    }
    # Persist a valid selection even if a later compile fails.
    Save-GamePath $game
    # Pass a Unicode path in the environment rather than parsing a
    # PowerShell-to-CMD text pipe or interpolating a shell command.
    $env:GK2_SMARTSTOCK_SELECTED_GAME = Normalize-GamePath $game
    Remove-Item Env:GK2_SMARTSTOCK_FORCE_PICK -ErrorAction SilentlyContinue
    $installer = Join-Path $PSScriptRoot 'Zbuduj-i-zainstaluj.cmd'
    & $installer
    exit $LASTEXITCODE
} catch {
    Write-Host ('BLAD wyboru folderu: ' + $_.Exception.Message)
    [void](Read-Host 'Nacisnij Enter')
    exit 1
}
