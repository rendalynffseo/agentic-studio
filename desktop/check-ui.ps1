$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$projectRoot = Split-Path -Parent $PSScriptRoot
$process = Get-Process -Name 'Agentic Studio' | Where-Object { $_.Path -eq (Join-Path $projectRoot 'Agentic Studio.exe') } | Select-Object -First 1
if (-not $process) { throw 'Start the desktop app first.' }
$automation = [System.Windows.Automation.AutomationElement]
$scope = [System.Windows.Automation.TreeScope]::Descendants
$processCondition = New-Object System.Windows.Automation.PropertyCondition($automation::ProcessIdProperty, $process.Id)
$rootWindow = $automation::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $processCondition)
if (-not $rootWindow) { throw 'Native desktop window was not found.' }
function Find-Name($rootElement, [string]$name) {
    $condition = New-Object System.Windows.Automation.PropertyCondition($automation::NameProperty, $name)
    $element = $rootElement.FindFirst($scope, $condition)
    if (-not $element) { throw ('Missing native control: ' + $name) }
    return $element
}
function Invoke-Named($rootElement, [string]$name) {
    $element = Find-Name $rootElement $name
    $pattern = $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
    Start-Sleep -Milliseconds 350
}
function View-State {
    $condition = New-Object System.Windows.Automation.PropertyCondition($automation::AutomationIdProperty, 'VillageZoomStatus')
    $element = $rootWindow.FindFirst($scope, $condition)
    if (-not $element) { throw 'Scene view status was not found.' }
    return $element.Current.Name
}
Invoke-Named $rootWindow 'Overview'
$null = Find-Name $rootWindow 'Website workspace'
Invoke-Named $rootWindow 'Setup'
$setup = Find-Name $rootWindow 'Setup - Agentic Studio'
$null = Find-Name $setup 'Node.js runtime'
$null = Find-Name $setup 'Codex connection'
Invoke-Named $setup 'Close'
Invoke-Named $rootWindow 'Guild village'
Invoke-Named $rootWindow 'Zoom in'
if ((View-State) -ne '112%') { throw 'Zoom-in button failed.' }
Invoke-Named $rootWindow 'Zoom out'
if ((View-State) -ne '100%') { throw 'Zoom-out button failed.' }
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class SceneMouse {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr info);
}
'@
$rootWindow.SetFocus()
$bounds = $rootWindow.Current.BoundingRectangle
$dragX = [int]($bounds.Left + 190)
$dragY = [int]($bounds.Top + 455)
function Drag-Scene([uint32]$down, [uint32]$up) {
    [SceneMouse]::SetCursorPos($dragX, $dragY) | Out-Null
    [SceneMouse]::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero)
    for ($step = 1; $step -le 8; $step++) {
        [SceneMouse]::SetCursorPos(($dragX + $step * 10), ($dragY + $step * 2)) | Out-Null
        Start-Sleep -Milliseconds 25
    }
    [SceneMouse]::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 200
}
$mapCondition = New-Object System.Windows.Automation.PropertyCondition($automation::AutomationIdProperty, 'VillageMap')
$map = $rootWindow.FindFirst($scope, $mapCondition)
if (!$map) { throw 'The village map was not found.' }
$bounds = $map.Current.BoundingRectangle
$dragX = [int]($bounds.Left + $bounds.Width * .40)
$dragY = [int]($bounds.Top + $bounds.Height * .52)
Drag-Scene 2 4
Drag-Scene 8 16
if ($map.Current.BoundingRectangle -ne $bounds -or (View-State) -ne '100%') { throw 'Dragging changed the fixed village view.' }
[SceneMouse]::SetCursorPos($dragX, $dragY) | Out-Null
[SceneMouse]::mouse_event(2048, 0, 0, 120, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 200
if ((View-State) -ne '112%') { throw 'Physical scroll-wheel zoom failed.' }
1..3 | ForEach-Object { Invoke-Named $rootWindow 'Zoom in' }
$workshop = Find-Name $rootWindow 'Open Planning workshop'
$workshopBefore = $workshop.Current.BoundingRectangle
$dragX = [int]($workshopBefore.Left + $workshopBefore.Width/2)
$dragY = [int]($workshopBefore.Top + $workshopBefore.Height/2)
Drag-Scene 2 4
if ($workshop.Current.BoundingRectangle.Left -le $workshopBefore.Left) { throw 'Dragging while zoomed did not pan the village.' }
$null = Find-Name $rootWindow 'Showing all stages'
Invoke-Named $rootWindow 'Reset zoom'
if ((View-State) -ne '100%') { throw 'Reset zoom failed.' }
$research = $map.FindAll($scope,[System.Windows.Automation.Condition]::TrueCondition) |
    Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $_.Current.Name -like 'Research*' } |
    Select-Object -First 1
if (!$research) { throw 'The Research station was not found.' }
$research.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 350
$null = Find-Name $rootWindow 'STATION / RESEARCH'
Invoke-Named $rootWindow 'All stages'
$null = Find-Name $rootWindow 'AGENT HANDOFFS'
$jobCount = @(Get-ChildItem (Join-Path $projectRoot 'jobs') -Directory).Count
Invoke-Named $rootWindow 'New task'
$dialog = Find-Name $rootWindow ('New website task ' + [char]0x2014 + ' Agentic Studio')
Invoke-Named $dialog ('Create task ' + [char]0x2197)
$null = Find-Name $dialog 'Enter a website name, business or topic, and offer.'
Invoke-Named $dialog 'Cancel'
if (@(Get-ChildItem (Join-Path $projectRoot 'jobs') -Directory).Count -ne $jobCount) { throw 'Invalid form created a job.' }
Invoke-Named $rootWindow (([char]0x25a4) + '  intake-notes.md')
$artifact = Find-Name $rootWindow ('intake-notes.md ' + [char]0x2014 + ' Agentic Studio')
$pattern = $artifact.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
$pattern.Close()
$message = 'PASS: village stays fixed at 100%, pans when zoomed, supports wheel and button zoom, resets the view, filters stations, validates task forms, and opens artifacts.'
[System.IO.File]::WriteAllText((Join-Path $PSScriptRoot 'ui-test-result.txt'), $message)
Write-Output $message
