# QA harness for driving a running OffPlay.Shell.exe without touching the mouse:
# reads and operates the overlay controls through Windows UI Automation, and captures
# the player window. Windows PowerShell 5.1.  Import-Module .\OffPlayQa.psm1
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing

Add-Type -Namespace OffPlayQa -Name Native -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PrintWindow(System.IntPtr hwnd, System.IntPtr hdc, uint flags);
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr hwnd, out RECT rect);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr hwnd);
[DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr hwnd, uint msg, System.IntPtr wParam, System.IntPtr lParam);
[StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
'@

$script:AE = [System.Windows.Automation.AutomationElement]
$script:Scope = [System.Windows.Automation.TreeScope]

function Get-OffPlayProcess {
    Get-Process OffPlay.Shell -ErrorAction SilentlyContinue | Select-Object -First 1
}

function Get-OffPlayRoot {
    $p = Get-OffPlayProcess
    if (-not $p) { throw 'OffPlay.Shell is not running.' }
    $cond = New-Object System.Windows.Automation.PropertyCondition($script:AE::ProcessIdProperty, $p.Id)
    $script:AE::RootElement.FindFirst($script:Scope::Children, $cond)
}

# Every control currently in the player's automation tree (hidden cards are absent from it).
function Get-OffPlayUi {
    $root = Get-OffPlayRoot
    if (-not $root) { return @() }
    $all = $root.FindAll($script:Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($el in $all) {
        $c = $el.Current
        $type = $c.ControlType.ProgrammaticName.Replace('ControlType.', '')
        if ($type -in 'Window', 'Pane') { continue }
        $toggle = $null
        $pattern = $null
        if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) {
            $toggle = $pattern.Current.ToggleState.ToString()
        }
        $value = $null
        if ($el.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$pattern)) {
            $value = $pattern.Current.Value
        }
        [pscustomobject]@{ Type = $type; Id = $c.AutomationId; Name = $c.Name; Enabled = $c.IsEnabled; Toggle = $toggle; Value = $value }
    }
}

# One-line summary of what the viewer can see right now, for logs.
function Get-OffPlayUiSummary {
    $ui = @(Get-OffPlayUi)
    $ids = $ui | Where-Object { $_.Id } | ForEach-Object { $_.Id }
    $texts = $ui | Where-Object { $_.Type -eq 'Text' -and $_.Name } | ForEach-Object { $_.Name }
    $skip = $ui | Where-Object { $_.Id -eq 'SkipButton' } | Select-Object -First 1
    [pscustomobject]@{
        UpNext        = [bool]($ids -contains 'PlayNowButton')
        StillWatching = [bool]($ids -contains 'ContinueButton')
        SkipButton    = if ($skip) { $skip.Name } else { $null }
        Toast         = [bool]($ids -contains 'UndoButton')
        Settings      = [bool]($ids -contains 'CloseSettingsButton')
        Texts         = ($texts -join ' | ')
    }
}

function Find-OffPlayElement([string]$Id) {
    $root = Get-OffPlayRoot
    $cond = New-Object System.Windows.Automation.PropertyCondition($script:AE::AutomationIdProperty, $Id)
    $root.FindFirst($script:Scope::Descendants, $cond)
}

# Presses a button by its x:Name (SkipButton, UndoButton, PlayNowButton, CancelButton,
# ContinueButton, StopButton, SettingsPill, CloseSettingsButton, Mark*Button).
function Invoke-OffPlayButton([string]$Id) {
    $el = Find-OffPlayElement $Id
    if (-not $el) { return $false }
    $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $true
}

function Set-OffPlayToggle([string]$Id, [bool]$On) {
    $el = Find-OffPlayElement $Id
    if (-not $el) { return $false }
    $p = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $want = if ($On) { 'On' } else { 'Off' }
    if ($p.Current.ToggleState.ToString() -ne $want) { $p.Toggle() }
    $true
}

function Set-OffPlayNumber([string]$Id, [double]$Value) {
    $el = Find-OffPlayElement $Id
    if (-not $el) { return $false }
    $el.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue($Value)
    $true
}

# Sends a key press to the embedded mpv window (its own key bindings), without needing focus.
function Send-OffPlayKey([int]$VirtualKey) {
    $root = Get-OffPlayRoot
    $cond = New-Object System.Windows.Automation.PropertyCondition($script:AE::ClassNameProperty, 'mpv')
    $mpv = $root.FindFirst($script:Scope::Descendants, $cond)
    if (-not $mpv) { return $false }
    $h = [IntPtr]$mpv.Current.NativeWindowHandle
    [void][OffPlayQa.Native]::PostMessage($h, 0x0100, [IntPtr]$VirtualKey, [IntPtr]0)
    [void][OffPlayQa.Native]::PostMessage($h, 0x0101, [IntPtr]$VirtualKey, [IntPtr]0)
    $true
}

# Captures the player as the viewer sees it: brings it forward and copies that screen area.
function Save-OffPlayShot([string]$Path, [switch]$PrintWindow) {
    $p = Get-OffPlayProcess
    if (-not $p) { return $false }
    $h = $p.MainWindowHandle
    $r = New-Object OffPlayQa.Native+RECT
    [void][OffPlayQa.Native]::GetWindowRect($h, [ref]$r)
    $w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
    if ($w -le 0 -or $ht -le 0) { return $false }
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        if ($PrintWindow) {
            $hdc = $g.GetHdc()
            [void][OffPlayQa.Native]::PrintWindow($h, $hdc, 2)
            $g.ReleaseHdc($hdc)
        }
        else {
            [void][OffPlayQa.Native]::SetForegroundWindow($h)
            Start-Sleep -Milliseconds 350
            $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($w, $ht)))
        }
        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $g.Dispose(); $bmp.Dispose() }
    $true
}

Export-ModuleMember -Function *-OffPlay*
