<#
.SYNOPSIS
    Offline safe build for MOSS OCR Studio (WPF + Rust worker), enforcing data/safe-mode.json.
.DESCRIPTION
    Run locally by the user; works with no Internet and no coding agent.
    Safeguards: one operation at a time (PID lock), free RAM >= 3.2 GB, commit headroom,
    project drive free >= 10 GB, bounded step timeouts with process-tree cleanup, .NET -m:1,
    Cargo -j 1 --offline --locked, cache-only NuGet restore (sources cleared during the
    step; a missing package stops the build and is named). Never changes network settings.
    Stages distribution/win-x64-next; distribution/win-x64-repaired is never touched.
    Logs: work/safe-logs/build-<timestamp>.log. Checkpoints appended to CHECKPOINT.md.
#>
param(
    [switch]$Online,
    [switch]$RequireOnnxRuntime,
    [switch]$SkipNoModelsEdition
)
$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
$LogDir = Join-Path $Root 'work\safe-logs'
$Stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$LogFile = Join-Path $LogDir "build-$Stamp.log"
$LockFile = Join-Path $Root 'work\.safe-op.lock'
$script:LogReady = $false
$script:LockOwned = $false

function Write-Log([string]$Text) {
    $line = "[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss'), $Text
    Write-Host $line
    if ($script:LogReady) { [System.IO.File]::AppendAllText($LogFile, "$line
", (New-Object System.Text.UTF8Encoding($false))) }
}
function Add-Checkpoint([string]$Text) {
    $entry = "
## Safe build checkpoint $Stamp
" + $Text + "
"
    [System.IO.File]::AppendAllText((Join-Path $Root 'CHECKPOINT.md'), $entry, (New-Object System.Text.UTF8Encoding($false)))
}
function Stop-Safe([string]$Reason, [int]$Code = 1) {
    Write-Log "STOPPED: $Reason"
    Add-Checkpoint "- STOPPED before completion: $Reason"
    throw $Reason
}
function Enter-Lock {
    if (Test-Path $LockFile) {
        $oldPid = 0
        [int]::TryParse((Get-Content $LockFile -Raw).Trim(), [ref]$oldPid) | Out-Null
        if ($oldPid -gt 0 -and (Get-Process -Id $oldPid -ErrorAction SilentlyContinue)) {
            Stop-Safe "Another safe build/test is already running (PID $oldPid). One operation at a time."
        }
        Write-Log "Removing stale lock from PID $oldPid."
        Remove-Item $LockFile -Force
    }
    [System.IO.File]::WriteAllText($LockFile, [string]$PID, (New-Object System.Text.UTF8Encoding($false)))
    $script:LockOwned = $true
}
function Exit-Lock { if ($script:LockOwned -and (Test-Path $LockFile)) { Remove-Item $LockFile -Force -ErrorAction SilentlyContinue } }

function Test-Gates {
    $os = Get-CimInstance Win32_OperatingSystem
    $freeRamMB = [math]::Round($os.FreePhysicalMemory / 1024)
    $freeVirtMB = [math]::Round($os.FreeVirtualMemory / 1024)
    $totVirtMB = [math]::Round($os.TotalVirtualMemorySize / 1024)
    $driveRoot = [System.IO.Path]::GetPathRoot((Resolve-Path $Root).Path)
    $driveInfo = [System.IO.DriveInfo]::new($driveRoot)
    $diskFreeGB = [math]::Round($driveInfo.AvailableFreeSpace / 1GB, 1)
    Write-Log "Gates: free RAM ${freeRamMB} MB (min 3200) | free commit ${freeVirtMB}/${totVirtMB} MB | $driveRoot free ${diskFreeGB} GB (min 10)"
    if ($freeRamMB -lt 3200) { Stop-Safe "Free RAM ${freeRamMB} MB is below the 3.2 GB Safe Mode minimum." }
    if ($totVirtMB -gt 0 -and $freeVirtMB -lt 0.2 * $totVirtMB) { Stop-Safe "Committed-memory headroom too low (${freeVirtMB}/${totVirtMB} MB free)." }
    if ($diskFreeGB -lt 10) { Stop-Safe "$driveRoot free space ${diskFreeGB} GB is below the 10 GB minimum." }
    return @{ FreeRamMB = $freeRamMB; FreeVirtMB = $freeVirtMB; DiskFreeGB = $diskFreeGB; Drive = $driveRoot }
}

function Ensure-MsvcEnvironment {
    if (Get-Command link.exe -ErrorAction SilentlyContinue) {
        Write-Log "MSVC linker already on PATH: $((Get-Command link.exe).Source)"
        return
    }
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vsPath = $null
    if (Test-Path $vswhere) {
        $vsPath = (& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1)
    }
    if (-not $vsPath) {
        $fallback = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\2022\BuildTools'
        if (Test-Path $fallback) { $vsPath = $fallback }
    }
    if (-not $vsPath) {
        Stop-Safe "Visual Studio Build Tools with C++ x64 tools (link.exe) was not found via vswhere.exe."
    }
    $vcvars = Join-Path $vsPath 'VC\Auxiliary\Build\vcvars64.bat'
    if (-not (Test-Path $vcvars)) {
        Stop-Safe "vcvars64.bat not found at '$vcvars'."
    }
    Write-Log "Loading x64 MSVC developer environment from '$vcvars'..."
    $dump = cmd.exe /d /s /c "`"$vcvars`" >nul 2>&1 && set"
    if ($LASTEXITCODE -ne 0) {
        Stop-Safe "Failed to initialize MSVC environment via '$vcvars' (exit $LASTEXITCODE)."
    }
    foreach ($line in $dump) {
        $eq = $line.IndexOf('=')
        if ($eq -gt 0) {
            $k = $line.Substring(0, $eq)
            $v = $line.Substring($eq + 1)
            [System.Environment]::SetEnvironmentVariable($k, $v, 'Process')
        }
    }
    $linkCmd = Get-Command link.exe -ErrorAction SilentlyContinue
    if (-not $linkCmd) {
        Stop-Safe "MSVC link.exe still not found after loading '$vcvars'."
    }
    Write-Log "MSVC environment loaded: link.exe at $($linkCmd.Source)"
}

function Resolve-CargoHome {
    if ($env:CARGO_HOME -and (Test-Path (Join-Path $env:CARGO_HOME 'registry'))) {
        return $env:CARGO_HOME
    }
    $localCache = Join-Path $Root '.cache\cargo'
    if (Test-Path (Join-Path $localCache 'registry')) {
        return $localCache
    }
    if ($env:USERPROFILE) {
        $userCache = Join-Path $env:USERPROFILE '.cargo'
        if (Test-Path (Join-Path $userCache 'registry')) {
            return $userCache
        }
    }
    return $localCache
}

function Test-Dependencies {
    foreach ($cmd in @('dotnet', 'cargo')) {
        if (-not (Get-Command $cmd -ErrorAction SilentlyContinue)) {
            Stop-Safe "Missing dependency: '$cmd' is not on PATH. Install it and retry."
        }
    }
    $cargoHome = Resolve-CargoHome
    $env:CARGO_HOME = $cargoHome
    $cargoCache = Join-Path $cargoHome 'registry'
    if (-not $Online -and -not (Test-Path $cargoCache)) {
        Stop-Safe "Missing dependency: Cargo registry cache not found (checked explicit CARGO_HOME, '$Root\.cache\cargo', and '$env:USERPROFILE\.cargo'). Run PREPARE_DEPENDENCIES.bat (or pass -Online) to fetch Cargo.lock crates."
    }
    Write-Log ("CARGO_HOME resolved: {0} (mode: {1})" -f $cargoHome, ($(if ($Online) { 'online' } else { 'offline' })))
    $nugetCache = Join-Path $env:USERPROFILE '.nuget\packages'
    if (-not $Online -and -not (Test-Path $nugetCache)) {
        Stop-Safe "Missing dependency: NuGet global packages cache '$nugetCache'. Run with -Online to restore NuGet packages."
    }
    Write-Log ("Dependencies present (cargo, dotnet, caches). OCRia model present: {0}; PaddleOCR model present: {1}" -f
        (Test-Path (Join-Path $Root 'data\models\ocria-nano\manifest.json')),
        (Test-Path (Join-Path $Root 'data\models\paddle-ppocrv5-ar\det.onnx')))
}

function Run-Step([string]$Name, [string]$Exe, [string[]]$StepArgs, [int]$TimeoutSec, [string]$WorkDir) {
    # Manual ProcessStartInfo + async stream reads: Start-Process returned a null
    # ExitCode in this host, which blanked every logged exit code. Here the code is
    # always an integer: real exit code, -99 timeout, -100 unknown.
    $outFile = Join-Path $LogDir "step-$Name-$Stamp.out.log"
    $errFile = Join-Path $LogDir "step-$Name-$Stamp.err.log"
    $quotedArgs = $StepArgs | ForEach-Object { if ($_ -match '\s' -and $_ -notmatch '^"') { '"' + $_ + '"' } else { $_ } }
    $argLine = $quotedArgs -join ' '
    Write-Log "STEP ${Name}: $Exe $argLine (timeout ${TimeoutSec}s, dir $WorkDir)"
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Exe
    $psi.Arguments = $argLine
    $psi.WorkingDirectory = $WorkDir
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    [void]$proc.Start()
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    $finished = $proc.WaitForExit($TimeoutSec * 1000)
    if (-not $finished) {
        & "$env:SystemRoot\System32\taskkill.exe" /T /F /PID $proc.Id 2>$null | Out-Null
        Write-Log "STEP $Name TIMEOUT after ${TimeoutSec}s (command: $Exe $argLine); process tree killed."
        return @{ Code = -99; Name = $Name; TimedOut = $true }
    }
    $proc.Refresh()
    $code = $null
    try { $code = $proc.ExitCode } catch { $code = $null }
    if ($null -eq $code) { $code = -100 }
    $enc = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($outFile, $outTask.Result, $enc)
    [System.IO.File]::WriteAllText($errFile, $errTask.Result, $enc)
    foreach ($pair in @(@($outFile, 'out'), @($errFile, 'err'))) {
        if (Test-Path $pair[0]) { Get-Content $pair[0] | ForEach-Object { Write-Log "  [$Name/$($pair[1])] $_" } }
    }
    Write-Log "STEP $Name exit code $code (command: $Exe $argLine)"
    return @{ Code = [int]$code; Name = $Name; TimedOut = $false }
}

function Enable-OfflineNuGet([string]$ProjDir) {
    $cfg = Join-Path $ProjDir 'nuget.config'
    if (Test-Path $cfg) { Write-Log "Existing nuget.config found in $ProjDir; leaving it unchanged."; return $false }
    [System.IO.File]::WriteAllText($cfg, '<?xml version="1.0" encoding="utf-8"?><configuration><packageSources><clear /></packageSources></configuration>', (New-Object System.Text.UTF8Encoding($false)))
    Write-Log "Temporary cache-only nuget.config written (sources cleared; restore uses the local NuGet cache only)."
    return $true
}
function Disable-OfflineNuGet([string]$ProjDir, [bool]$Created) {
    if ($Created) { Remove-Item (Join-Path $ProjDir 'nuget.config') -Force -ErrorAction SilentlyContinue }
}

$exitCode = 1
try {
    New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
    $script:LogReady = $true
    New-Item -ItemType File -Force -Path $LogFile | Out-Null
    Write-Log ("SAFE_BUILD start (root {0}, mode: {1}). Network settings are never changed." -f $Root, ($(if ($Online) { 'online' } else { 'offline' })))
    Enter-Lock
    $gates = Test-Gates
    Test-Dependencies
    Add-Checkpoint ("- BEFORE: gates RAM {0} MB, free commit {1} MB, {2} free {3} GB. Build starting ({4}); log work/safe-logs/build-{5}.log" -f $gates.FreeRamMB, $gates.FreeVirtMB, $gates.Drive, $gates.DiskFreeGB, ($(if ($Online) { 'online' } else { 'offline' })), $Stamp)

    $proj = Join-Path $Root 'native-wpf\Moss.Native\Moss.Native.csproj'
    $projDir = Split-Path $proj
    $createdCfg = $false
    if (-not $Online) { $createdCfg = Enable-OfflineNuGet $projDir }
    try {
        $r = Run-Step 'dotnet-build' 'dotnet' @('build', $proj, '-c', 'Release', '-m:1', '--nologo') 1800 $Root
        if ($r.Code -ne 0) { Stop-Safe "WPF build failed with exit code $($r.Code). See log above/step files; a NU1101 line names any missing package (try -Online if restoring on a new machine)." }

        $stage = Join-Path $Root 'distribution\win-x64-next'
        if (Test-Path $stage) {
            $old = Join-Path $Root "distribution\win-x64-next.prev-$Stamp"
            Move-Item $stage $old
            Write-Log "Previous win-x64-next preserved as $old"
        }
        $r = Run-Step 'dotnet-publish' 'dotnet' @('publish', $proj, '-c', 'Release', '-m:1', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=true', '-o', $stage, '--nologo') 1800 $Root
        if ($r.Code -ne 0) { Stop-Safe "WPF publish failed with exit code $($r.Code). See log above/step files." }
    }
    finally { Disable-OfflineNuGet $projDir $createdCfg }

    $cargoDir = Join-Path $Root 'src-tauri'
    $env:CARGO_HOME = Resolve-CargoHome
    Ensure-MsvcEnvironment
    $rustTarget = 'x86_64-pc-windows-msvc'
    $workerSrc = Join-Path $cargoDir "target\$rustTarget\release\moss-ocr-studio.exe"
    $rustInputs = @(Get-ChildItem -LiteralPath (Join-Path $cargoDir 'src') -Recurse -File)
    $rustInputs += @(Get-ChildItem -LiteralPath $cargoDir -File | Where-Object Name -In 'Cargo.toml','Cargo.lock','build.rs','tauri.conf.json')
    $rustStamp = Join-Path $LogDir 'last-worker-inputs.txt'
    $rustKey = ($rustInputs | Sort-Object FullName | Get-FileHash | ForEach-Object Hash) -join ','
    if (!(Test-Path $workerSrc) -or !(Test-Path $rustStamp) -or
        (Get-Content -LiteralPath $rustStamp -Raw).Trim() -ne ($rustKey + ':' + (Get-FileHash $workerSrc).Hash)) {
        $metaArgs = @('metadata', '--locked', '--format-version', '1')
        $buildArgs = @('build', '--release', '--target', $rustTarget, '-j', '1', '--locked')
        if (-not $Online) {
            $metaArgs = @('metadata', '--offline', '--locked', '--format-version', '1')
            $buildArgs = @('build', '--release', '--target', $rustTarget, '-j', '1', '--offline', '--locked')
        }
        $r = Run-Step 'cargo-metadata' 'cargo' $metaArgs 300 $cargoDir
        if ($r.Code -ne 0) { Stop-Safe "Cargo metadata failed with exit code $($r.Code); a locked package may be missing from '$env:CARGO_HOME'. See the cargo-metadata step log. Run PREPARE_DEPENDENCIES.bat or pass -Online." }
        $r = Run-Step 'cargo-build' 'cargo' $buildArgs 3600 $cargoDir
        if ($r.Code -ne 0) { Stop-Safe "Cargo build failed with exit code $($r.Code). See step log for the exact missing crate or compile error." }

        Set-Content -LiteralPath $rustStamp -Value ($rustKey + ':' + (Get-FileHash $workerSrc).Hash)
    } else { Write-Log 'Verified unchanged Rust inputs and worker. Reusing worker.' }
    if (-not (Test-Path $workerSrc)) { Stop-Safe "Missing build output: worker executable '$workerSrc' was not produced." }
    Copy-Item $workerSrc $stage -Force
    Copy-Item (Join-Path $Root 'native-wpf\Moss.Native\Assets\pdfium.dll') $stage -Force
    Copy-Item (Join-Path $Root 'native-wpf\Moss.Native\Assets\winocr.ps1') $stage -Force

    $ort = Join-Path $Root 'data\models\ocria-nano\runtime\onnxruntime.dll'
    if (!(Test-Path $ort)) { $ort = Join-Path $Root 'data\runtime\onnxruntime.dll' }
    $hasOrt = $false
    if (Test-Path $ort) {
        if ((Get-FileHash $ort).Hash -ne 'CB2FA518B18356617F6F9F460C012501DA2819EC7E5C1D80BD8F5DE20492DB0C') {
            Stop-Safe "Core ONNX Runtime 1.31.1 hash mismatch at '$ort'."
        }
        Copy-Item -LiteralPath $ort -Destination $stage
        $hasOrt = $true
    } elseif ($RequireOnnxRuntime) {
        Stop-Safe "Core ONNX Runtime 1.31.1 missing (checked data\models\ocria-nano\runtime\onnxruntime.dll and data\runtime\onnxruntime.dll)."
    } else {
        Write-Log "WARNING: Optional ONNX Runtime (onnxruntime.dll) not found under data\; continuing R&D stage without it (OCRia/ONNX engines will require it at runtime)."
    }
    $hashApp = (Get-FileHash (Join-Path $stage 'Moss.Native.exe') -Algorithm SHA256).Hash
    $hashWorker = (Get-FileHash (Join-Path $stage 'moss-ocr-studio.exe') -Algorithm SHA256).Hash
    # Build manifest: SAFE_TEST and LAUNCH_LATEST refuse to run unless staged hashes
    # AND every source hash below still match the current source tree.
    $wpfDir = Join-Path $Root 'native-wpf\Moss.Native'
    $sourcePaths = New-Object System.Collections.Generic.List[string]
    Get-ChildItem -LiteralPath $wpfDir -File | Where-Object { $_.Extension -in '.cs', '.xaml', '.csproj' } |
        ForEach-Object { $sourcePaths.Add($_.FullName.Substring($Root.Length + 1)) }
    foreach ($sub in @('Themes', 'Assets')) {
        $subDir = Join-Path $wpfDir $sub
        if (Test-Path $subDir) {
            Get-ChildItem -LiteralPath $subDir -File |
                ForEach-Object { $sourcePaths.Add($_.FullName.Substring($Root.Length + 1)) }
        }
    }
    Get-ChildItem -LiteralPath (Join-Path $cargoDir 'src') -File -Filter '*.rs' |
        ForEach-Object { $sourcePaths.Add($_.FullName.Substring($Root.Length + 1)) }
    foreach ($extra in @(
        'integration\paddle-vl\upstream\app.py',
        'integration\paddle-vl\upstream\run.py',
        'integration\paddle-vl\upstream\LICENSE',
        'integration\paddle-vl\UPSTREAM_SHA256.json'
    )) {
        if (Test-Path (Join-Path $Root $extra)) { $sourcePaths.Add($extra) }
    }
    $paddleSource = Join-Path $Root 'integration\paddle-vl\upstream'
    if (Test-Path $paddleSource) {
        Get-ChildItem -LiteralPath $paddleSource -Recurse -File |
            ForEach-Object { $sourcePaths.Add($_.FullName.Substring($Root.Length + 1)) }
    }
    $sourceFiles = @($sourcePaths | Sort-Object -Unique)
    $sources = foreach ($rel in $sourceFiles) {
        $full = Join-Path $Root $rel
        if (Test-Path $full) { [ordered]@{ path = $rel; sha256 = (Get-FileHash $full -Algorithm SHA256).Hash } }
        else { [ordered]@{ path = $rel; sha256 = 'MISSING' } }
    }
    $manifest = [ordered]@{
        builtAt = (Get-Date).ToString('o')
        mossNativeExe = [ordered]@{ file = 'Moss.Native.exe'; sha256 = $hashApp; bytes = (Get-Item (Join-Path $stage 'Moss.Native.exe')).Length }
        workerExe = [ordered]@{ file = 'moss-ocr-studio.exe'; sha256 = $hashWorker; bytes = (Get-Item (Join-Path $stage 'moss-ocr-studio.exe')).Length }
        onnxRuntimeStaged = $hasOrt
        sources = @($sources)
    }
    [System.IO.File]::WriteAllText((Join-Path $stage 'build-manifest.json'), ($manifest | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))
    Write-Log "Build manifest written: distribution/win-x64-next/build-manifest.json (staged + $(@($sources).Count) source hashes)."
    $when = (Get-Item (Join-Path $stage 'Moss.Native.exe')).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
    Write-Log "STAGED: $stage"
    Write-Log "Moss.Native.exe  SHA256 $hashApp  built $when"
    Write-Log "moss-ocr-studio.exe SHA256 $hashWorker"
    Add-Checkpoint ("- AFTER: WPF build+publish OK (-m:1), Cargo OK (-j 1 --locked). Staged distribution/win-x64-next. Moss.Native.exe SHA256 {0} ({1}); worker SHA256 {2}." -f $hashApp, $when, $hashWorker)
    if (-not $SkipNoModelsEdition) {
        $edition = Join-Path $Root "distribution\MOSS OCR Studio - No Models Edition-$Stamp"
        New-Item -ItemType Directory -Path $edition | Out-Null
        $leaves = @('Moss.Native.exe','moss-ocr-studio.exe','pdfium.dll','winocr.ps1')
        if ($hasOrt) { $leaves += 'onnxruntime.dll' }
        foreach ($leaf in $leaves) {
            Copy-Item -LiteralPath (Join-Path $stage $leaf) -Destination $edition
        }
        Copy-Item -LiteralPath (Join-Path $Root 'LICENSES.md') -Destination $edition
        New-Item -ItemType File -Path (Join-Path $edition 'no-models.flag') | Out-Null
        $editionBytes = (Get-ChildItem -LiteralPath $edition -File | Measure-Object Length -Sum).Sum
        Add-Checkpoint "- No Models Edition staged at $edition ($editionBytes bytes). License audit and clean-machine validation pending."
    }
    Write-Log "SAFE_BUILD SUCCESS. Next: run RUN_SAFE_TEST.bat (default L1)."
    $exitCode = 0
}
catch {
    Write-Log "SAFE_BUILD FAILED: $($_.Exception.Message)"
    $exitCode = 1
}
finally {
    Exit-Lock
}
exit $exitCode

