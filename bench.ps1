# Preview latency benchmark. Run test.ps1 first to build and prepare fixtures.
# Usage: .\bench.ps1 [-Rounds 20] [-TimeoutSeconds 10] [-Direct]
param(
    [ValidateRange(1, 1000)][int]$Rounds = 20,
    [ValidateRange(1, 120)][int]$TimeoutSeconds = 10,
    [switch]$Direct
)

$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot 'Build\Release\QuickLook-Next.exe'
$smoke = Join-Path $PSScriptRoot 'ql-smoke'
$png = Join-Path $smoke 'test.png'
$pdf = Join-Path $smoke 'test.pdf'
foreach ($path in @($exe, $png, $pdf)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing benchmark input: $path. Run test.ps1 first."
    }
}

$instance = "bench-$([guid]::NewGuid().ToString('N'))"
$runDir = New-Item -ItemType Directory -Path (Join-Path $smoke $instance)
$secondPng = Join-Path $runDir.FullName 'test-second.png'
Copy-Item -LiteralPath $png -Destination $secondPng
$timing = Join-Path $runDir.FullName 'timing.txt'
$phases = Join-Path $runDir.FullName 'preview-phases.txt'
$startup = Join-Path $runDir.FullName 'startup.txt'
$childEnvironment = @{ QL_SMOKE_DIR = $runDir.FullName; QL_INSTANCE_SUFFIX = $instance }

function Read-Diagnostic([string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        Get-Content -LiteralPath $Path
    }
}

function Find-Timestamp([string]$Log, [string]$Suffix, [datetime]$Since) {
    foreach ($line in Read-Diagnostic $Log) {
        $separator = $line.IndexOf('|')
        if ($separator -lt 0 -or $line.Substring($separator + 1) -ine $Suffix) {
            continue
        }
        $stamp = [datetime]::MinValue
        if ([datetime]::TryParse($line.Substring(0, $separator),
                [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind, [ref]$stamp) -and $stamp -ge $Since) {
            return $stamp
        }
    }
}

# Direct mode measures the resident preview pipeline without the cost of
# launching another executable. Use the same suffix limit as InstanceIdentity.
if ($Direct) {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $pipeName = "QuickLookNext.App.Pipe.$sid.$($instance.Substring(0, 31))"
    Write-Host 'Direct pipe requests (excluding command-line process startup)'
}

function Measure-Preview([string]$Scenario, [string]$Path) {
    $requested = [datetime]::UtcNow
    if ($Direct) {
        $client = [IO.Pipes.NamedPipeClientStream]::new('.', $pipeName, [IO.Pipes.PipeDirection]::Out)
        try {
            $client.Connect($TimeoutSeconds * 1000)
            $message = [Text.Encoding]::UTF8.GetBytes("QuickLookNext.App.PipeMessages.Invoke|$Path|`n")
            $client.Write($message, 0, $message.Length)
        }
        finally {
            $client.Dispose()
        }
    }
    else {
        & $exe $Path | Out-Null
    }
    $deadline = $requested.AddSeconds($TimeoutSeconds)
    do {
        $ready = Find-Timestamp $timing $Path $requested
        if ($ready) { break }
        Start-Sleep -Milliseconds 25
    } while ([datetime]::UtcNow -lt $deadline -and -not $resident.HasExited)

    $show = Find-Timestamp $phases "show|$Path" $requested
    [pscustomobject]@{
        Scenario = $Scenario
        File = [IO.Path]::GetFileName($Path)
        ShowMs = if ($show) { ($show - $requested).TotalMilliseconds }
        ReadyMs = if ($ready -and $ready -le $deadline) { ($ready - $requested).TotalMilliseconds }
    }
}

function Get-Percentile($Values, [double]$Percentile) {
    $sorted = @($Values | Sort-Object)
    if ($sorted.Count) {
        $index = [int][math]::Ceiling($Percentile * $sorted.Count) - 1
        [math]::Round($sorted[$index], 1)
    }
}

$launchArgs = @('/autorun', '/test-timing', '/test-startup')
if ($Direct) { $launchArgs += '/test-no-focusmonitor' }
$resident = Start-Process -FilePath $exe -ArgumentList $launchArgs -WindowStyle Hidden -Environment $childEnvironment -PassThru
$results = [System.Collections.Generic.List[object]]::new()
$originalSuffix = $env:QL_INSTANCE_SUFFIX
try {
    $env:QL_INSTANCE_SUFFIX = $instance
    $startupDeadline = [datetime]::UtcNow.AddSeconds(45)
    while (-not (Read-Diagnostic $startup | Where-Object { $_ -match '\|plugins-inited$' })) {
        if ($resident.HasExited -or [datetime]::UtcNow -ge $startupDeadline) {
            throw "Benchmark instance did not initialize. Diagnostics: $runDir"
        }
        Start-Sleep -Milliseconds 100
    }

    $results.Add((Measure-Preview 'First (after plugin init)' $png))
    for ($round = 1; $round -le $Rounds -and $null -ne $results[-1].ReadyMs; $round++) {
        foreach ($sample in @(
            @{ Scenario = 'Image to image'; Path = $secondPng },
            @{ Scenario = 'Image to PDF'; Path = $pdf },
            @{ Scenario = 'PDF to image'; Path = $png }
        )) {
            $results.Add((Measure-Preview $sample.Scenario $sample.Path))
            if ($null -eq $results[-1].ReadyMs) { break }
        }
    }
}
finally {
    $env:QL_INSTANCE_SUFFIX = $originalSuffix
    Stop-Process -Id $resident.Id -Force -ErrorAction SilentlyContinue
}

$results | Format-Table -AutoSize
Write-Host 'Latency in ms (nearest-rank percentiles; show = app show phase)' -ForegroundColor Cyan
$results | Group-Object Scenario | ForEach-Object {
    $show = @($_.Group | Where-Object { $null -ne $_.ShowMs } | ForEach-Object ShowMs)
    $ready = @($_.Group | Where-Object { $null -ne $_.ReadyMs } | ForEach-Object ReadyMs)
    [pscustomobject]@{
        Scenario = $_.Name
        Requests = $_.Count
        Ready = $ready.Count
        ShowP50 = Get-Percentile $show 0.50
        ShowP95 = Get-Percentile $show 0.95
        ReadyP50 = Get-Percentile $ready 0.50
        ReadyP95 = Get-Percentile $ready 0.95
    }
} | Format-Table -AutoSize
Write-Host "Diagnostics: $runDir"
if ($null -eq $results[-1].ReadyMs) {
    throw 'A preview timed out. The benchmark stopped to avoid mixing late events into later samples.'
}

if (Test-Path -LiteralPath $startup) {
    $startupLines = Get-Content -LiteralPath $startup
    $end = $startupLines | Where-Object { $_ -match '\|onstartup-end$' } |
        ForEach-Object { $_.Split('|')[0] } | Select-Object -First 1
    $plugins = $startupLines | Where-Object { $_ -match '\|plugins-inited$' } |
        ForEach-Object { $_.Split('|')[0] } | Select-Object -First 1
    Write-Host "Startup timings (ms):" -ForegroundColor Cyan
    [pscustomobject]@{
        UIReady = if ($end) { "$end ms" } else { 'N/A' }
        PluginsReady = if ($plugins) { "$plugins ms" } else { 'N/A' }
    } | Format-Table -AutoSize
}

function Show-PluginTiming([string]$Path, [string]$Title) {
    if (-not (Test-Path -LiteralPath $Path)) {
        return
    }

    $entries = foreach ($line in Get-Content -LiteralPath $Path) {
        $parts = $line.Split('|')
        if ($parts.Count -lt 2) {
            continue
        }

        try {
            $elapsed = [long]$parts[0]
        }
        catch {
            continue
        }

        [pscustomobject]@{
            Plugin = $parts[1]
            Stage = if ($parts.Count -ge 3) { $parts[2] } else { 'init' }
            ElapsedMs = $elapsed
        }
    }

    $entries = @($entries)
    if ($entries.Count -eq 0) {
        return
    }

    Write-Host $Title -ForegroundColor Cyan
    $entries |
        Group-Object Plugin |
        ForEach-Object {
            [pscustomobject]@{
                Plugin = $_.Name
                TotalMs = ($_.Group | Measure-Object ElapsedMs -Sum).Sum
                Stages = (($_.Group | Sort-Object ElapsedMs -Descending |
                    ForEach-Object { "$($_.Stage)=$($_.ElapsedMs)" }) -join ', ')
            }
        } |
        Sort-Object TotalMs -Descending |
        Select-Object -First 10 |
        Format-Table -AutoSize
}

Show-PluginTiming (Join-Path $runDir.FullName 'plugin-load.txt') 'Plugin load timings (ms):'
Show-PluginTiming (Join-Path $runDir.FullName 'plugin-init.txt') 'Plugin init timings (ms):'
