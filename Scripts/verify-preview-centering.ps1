# Run after test.ps1 has prepared the test.* samples in ql-smoke.
param([ValidateRange(1, 30)][int]$Rounds = 4)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'Build/Release/QuickLook-Next.exe'
$fixtures = Join-Path $root 'ql-smoke'
$types = 'png','txt','pdf','csv','docx','xlsx','zip','jpg'
foreach ($ext in $types) {
    if (!(Test-Path -LiteralPath "$fixtures/test.$ext")) { throw "Missing test.$ext" }
}
Add-Type -AssemblyName System.Windows.Forms
if (!('PreviewCenterProbe' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class PreviewCenterProbe {
    delegate bool Callback(IntPtr h, IntPtr data);
    [DllImport("user32")] static extern bool EnumWindows(Callback callback, IntPtr data);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, [Out] int[] rect);
    [DllImport("user32")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    public static IntPtr Find(uint pid, string name) {
        IntPtr result = IntPtr.Zero;
        EnumWindows((h, _) => {
            GetWindowThreadProcessId(h, out uint owner);
            if (owner != pid || !IsWindowVisible(h)) return true;
            var text = new StringBuilder(512);
            GetWindowText(h, text, text.Capacity);
            if (!text.ToString().Contains(name)) return true;
            result = h;
            return false;
        }, IntPtr.Zero);
        return result;
    }
}
'@
}

function Test-PreviewCenter([string]$name, [switch]$OffsetAfter) {
    $deadline = [datetime]::UtcNow.AddSeconds(10)
    do {
        Start-Sleep -Milliseconds 100
        $handle = [PreviewCenterProbe]::Find($resident.Id, $name)
    } until ($handle -ne [IntPtr]::Zero -or [datetime]::UtcNow -gt $deadline)
    if ($handle -eq [IntPtr]::Zero) { throw "Window not found for $name" }
    Start-Sleep -Milliseconds 500
    $rect = [int[]]::new(4)
    if (![PreviewCenterProbe]::GetWindowRect($handle, $rect)) { throw 'Cannot measure preview' }
    $area = [System.Windows.Forms.Screen]::FromHandle($handle).WorkingArea
    $dx = [math]::Abs(($rect[0]+$rect[2]-$area.Left-$area.Right)/2)
    $dy = [math]::Abs(($rect[1]+$rect[3]-$area.Top-$area.Bottom)/2)
    "$name delta = $dx, $dy px"
    if ($dx -gt 2 -or $dy -gt 2) { throw "Off-center preview for $name" }
    if ($OffsetAfter -and ![PreviewCenterProbe]::SetWindowPos($handle,[IntPtr]::Zero,
        $area.Left+32,$area.Top+48,0,0,0x15)) { throw 'Could not offset preview' }
}

$oldSuffix = $env:QL_INSTANCE_SUFFIX
$oldDpi = [PreviewCenterProbe]::SetThreadDpiAwarenessContext([IntPtr](-4))
$resident = $null
try {
    $env:QL_INSTANCE_SUFFIX = 'center-'+[guid]::NewGuid().ToString('N')
    $resident = Start-Process -FilePath $exe -ArgumentList '/autorun','/test-no-focusmonitor' -WindowStyle Hidden -PassThru
    Start-Sleep -Seconds 2
    foreach ($ext in $types) {
        & $exe "$fixtures/test.$ext" | Out-Null
        Test-PreviewCenter "test.$ext" -OffsetAfter:($ext -eq 'png')
    }
    foreach ($round in 1..$Rounds) {
        foreach ($ext in 'png','docx','xlsx','zip','jpg','pdf','txt','csv') {
            & $exe "$fixtures/test.$ext" | Out-Null
        }
    }
    Start-Sleep -Seconds 1
    Test-PreviewCenter 'test.csv'
} finally {
    if ($resident -and !$resident.HasExited) {
        $resident.Kill()
        $null = $resident.WaitForExit(5000)
    }
    $env:QL_INSTANCE_SUFFIX = $oldSuffix
    $null = [PreviewCenterProbe]::SetThreadDpiAwarenessContext($oldDpi)
}
