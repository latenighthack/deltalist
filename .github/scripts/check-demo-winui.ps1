# Launches the built demo-winui, waits for its main window, and uses UI Automation to check that the Flat page's ListView
# shows a list item after the Add button is pressed. Saves a screenshot, closes the window and checks the exit code.
# Windows PowerShell 5.1 (System.Windows.Automation). Usage: check-demo-winui.ps1 -Exe <path> -OutDir <dir>
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [Parameter(Mandatory = $true)][string]$OutDir
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -TypeDefinition 'using System.Runtime.InteropServices; public static class Dpi { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }'
[void][Dpi]::SetProcessDPIAware()
New-Item -ItemType Directory -Force $OutDir | Out-Null
$AE = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
$shot = Join-Path $OutDir 'demo-winui.png'

function Fail($message) {
    Write-Host "::error::$message"
    if (-not (Test-Path $shot)) { try { Save-Screenshot $null } catch { Write-Host "screenshot failed: $_" } }
    if ($script:proc -and -not $script:proc.HasExited) { $script:proc.Kill() }
    foreach ($f in 'stdout.txt', 'stderr.txt') {
        $path = Join-Path $OutDir $f
        if (Test-Path $path) { Write-Host "--- $f"; Get-Content $path | Select-Object -First 60 }
    }
    exit 1
}

function Save-Screenshot($window) {
    $rect = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $x = $rect.X; $y = $rect.Y; $w = $rect.Width; $h = $rect.Height
    if ($window) {
        $r = $window.Current.BoundingRectangle
        if (-not [double]::IsInfinity($r.Width) -and $r.Width -gt 0 -and $r.Height -gt 0) {
            $x = [int]$r.X; $y = [int]$r.Y; $w = [int]$r.Width; $h = [int]$r.Height
        }
    }
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
    $g.Dispose()
    $bmp.Save($shot, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host "screenshot: $shot ($w x $h)"
}

function Find-ById($root, $id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition ($AE::AutomationIdProperty), $id
    return $root.FindFirst($Scope::Descendants, $cond)
}

function Wait-For([scriptblock]$probe, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if ($script:proc.HasExited) { Fail "demo exited early with code $($script:proc.ExitCode)" }
        $r = & $probe
        if ($r) { return $r }
        Start-Sleep -Milliseconds 500
    }
    return $null
}

Write-Host "launching $Exe"
$script:proc = Start-Process -FilePath $Exe -WorkingDirectory (Split-Path $Exe) -PassThru `
    -RedirectStandardOutput (Join-Path $OutDir 'stdout.txt') -RedirectStandardError (Join-Path $OutDir 'stderr.txt')

$null = $script:proc.Handle # Windows PowerShell 5.1 reports a null ExitCode unless the handle was opened while the process ran

# 1. The main window.
$window = Wait-For {
    $cond = New-Object System.Windows.Automation.PropertyCondition ($AE::ProcessIdProperty), $script:proc.Id
    $AE::RootElement.FindFirst($Scope::Children, $cond)
} 60
if (-not $window) { Fail 'the demo window did not appear within 60 s' }
Write-Host "window: '$($window.Current.Name)'"

# 2. The Flat page's list; press Add so the list has an item, then wait for a list item.
$list = Wait-For { Find-ById $window 'FlatList' } 30
if (-not $list) { Fail 'the Flat page ListView (AutomationId FlatList) was not found' }
$add = Wait-For { Find-ById $window 'FlatAddButton' } 30
if (-not $add) { Fail 'the Flat page Add button (AutomationId FlatAddButton) was not found' }
$listItems = {
    $cond = New-Object System.Windows.Automation.PropertyCondition ($AE::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem)
    $list.FindAll($Scope::Descendants, $cond)
}
Write-Host "list items before Add: $((& $listItems).Count)"
$add.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
$items = Wait-For { $c = & $listItems; if ($c.Count -ge 1) { $c } } 30
if (-not $items) { Fail 'no list item appeared in the Flat page ListView after pressing Add' }
Write-Host "list items after Add: $($items.Count)"
foreach ($i in $items) { Write-Host "  item: '$($i.Current.Name)'" }
Start-Sleep -Seconds 1
Save-Screenshot $window

# 3. Close the window and expect a clean exit.
$window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
if (-not $script:proc.WaitForExit(30000)) { Fail 'the demo did not exit within 30 s of closing its window' }
Write-Host "exit code: $($script:proc.ExitCode)"
if ($script:proc.ExitCode -ne 0) { Fail "the demo exited with code $($script:proc.ExitCode)" }
Write-Host 'demo-winui check passed'
