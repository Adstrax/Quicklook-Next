# Builds every QuickLookNext .NET project against .NET 11 (net11.0-windows).
# Usage: .\build.ps1

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

# Build nodes are cheap while the build is running, but a failed or interrupted
# build can leave hundreds of reusable MSBuild workers behind, each consuming
# tens of megabytes. Release builds are not frequent enough to benefit from
# node reuse, so always shut the workers down with the build.
$env:MSBUILDDISABLENODEREUSE = '1'
$env:MSBUILDUSESERVER = '0'
$env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
$env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'

function Get-MSBuildWorkerIds {
    @(
        Get-CimInstance Win32_Process -Filter "Name = 'dotnet.exe'" -ErrorAction SilentlyContinue |
            Where-Object { $_.CommandLine -match 'MSBuild\.dll.*\/nodemode:1' } |
            ForEach-Object { [int]$_.ProcessId }
    )
}

function Stop-NewMSBuildWorkers([int[]]$existingIds) {
    $newIds = @(Get-MSBuildWorkerIds | Where-Object { $existingIds -notcontains $_ })
    foreach ($workerId in $newIds) {
        Stop-Process -Id $workerId -Force -ErrorAction SilentlyContinue
    }
}

# Keep the build in one process. .NET 11 can otherwise leave a large set of
# short-lived solution-restore nodes behind when the MSBuild server is unavailable.
$existingWorkers = Get-MSBuildWorkerIds
$buildExitCode = 1

try {
    & dotnet build (Join-Path $root 'QuickLookNext.slnx') -c Release -v minimal --nologo `
        -maxcpucount:1 -nodeReuse:false -p:UseSharedCompilation=false
    $buildExitCode = $LASTEXITCODE
    if ($buildExitCode -eq 0) {
        & (Join-Path $root 'Scripts\verify-runtime-footprint.ps1')
        $buildExitCode = $LASTEXITCODE
    }
}
finally {
    & dotnet build-server shutdown *> $null
    Stop-NewMSBuildWorkers $existingWorkers
}

exit $buildExitCode
