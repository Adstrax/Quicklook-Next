# Run after preparing ql-smoke/test.* with the smoke fixture generator.
# The resident instance has a unique suffix. Never terminate the user's tray process.
& {
    Push-Location (Split-Path -Parent $PSScriptRoot)
    $oldSuffix = $env:QL_INSTANCE_SUFFIX
    $oldDir = $env:QL_SMOKE_DIR
    try {
        $ErrorActionPreference='Stop'
        $exe=(Resolve-Path Build/Release/QuickLook-Next.exe).Path
        $env:QL_INSTANCE_SUFFIX='mem74-'+[guid]::NewGuid().ToString('N')
        $dir=(New-Item -ItemType Directory -Path "ql-smoke/$env:QL_INSTANCE_SUFFIX").FullName
        $env:QL_SMOKE_DIR=$dir
        $dir
        function Snapshot([string]$stage) {
         $resident.Refresh()
         $all=Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'"
         $ids=@($resident.Id)
         do {$prev=$ids.Count;$ids+=@($all | Where-Object {$_.ParentProcessId -in $ids -and $_.ProcessId -notin $ids} | ForEach-Object ProcessId)}while($prev -lt $ids.Count)
         $web=($all|Where-Object ProcessId -in $ids|Measure-Object PrivatePageCount -Sum).Sum
         "$stage private=$([math]::Round($resident.PrivateMemorySize64/1MB,1)) ws=$([math]::Round($resident.WorkingSet64/1MB,1)) handles=$($resident.HandleCount) cpu=$([math]::Round($resident.CPU,2)) web=$($ids.Count-1) webMB=$([math]::Round($web/1MB,1))"
        }
        $sw=[Diagnostics.Stopwatch]::StartNew()
        $resident=Start-Process -FilePath $exe -ArgumentList '/autorun','/test-startup','/test-timing','/test-no-focusmonitor' -WindowStyle Hidden -PassThru
        try {
        while(!(Test-Path "$dir/startup.txt") -or !(Select-String -Quiet -Path "$dir/startup.txt" -Pattern 'plugins-inited')){if($sw.Elapsed.TotalSeconds -gt 30){throw 'startup'};Start-Sleep -Milliseconds 40}
        "startup=$($sw.ElapsedMilliseconds)"
        Start-Sleep -Seconds 3
        Snapshot 'start'
        $times=for($i=0;$i -lt 100;$i++){
         $ext=@('png','pdf','docx','txt','xlsx','jpg','pptx','csv','zip','bmp')[$i%10]
         $file=(Resolve-Path "ql-smoke/test.$ext").Path
         $start=[datetime]::UtcNow
         & $exe $file | Out-Null
         do{
         $line=Get-Content "$dir/timing.txt" -Tail 1 -ErrorAction SilentlyContinue
         if($line -and $line.EndsWith("|$file") -and [datetime]::Parse($line.Split('|')[0]).ToUniversalTime() -ge $start){break}
         if(([datetime]::UtcNow-$start).TotalSeconds -gt 12){throw "timeout $i $file $line"}
         Start-Sleep -Milliseconds 30
         }while($true)
         ([datetime]::Parse($line.Split('|')[0]).ToUniversalTime()-$start).TotalMilliseconds
         if($i -in 19,49,99){Write-Host (Snapshot ($i+1))}
        }
        $times|Set-Content "$dir/ms.txt"
        $sorted=$times|Sort-Object
        "first=$($times[0]) median=$($sorted[49]) p95=$($sorted[94])"
        & $exe $file | Out-Null
        Start-Sleep -Seconds 5
        Snapshot 'idle5'
        Start-Sleep -Seconds 65
        Snapshot 'idle70'
        }finally{if(!$resident.HasExited){Stop-Process -InputObject $resident}}
    }
    finally {
        $env:QL_INSTANCE_SUFFIX = $oldSuffix
        $env:QL_SMOKE_DIR = $oldDir
        Pop-Location
    }
}
