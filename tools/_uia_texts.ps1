param([string]$OutPath)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
function ToI32([double]$v) {
  if ([double]::IsNaN($v) -or [double]::IsInfinity($v)) { return 0 }
  if ($v -gt 2147483647) { return 0 }
  if ($v -lt -2147483648) { return 0 }
  return [int]$v
}
function Save($obj) {
  $json = $obj | ConvertTo-Json -Depth 5 -Compress
  [System.IO.File]::WriteAllText($OutPath, $json, (New-Object System.Text.UTF8Encoding($false)))
}
$proc = Get-Process FileRouter -ErrorAction SilentlyContinue
if (-not $proc) { Save @{ win = $null; items = @(); popups = @() }; exit 0 }
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc[0].Id)
$root = [System.Windows.Automation.AutomationElement]::RootElement
$wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
# 主窗口的判定：按窗口标题（WinForms 的 Form.Text）找，**不要**按类名找 ——
# 主窗体、右键菜单（ToolStripDropDown）、内嵌页全都是 WindowsForms10.Window.8.*，
# 按类名会把弹出菜单也当成主窗口（或者把弹出菜单全过滤掉，读不到菜单项）。
$win = $null
foreach ($w in $wins) {
  try {
    $nm = $w.Current.Name
    if (-not [string]::IsNullOrWhiteSpace($nm) -and $nm -like "*文件路由*") { $win = $w }
  } catch { }
}
if ($win -eq $null) {
  # 兜底：取面积最大的顶层窗口（主窗体一定比弹出菜单 / 提示框大得多）
  $best = -1.0
  foreach ($w in $wins) {
    try {
      $rr = $w.Current.BoundingRectangle
      $a = [double]$rr.Width * [double]$rr.Height
      if ($a -gt $best) { $best = $a; $win = $w }
    } catch { }
  }
}
if ($win -eq $null) { Save @{ win = $null; items = @(); popups = @() }; exit 0 }
$mainHandle = $win.Current.NativeWindowHandle
$list = New-Object System.Collections.ArrayList
$all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
foreach ($e in $all) {
  try {
    $n = $e.Current.Name
    if ([string]::IsNullOrWhiteSpace($n)) { continue }
    $r = $e.Current.BoundingRectangle
    [void]$list.Add((New-Object PSObject -Property @{
      name = $n; type = $e.Current.ControlType.ProgrammaticName; cls = $e.Current.ClassName
      left = (ToI32 $r.Left); top = (ToI32 $r.Top); w = (ToI32 $r.Width); h = (ToI32 $r.Height)
    }))
  } catch { }
}
# 弹出窗口（右键菜单 / ToolStripDropDown / 浮动提示）：它们是**独立的顶层窗口**，
# 不在主窗口的子树里，必须单独扫一遍，否则读不到菜单项文字。
# 这里只按「不是主窗口」排除，不再按类名过滤（见上面的说明）。
$popups = New-Object System.Collections.ArrayList
foreach ($w in $wins) {
  try {
    if ($w.Current.NativeWindowHandle -eq $mainHandle) { continue }
    if ($w.Current.IsOffscreen) { continue }
    $pa = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $pa) {
      try {
        $n2 = $e.Current.Name
        if ([string]::IsNullOrWhiteSpace($n2)) { continue }
        $r2 = $e.Current.BoundingRectangle
        [void]$popups.Add((New-Object PSObject -Property @{
          name = $n2; type = $e.Current.ControlType.ProgrammaticName; cls = $e.Current.ClassName
          left = (ToI32 $r2.Left); top = (ToI32 $r2.Top); w = (ToI32 $r2.Width); h = (ToI32 $r2.Height)
        }))
      } catch { }
    }
  } catch { }
}
$wr = $win.Current.BoundingRectangle
Save @{ win = @{ left = (ToI32 $wr.Left); top = (ToI32 $wr.Top); w = (ToI32 $wr.Width); h = (ToI32 $wr.Height) }
       items = @($list); popups = @($popups) }
