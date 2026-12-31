Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$p = Get-Process Moss.Native -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) {
  $exe = 'C:\Users\gahzi\Desktop\MOSSStudioLocal-main\MOSSStudioLocal-main\native-wpf\Moss.Native\bin\x64\Research\net8.0-windows\win-x64\Moss.Native.exe'
  $env:MOSS_DATA_DIR = 'C:\Users\gahzi\Desktop\MOSSStudioLocal-main\MOSSStudioLocal-main\work\syscheck-datadir'
  $p = Start-Process -FilePath $exe -PassThru
  Start-Sleep -Seconds 12
}
Write-Host ("PID=" + $p.Id + " ALIVE=" + (-not $p.HasExited))
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
# open Help menu
$menu = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Help')))
if ($menu) {
  try { $menu.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand() } catch {}
  Start-Sleep -Milliseconds 800
  $item = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'System Check…')))
  if (-not $item) {
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($el in $all) { if ($el.Current.Name -match 'System Check') { $item = $el; break } }
  }
  if ($item) { $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } else { Write-Host "SYSCHECK_MENUITEM_NOTFOUND" }
} else { Write-Host "HELP_MENU_NOTFOUND" }
Start-Sleep -Seconds 6
$root = [System.Windows.Automation.AutomationElement]::FromHandle((Get-Process -Id $p.Id).MainWindowHandle)
$all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
$report = $null
foreach ($el in $all) {
  $c = $el.Current
  if ($c.ControlType.ProgrammaticName -eq 'ControlType.Edit' -and $c.Name -eq '' -and $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)) {
    $val = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($val -match 'System Check') { $report = $val }
  }
  if ($c.AutomationId -eq 'QuickSetupButton') { Write-Host "QUICKSETUP_BUTTON_FOUND" }
  if ($c.Name -match 'Model compatibility' -or $c.Name -match 'Quick Setup') { Write-Host ("TEXT: " + $c.Name) }
}
if ($report) {
  Write-Host "--- REPORT START ---"
  Write-Host $report
  Write-Host "--- REPORT END ---"
} else { Write-Host "REPORT_TEXT_NOT_FOUND" }
Write-Host ("MANIFEST_EXISTS=" + (Test-Path 'C:\Users\gahzi\Desktop\MOSSStudioLocal-main\MOSSStudioLocal-main\work\syscheck-datadir\model-requirements.json'))
$p.Id | Out-File 'work/syscheck_pid.txt' -Encoding ascii