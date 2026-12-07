$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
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
function Find-Id([string]$id) {
    $condition = New-Object System.Windows.Automation.PropertyCondition($automation::AutomationIdProperty, $id)
    return $rootWindow.FindFirst($scope, $condition)
}
function Invoke-Element($element) {
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 400
}
function Invoke-Named($rootElement, [string]$name) { Invoke-Element (Find-Name $rootElement $name) }
function View-State { $element = Find-Id 'VillageZoomStatus'; if (-not $element) { throw 'Office view status was not found.' }; return $element.Current.Name }
function Agent-Tags {
    $office = Find-Id 'OfficeScene'
    return @($office.FindAll($scope, [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $_.Current.Name -like '*, *' -and -not $_.Current.IsOffscreen })
}

Invoke-Named $rootWindow 'Overview'
$null = Find-Name $rootWindow 'Website workspace'
Invoke-Named $rootWindow 'Office'
$office = Find-Id 'OfficeScene'
if (-not $office) { throw 'The 3D office was not found.' }
$tags = Agent-Tags
if ($tags.Count -lt 5) { throw "Expected the AI team's name tags in the office, found $($tags.Count)." }

Invoke-Named $rootWindow 'Reset view'
if ((View-State) -ne '100%') { throw 'Reset view did not restore 100%.' }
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
$bounds = $office.Current.BoundingRectangle
$dragX = [int]($bounds.Left + $bounds.Width * .06)
$dragY = [int]($bounds.Top + $bounds.Height * .45)
function Drag-Scene([uint32]$down, [uint32]$up) {
    [SceneMouse]::SetCursorPos($dragX, $dragY) | Out-Null
    [SceneMouse]::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero)
    for ($step = 1; $step -le 10; $step++) {
        [SceneMouse]::SetCursorPos(($dragX + $step * 12), ($dragY + $step * 3)) | Out-Null
        Start-Sleep -Milliseconds 25
    }
    [SceneMouse]::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 300
}
$tag = (Agent-Tags)[0]; $tagName = $tag.Current.Name; $before = $tag.Current.BoundingRectangle
Drag-Scene 2 4     # left drag: rotate
$after = (Find-Name $office $tagName).Current.BoundingRectangle
if ([Math]::Abs($after.Left - $before.Left) + [Math]::Abs($after.Top - $before.Top) -lt 15) { throw 'Dragging did not rotate the office.' }
if ((View-State) -ne '100%') { throw 'Rotating changed the zoom.' }
$before = $after
Drag-Scene 8 16    # right drag: move
$after = (Find-Name $office $tagName).Current.BoundingRectangle
if ([Math]::Abs($after.Left - $before.Left) + [Math]::Abs($after.Top - $before.Top) -lt 15) { throw 'Right-dragging did not move the view.' }
[SceneMouse]::SetCursorPos($dragX, $dragY) | Out-Null
[SceneMouse]::mouse_event(2048, 0, 0, 120, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 300
if ((View-State) -ne '112%') { throw 'Scroll-wheel zoom failed.' }
Invoke-Named $rootWindow 'Reset view'
if ((View-State) -ne '100%') { throw 'Reset view failed.' }

# Click an agent: their card opens and the right panel shows their station.
$agent = Agent-Tags | Where-Object { $_.Current.Name -like 'Riley,*' } | Select-Object -First 1
if (-not $agent) { $agent = (Agent-Tags)[0] }
$agentName = $agent.Current.Name.Split(',')[0]
Invoke-Element $agent
$close = Find-Name $rootWindow 'Close panel'
$null = Find-Name $rootWindow $agentName
$taskLabel = $rootWindow.FindAll($scope, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -in 'CURRENT TASK','COMPLETED TASK','UPCOMING TASK' } | Select-Object -First 1
if (-not $taskLabel) { throw 'Selecting an agent did not show their task in the task panel.' }
$null = Find-Name $rootWindow 'Follow in the office'
$null = Find-Name $rootWindow 'AGENT TASK'
if ($rootWindow.FindFirst($scope, (New-Object System.Windows.Automation.PropertyCondition($automation::NameProperty, 'Website tools')))) { throw 'The agent panel should show only the task.' }
Invoke-Element $close
Start-Sleep -Milliseconds 300
$panel = $rootWindow.FindFirst($scope, (New-Object System.Windows.Automation.PropertyCondition($automation::NameProperty, 'AGENT TASK')))
if ($panel -and -not $panel.Current.IsOffscreen) { throw 'Closing did not hide the task panel.' }
Invoke-Named $rootWindow 'Website details'
$null = Find-Name $rootWindow 'Website tools'
Invoke-Named $rootWindow 'Close panel'
$menu = Find-Name $rootWindow 'Menu'
Invoke-Element $menu
Invoke-Named $rootWindow 'Website details and tools'
$null = Find-Name $rootWindow 'Website tools'
Invoke-Named $rootWindow 'Close panel'
$null = Find-Name $rootWindow 'Showing all stages'

$message = "PASS: 3D office shows $($tags.Count) named agents; zoom buttons, wheel zoom, drag to rotate, right-drag to move and reset work; clicking $agentName opens only their task panel; close hides it; the Website button and Menu open website details."
[System.IO.File]::WriteAllText((Join-Path $PSScriptRoot 'ui-test-result.txt'), $message)
Write-Output $message
