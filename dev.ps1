# Test helper: .\dev.ps1 <command> [name]
#   deploy <mod>     copy mods\<mod> into the game's UE4SS Mods folder
#   undeploy <mod>   remove it from the game
#   backup [label]   snapshot the saves into backups\
#   restore <name>   restore a snapshot, taking a safety snapshot first
#   backups          list snapshots
#   play / stop      launch through Steam or close the game
#   log [text]       show the current UE4SS log, optionally only lines containing text
#   bench [label]    record memory, disk, CPU and every frame until the game closes or Ctrl+C. Ctrl+F12 in game marks load start and end
#   pack <mod> <version> [folder]   zip the mod as players get it, into release\ unless a folder is given
#   signatures       check that each UE4SS signature still matches the game exe exactly once
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('deploy', 'undeploy', 'backup', 'restore', 'backups', 'play', 'stop', 'log', 'bench', 'pack', 'signatures')]
    [string]$Command,
    [Parameter(Position = 1)]
    [string]$Name,
    [Parameter(Position = 2)]
    [string]$Version,
    [Parameter(Position = 3)]
    [string]$Out
)
$ErrorActionPreference = 'Stop'
# Windows PowerShell leaves $PSScriptRoot empty in parameter defaults (why, though?), so I set this one here.
if (-not $Out) { $Out = "$PSScriptRoot\release" }

$GameExe = 'EchoesofAincrad-Win64-Shipping'
$AppId = 2244210

# The game could live in any Steam library; libraryfolders.vdf knows which one.
function Find-GameFolder {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam').SteamPath
    $vdf = Get-Content "$steam\steamapps\libraryfolders.vdf" -Raw
    foreach ($block in $vdf -split '(?="path")') {
        if ($block -match "`"$AppId`"" -and $block -match '^"path"\s+"([^"]+)"') {
            return "$($Matches[1] -replace '\\\\', '\')\steamapps\common\Echoes of Aincrad"
        }
    }
    throw 'Echoes of Aincrad was not found in any Steam library.'
}

# Packing doesn't need the game installed, so Cardinal's release can call it from anywhere.
if ($Command -ne 'pack') {
    $Win64 = "$(Find-GameFolder)\EchoesofAincrad\Binaries\Win64"
    $UeLog = "$Win64\ue4ss\UE4SS.log"
}
$Saves = "$env:LOCALAPPDATA\EchoesofAincrad\Saved\SaveGames"
$Backups = "$PSScriptRoot\backups"

function Assert-GameClosed {
    if (Get-Process $GameExe -ErrorAction SilentlyContinue) { throw 'Close the game first.' }
}

# A mod exactly as it runs in game: its own folder plus the shared scripts. Deploying and packing both come
# through here, so what ships is always what I tested.
function Copy-Mod([string]$Into) {
    if (-not (Test-Path "$PSScriptRoot\mods\$Name\Scripts\main.lua")) { throw "No mod named '$Name'." }
    $target = "$Into\$Name"
    # Patch writes Errand's dated.lua and named.lua beside its scripts. A redeploy keeps them, or the game would
    # forget every dated shelf and named item until the next Patch.
    $patched = @(Get-ChildItem $target -File -ErrorAction SilentlyContinue | Where-Object Name -in 'dated.lua', 'named.lua' |
        ForEach-Object { @{ Name = $_.Name; Bytes = [IO.File]::ReadAllBytes($_.FullName) } })
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    New-Item -ItemType Directory -Force $Into | Out-Null
    Copy-Item "$PSScriptRoot\mods\$Name" $Into -Recurse
    Copy-Item "$PSScriptRoot\shared\*" "$target\Scripts"
    foreach ($file in $patched) { [IO.File]::WriteAllBytes("$target\$($file.Name)", $file.Bytes) }
    $missing = Get-ChildItem "$target\Scripts" -Filter *.lua | Select-String 'require\("([^"]+)"\)' -AllMatches |
        ForEach-Object { $_.Matches.Groups[1].Value } | Where-Object { -not (Test-Path "$target\Scripts\$_.lua") } | Sort-Object -Unique
    if ($missing) { throw "$Name requires scripts that aren't in its folder: $($missing -join ', ')" }
    $target
}

function Save-Snapshot([string]$Label) {
    $dest = Join-Path $Backups ((Get-Date -Format 'yyyyMMdd-HHmmss') + $(if ($Label) { "-$Label" }))
    New-Item -ItemType Directory -Force "$dest\SaveGames" | Out-Null
    Copy-Item "$Saves\*" "$dest\SaveGames" -Recurse -Force
    "Saved $(Split-Path $dest -Leaf)"
}

# Every launch stomps on UE4SS.log, so the previous run's copy gets tucked away first.
function Save-Log {
    if (Test-Path $UeLog) {
        New-Item -ItemType Directory -Force "$PSScriptRoot\logs" | Out-Null
        $stamp = (Get-Item $UeLog).LastWriteTime.ToString('yyyyMMdd-HHmmss')
        Copy-Item $UeLog "$PSScriptRoot\logs\UE4SS-$stamp.log" -Force
    }
}

function Write-BenchSummary([string]$Csv) {
    $rows = @(Import-Csv $Csv)
    if (-not $rows) { return }
    $peak = { param($column) ($rows | ForEach-Object { [double]$_.$column } | Measure-Object -Maximum).Maximum }
    $minRam = ($rows | ForEach-Object { [double]$_.ram_free_mb } | Measure-Object -Minimum).Minimum
    "Peak video memory: $(& $peak 'vram_used_mb') MB"
    "Peak game commit: $(& $peak 'commit_mb') MB, peak working set: $(& $peak 'working_set_mb') MB"
    "Lowest free RAM: $minRam MB, peak disk read: $(& $peak 'disk_read_mb_s') MB/s"
    $marks = @(Get-Content $UeLog | Select-String '^\[([^\]]+)\] \[Lua\] \[DevTools\] mark' | ForEach-Object { [datetime]$_.Matches[0].Groups[1].Value })
    if ($marks.Count -ge 2) { "Load time: $([int]($marks[1] - $marks[0]).TotalSeconds) s" }
    "Saved $Csv"
}

# Lows are the frame time at the 99th and 99.9th percentile, turned back into fps. Averages hide stutter;
# these don't. ಠ_ಠ
function Write-FrameSummary([string]$Csv) {
    $rows = @(Import-Csv $Csv | Where-Object { $_.MsBetweenPresents -ne 'NA' })
    if (-not $rows) { return }
    # Overlays and injectors can bring swap chains of their own; the game's is the busiest one.
    $rows = @(($rows | Group-Object SwapChainAddress | Sort-Object Count -Descending)[0].Group)
    $ms = [double[]]$rows.MsBetweenPresents
    $total = ($ms | Measure-Object -Sum).Sum
    $sorted = $ms | Sort-Object
    $low = { param($share) [math]::Round(1000 / $sorted[[math]::Ceiling($share * $sorted.Count) - 1], 1) }
    $median = $sorted[[int]($sorted.Count / 2)]
    $hitches = @($ms | Where-Object { $_ -gt 2 * $median }).Count
    # GPU busy close to the whole frame means the card is the wall; well under it, the CPU side is. No CPU busy
    # figure: Unreal waits on the GPU inside its own frame, so PresentMon counts that wait as busy too. Liar.
    $share = { param($column) [math]::Round(100 * ([double[]]$rows.$column | Measure-Object -Sum).Sum / $total) }
    "Frames: $($ms.Count), average $([math]::Round(1000 * $ms.Count / $total, 1)) fps, 1% low $(& $low 0.99) fps, 0.1% low $(& $low 0.999) fps"
    "Hitches (over twice the $([math]::Round($median, 1)) ms median): $hitches"
    "GPU busy $(& $share 'MsGPUBusy')% of frame time"
    "Saved $Csv"
}

switch ($Command) {
    'deploy' {
        Assert-GameClosed
        Copy-Mod "$Win64\ue4ss\Mods" | Out-Null
        "Deployed $Name"
    }
    # One folder per zip, so players drop it into ue4ss\Mods as it is. No unzipping puzzles.
    'pack' {
        if (-not $Version) { throw 'pack needs a version, such as .\dev.ps1 pack BetaGrace 1.0.0' }
        $stage = Copy-Mod "$Out\stage"
        if ($bad = Get-ChildItem $stage -Recurse -File | Where-Object { $_.Extension -notin '.lua', '.txt', '.md' }) {
            throw "Only scripts and text may ship in a Lua mod: $($bad.Name -join ', ')"
        }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        # Windows PowerShell's zip writer sneaks backslashes into entry names, and other extractors refuse them outright.
        [AppContext]::SetSwitch('Switch.System.IO.Compression.ZipFile.UseBackslash', $false)
        $zip = "$Out\$Name-$Version.zip"
        if (Test-Path $zip) { Remove-Item $zip }
        [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, 'Optimal', $true)
        Remove-Item "$Out\stage" -Recurse -Force
        $zip
    }
    'bench' {
        $game = Get-Process $GameExe -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $game) { throw 'Start the game first.' }
        New-Item -ItemType Directory -Force "$PSScriptRoot\logs" | Out-Null
        $csv = "$PSScriptRoot\logs\bench-$(Get-Date -Format 'yyyyMMdd-HHmmss')$(if ($Name) { "-$Name" }).csv"
        Set-Content $csv 'time,vram_used_mb,commit_mb,working_set_mb,ram_free_mb,disk_read_mb_s,cpu_percent'
        $frames = $csv -replace '\.csv$', '-frames.csv'
        $presentMon = "$PSScriptRoot\tools\PresentMon\PresentMon.exe"
        if (-not (Test-Path $presentMon)) { throw 'bench needs PresentMon in tools\PresentMon\PresentMon.exe.' }
        $tracer = Start-Process $presentMon -WindowStyle Hidden -PassThru -ArgumentList '--process_id', $game.Id,
            '--output_file', "`"$frames`"", '--session_name', 'EoABench', '--stop_existing_session', '--terminate_on_proc_exit', '--no_console_stats'
        'Recording. Press Ctrl+C to stop early.'
        $lastTime = Get-Date
        $lastRead = (Get-CimInstance Win32_Process -Filter "ProcessId=$($game.Id)").ReadTransferCount
        $lastCpu = $game.TotalProcessorTime
        try {
            while ($process = Get-Process -Id $game.Id -ErrorAction SilentlyContinue) {
                Start-Sleep 3
                $info = Get-CimInstance Win32_Process -Filter "ProcessId=$($game.Id)"
                if (-not $info) { break }
                $now = Get-Date
                $seconds = ($now - $lastTime).TotalSeconds
                $readRate = ($info.ReadTransferCount - $lastRead) / 1MB / $seconds
                $cpu = ($process.TotalProcessorTime - $lastCpu).TotalSeconds / $seconds / [Environment]::ProcessorCount * 100
                $lastTime, $lastRead, $lastCpu = $now, $info.ReadTransferCount, $process.TotalProcessorTime
                $vram = [int](nvidia-smi --query-gpu=memory.used --format=csv,noheader,nounits | Select-Object -First 1)
                $ram = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
                $row = '{0:HH:mm:ss},{1},{2},{3},{4},{5:F1},{6:F0}'
                Add-Content $csv ([string]::Format([Globalization.CultureInfo]::InvariantCulture, $row, $now, $vram,
                    [int]($process.PrivateMemorySize64 / 1MB), [int]($process.WorkingSet64 / 1MB), [int]($ram / 1024), $readRate, $cpu))
            }
        }
        finally {
            # Killing PresentMon would strand its trace session and cut the CSV short, so I ask it to stop nicely.
            if (-not $tracer.HasExited) { & $presentMon --session_name EoABench --terminate_existing_session | Out-Null }
            $tracer.WaitForExit()
            Write-BenchSummary $csv
            Write-FrameSummary $frames
        }
    }
    'undeploy' {
        Assert-GameClosed
        if (-not (Test-Path "$PSScriptRoot\mods\$Name")) { throw "No mod named '$Name'." }
        Remove-Item "$Win64\ue4ss\Mods\$Name" -Recurse -Force
        "Removed $Name"
    }
    'backup' {
        Assert-GameClosed
        Save-Snapshot $Name
    }
    'restore' {
        Assert-GameClosed
        $source = "$Backups\$Name\SaveGames"
        if (-not $Name -or -not (Test-Path "$source\SaveData.sav")) { throw "No snapshot named '$Name'." }
        Save-Snapshot 'before-restore'
        Copy-Item "$source\*" $Saves -Recurse -Force
        "Restored $Name"
    }
    'backups' {
        Get-ChildItem $Backups -Directory | Sort-Object Name | ForEach-Object Name
    }
    'play' {
        Assert-GameClosed
        Save-Log
        Start-Process "steam://rungameid/$AppId"
    }
    'stop' {
        Stop-Process -Name $GameExe -ErrorAction SilentlyContinue
        Start-Sleep 3
        Save-Log
    }
    # UE4SS finds the game's internals by these byte patterns. After an update, 0 matches means it can't find one,
    # and several mean it may grab the wrong one. Reading the exe is all this does.
    'signatures' {
        $exe = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes("$Win64\$GameExe.exe"))
        foreach ($file in Get-ChildItem "$Win64\ue4ss\UE4SS_Signatures\*.lua") {
            if ((Get-Content $file.FullName -Raw) -notmatch 'return\s+"([0-9A-Fa-f? ]+)"') { "$($file.BaseName): no pattern in the file"; continue }
            $pattern = ($Matches[1].Trim() -split '\s+' | ForEach-Object { if ($_ -match '^\?+$') { '.' } else { '\x' + $_ } }) -join ''
            $count = [regex]::Matches($exe, $pattern, 'Singleline').Count
            "$($file.BaseName): " + $(switch ($count) {
                0 { 'no match. UE4SS will fail to find it: the signature needs updating' }
                1 { 'one match, fine' }
                default { "$count matches. UE4SS may pick the wrong one: the signature needs to be longer" } })
        }
    }
    'log' {
        if ($Name) { Get-Content $UeLog | Select-String -SimpleMatch $Name | ForEach-Object Line }
        else { Get-Content $UeLog -Tail 40 }
    }
}
