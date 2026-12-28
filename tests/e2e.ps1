# Drives the published SlideShow.exe on a real Windows desktop. Usage: e2e.ps1 -Exe path -Scenario name
param([string]$Exe, [string]$Scenario)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32")] public static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32")] public static extern bool SetProcessDPIAware();
  [StructLayout(LayoutKind.Sequential)] public struct CI { public int size, flags; public IntPtr cur; public int x, y; }
  [DllImport("user32")] public static extern bool GetCursorInfo(ref CI c);
  public static string Last = "";
  public static bool CursorVisible() { var c = new CI(); c.size = Marshal.SizeOf(typeof(CI)); GetCursorInfo(ref c); Last = c.flags + "/" + c.cur; return c.cur != IntPtr.Zero && c.flags == 1; }
}
'@
[void][W]::SetProcessDPIAware()
$samples = Join-Path $PSScriptRoot 'samples'
$data = Join-Path $env:RUNNER_TEMP "data-$Scenario"
$logFile = Join-Path $data 'log.txt'
$script:failed = 0

function Check($ok, $what) { if ($ok) { "PASS $what" } else { $script:failed++; "FAIL $what" } }
function LogText { if (Test-Path $logFile) { [string](Get-Content $logFile -Raw -Encoding utf8) } else { '' } }
function WaitLog($pattern, $seconds = 30, $count = 1) {
  $end = (Get-Date).AddSeconds($seconds)
  while ((Get-Date) -lt $end) { if ([regex]::Matches((LogText), $pattern).Count -ge $count) { return $true }; Start-Sleep -Milliseconds 100 }
  return $false
}
function Settings($h) { New-Item -ItemType Directory -Force $data | Out-Null; $h | ConvertTo-Json | Set-Content "$data/settings.json" -Encoding utf8 }
function Start-App([string[]]$paths, [switch]$Play) {
  if (Test-Path $logFile) { Remove-Item $logFile }
  $a = @('--data', "`"$data`""); if ($Play) { $a += '--play' }; $a += $paths | % { "`"$_`"" }
  $script:p = Start-Process $Exe -ArgumentList $a -PassThru
}
function Stop-App { $p.Refresh(); if (!$p.HasExited) { [void]$p.CloseMainWindow(); if (!$p.WaitForExit(8000)) { $p.Kill(); Check $false 'app closes normally' } else { Check ($p.ExitCode -eq 0) 'app closes normally' } } }
function Grab { $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $m = [Drawing.Bitmap]::new($b.Width, $b.Height); $g = [Drawing.Graphics]::FromImage($m); $g.CopyFromScreen(0, 0, 0, 0, $m.Size); $g.Dispose(); $m }
function Colours($m) { $s = @{}; for ($x = 5; $x -lt $m.Width; $x += [int]($m.Width / 40)) { for ($y = 5; $y -lt $m.Height; $y += [int]($m.Height / 30)) { $c = $m.GetPixel($x, $y); $s["$($c.R -shr 4),$($c.G -shr 4),$($c.B -shr 4)"] = 1 } }; $s.Count }
function Shot($name) {
  $m = Grab; $t = [Drawing.Bitmap]::new($m, [int]($m.Width * 0.7), [int]($m.Height * 0.7)); $s = [IO.MemoryStream]::new()
  $enc = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | ? MimeType -eq 'image/jpeg'
  $q = [Drawing.Imaging.EncoderParameters]::new(1); $q.Param[0] = [Drawing.Imaging.EncoderParameter]::new([Drawing.Imaging.Encoder]::Quality, [long]60)
  $t.Save($s, $enc, $q); Write-Host "@@IMG $name $([Convert]::ToBase64String($s.ToArray()))"
}
function Keys($k) { $p.Refresh(); [void][W]::SetForegroundWindow($p.MainWindowHandle); Start-Sleep -Milliseconds 150; [Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 250 }
function Element($name, $root = $null) {
  $cond = [Windows.Automation.AndCondition]::new(
    [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $name),
    [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id))
  for ($i = 0; $i -lt 30; $i++) { $e = [Windows.Automation.AutomationElement]::RootElement.FindFirst('Descendants', $cond); if ($e) { return $e }; Start-Sleep -Milliseconds 200 }
  throw "element '$name' not found"
}
function Wiggle { [void][W]::SetCursorPos(500, 300); Start-Sleep -Milliseconds 300; [void][W]::SetCursorPos((Get-Random -Min 505 -Max 560), 310); Nudge }
# A relative move wakes the pointer that Windows suppresses while no mouse is attached
function Nudge { [W]::mouse_event(1, 2, 1, 0, 0); Start-Sleep -Milliseconds 300 }
function Tap { [W]::mouse_event(2, 0, 0, 0, 0); [W]::mouse_event(4, 0, 0, 0, 0) }
function Click($name) { (Element $name).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 300 }
[void][W]::SetCursorPos(3, 3)

try { switch ($Scenario) {
  'formats' {
    Settings @{ ImageSeconds = 1; Transition = 'Fade'; Repeat = $false }
    $files = Get-ChildItem "$samples/media", "$samples/한글 폴더" -File
    Start-App @("$samples\media", "$samples\한글 폴더") -Play
    $seen = @{}
    while (!$p.HasExited -and !(WaitLog 'show-closed' 0.5) -and ((Get-Date) - $p.StartTime).TotalSeconds -lt 150) {
      $last = [regex]::Matches((LogText), 'slide \d+ (\w+) (.+)') | Select-Object -Last 1
      if ($last) { $n = $last.Groups[2].Value.Trim(); $m = Grab; $c = Colours $m; $m.Dispose(); if ($c -gt [int]$seen[$n]) { $seen[$n] = $c } }
      if ($n -in 'v05.wmv', 'i08.heic', 'v13_hevc10.mp4' -and !$seen["shot$n"] -and $c -gt 10) { $seen["shot$n"] = 1; Shot $n }
    }
    $log = LogText
    Check ($log -match 'show-end') 'reached the end'
    Check ($log -notmatch 'skip|failed|error|stalled') 'nothing skipped'
    foreach ($f in $files) { Check ([int]$seen[$f.Name] -ge 3) "visible on screen: $($f.Name) (colours $($seen[$f.Name]))" }
    $frames = [regex]::Matches($log, 'frames=(\d+)') | % { [int]$_.Groups[1].Value }
    Check (($frames | ? { $_ -gt 20 }).Count -eq ($files | ? Name -match '^(v|가)').Count) "video frames: $frames"
    Start-Sleep 1; Stop-App
  }
  'controls' {
    Wiggle; [void][W]::CursorVisible(); "desktop cursor $([W]::Last)"
    Settings @{ ImageSeconds = 60; Transition = 'Slide'; Repeat = $true }
    Start-App @("$samples\media\i01.jpg", "$samples\media\i02.png", "$samples\media\v01.mp4", "$samples\media\i06.webp") -Play
    Check (WaitLog 'slide 0 Image') 'first slide'
    Start-Sleep 1
    Check (![W]::CursorVisible()) "cursor hidden $([W]::Last)"
    Keys '{RIGHT}'; Check (WaitLog 'slide 1 Image' 5) 'right key'
    Keys '{LEFT}'; Check (WaitLog 'slide 0 Image' 5 2) 'left key'
    Keys '{LEFT}'; Check (WaitLog 'slide 3 Image' 5) 'left wraps to last'
    Keys '{LEFT}'; Check (WaitLog 'video-playing' 10) 'video by key'
    Start-Sleep -Milliseconds 600; Keys ' '; Check (WaitLog 'pause' 5) 'space pauses video'
    Start-Sleep 5; Check ([regex]::Matches((LogText), 'slide 3').Count -eq 1) 'paused video does not advance'
    $a = Grab; Start-Sleep 1; $b = Grab; $same = $true
    for ($x = 10; $x -lt $a.Width; $x += 37) { for ($y = 10; $y -lt $a.Height * 0.8; $y += 37) { if ($a.GetPixel($x, $y) -ne $b.GetPixel($x, $y)) { $same = $false } } }
    Check $same 'paused picture is still'
    Wiggle
    Shot 'controls-over-video'
    Check ([W]::CursorVisible()) "cursor returns on movement $([W]::Last)"
    Tap; Check (WaitLog 'resume' 5) 'click on video resumes'
    Tap; Check (WaitLog 'pause' 5 2) 'click on video pauses'
    Start-Sleep 4; Check (![W]::CursorVisible()) 'cursor hides again over video'
    Wiggle; Click '일시정지'; Check (WaitLog 'resume' 5 2) 'pause button resumes'
    Check (WaitLog 'slide 3 Image' 10 2) 'video advances to next slide'
    Wiggle; Click '다음'; Check (WaitLog 'slide 0 Image' 5 3) 'next button'
    Tap; Check (WaitLog 'pause' 5 3) 'click on picture pauses'
    Click '음소거'; [void][W]::SetCursorPos(3, 3)
    Keys '{ESC}'; Check (WaitLog 'show-closed' 8) 'escape closes show'
    Start-Sleep 1; Stop-App
    Check ((Get-Content "$data/settings.json" -Raw | ConvertFrom-Json).Muted) 'mute remembered'
  }
  'broken' {
    Settings @{ ImageSeconds = 1; Transition = 'Zoom'; Repeat = $false }
    Start-App @("$samples\bad", "$samples\media\i01.jpg") -Play
    Check (WaitLog 'show-closed' 60) 'show survives broken files'
    $log = LogText
    foreach ($n in 'broken.jpg', 'broken.mp4', 'empty.png', 'empty.avi') { Check ($log -match "skip $([regex]::Escape($n))") "skipped $n" }
    Check ($log -match 'slide \d Image i01.jpg') 'good file still shown'
    Start-Sleep 1; Shot 'after-broken'; Stop-App
    Settings @{ ImageSeconds = 1; Repeat = $true }
    Start-App @("$samples\bad\broken.jpg", "$samples\bad\empty.avi") -Play
    Check (WaitLog 'show-closed' 40) 'only broken files: show ends instead of looping'
    Stop-App
  }
  'library' {
    Settings @{ ImageSeconds = 1; Transition = 'Fade'; Repeat = $true; MusicVolume = 50 }
    $many = Join-Path $env:RUNNER_TEMP '사진 천장'; New-Item -ItemType Directory -Force $many | Out-Null
    1..1000 | % { Copy-Item "$samples/media/i0$(1 + $_ % 2).$(@('jpg','png')[$_ % 2])" "$many/$_.$(@('jpg','png')[$_ % 2])" }
    Start-App @("$samples\media", $many)
    Check (WaitLog 'ready items=1024' 20) "1,024 items loaded in $([int]((Get-Date) - $p.StartTime).TotalMilliseconds) ms"
    Start-Sleep 12; Keys ''; Shot 'library'
    Click '날짜순'; Click '이름순'; Start-Sleep 1; Shot 'library-sorted'
    $item = (Element '재생 목록').FindFirst('Children', [Windows.Automation.Condition]::TrueCondition)
    $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Click '▼ 아래로'; Click '▼ 아래로'; Click '▲ 위로'; Click '삭제'
    Stop-App
    $list = Get-Content "$data/last.slideshow" -Raw -Encoding utf8 | ConvertFrom-Json
    Check ($list.items.Count -eq 1023 -or $list.Items.Count -eq 1023) 'one item removed and list saved'
    # Reopen with music added to the saved list
    $list.Music = @('mp3', 'wav', 'flac', 'm4a' | % { @{ Path = "$samples\music\m.$_"; Relative = $null } })
    $list.Items = @($list.Items | Select-Object -First 5) + @(@{ Path = "$samples\media\v01.mp4"; Relative = $null })
    $list | ConvertTo-Json -Depth 5 | Set-Content "$data/last.slideshow" -Encoding utf8
    Start-App @()
    Check (WaitLog 'ready items=[56]' 15) 'previous list restored'
    Start-Sleep 1; Keys '{F5}'
    Check (WaitLog 'show-start' 5) 'F5 starts show'
    foreach ($e in 'mp3', 'wav', 'flac', 'm4a') { Check (WaitLog "music m.$e" 15) "music $e" }
    Check (WaitLog 'music m.mp3' 15 2) 'music loops'
    Keys '{ESC}'; Check (WaitLog 'show-closed' 8) 'closed'
    Start-Sleep 1; Stop-App
  }
  'endurance' {
    Settings @{ ImageSeconds = 1; Transition = 'Zoom'; Repeat = $true; Shuffle = $true }
    Start-App @("$samples\media") -Play
    Check (WaitLog 'slide \d' 60 12) 'warm-up'; $p.Refresh()
    $m0 = $p.PrivateMemorySize64; $h0 = $p.HandleCount
    1..12 | % { Start-Sleep 20; $p.Refresh(); if (!$p.HasExited) { "memory $([int]($p.PrivateMemorySize64 / 1MB)) MB handles $($p.HandleCount) slides $([regex]::Matches((LogText), 'slide \d').Count)" } }
    Check (!$p.HasExited) 'still running'
    # Hammer navigation: loads, fades and video start/stop are interrupted at random points
    1..60 | % { [Windows.Forms.SendKeys]::SendWait(@('{RIGHT}', '{RIGHT}', '{LEFT}')[$_ % 3]); Start-Sleep -Milliseconds (Get-Random -Max 250) }
    $n = [regex]::Matches((LogText), 'slide \d').Count
    Check (WaitLog 'slide \d' 20 ($n + 4)) 'keeps playing after rapid keys'
    Start-Sleep 5; $p.Refresh()
    Check ($p.PrivateMemorySize64 -lt $m0 + 250MB) "memory $([int]($m0/1MB)) -> $([int]($p.PrivateMemorySize64/1MB)) MB"
    Check ($p.HandleCount -lt $h0 + 300) "handles $h0 -> $($p.HandleCount)"
    Check ((LogText) -notmatch 'skip|error|stalled|timeout|fatal') 'no errors'
    Keys '{ESC}'; Check (WaitLog 'show-closed' 8) 'closed'
    Start-Sleep 1; Stop-App
  }
} } catch { $script:failed++; "FAIL exception: $_ $($_.ScriptStackTrace)"; Shot 'exception' }
if ($p -and !$p.HasExited) { $p.Kill() }
Check ((LogText) -notmatch 'fatal|ui-error|task-error') 'no unhandled errors'
if ($script:failed) { '---- app log'; LogText; exit 1 }
