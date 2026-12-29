# Load the desktop build without starting Avalonia. Background callbacks cannot use a PowerShell runspace.
param([Parameter(Mandatory)][string]$Desktop)
$ErrorActionPreference = 'Stop'
$enginePath = Join-Path $Desktop 'JimmCL.Multiplayer.dll'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $enginePath).Path)
$adapter = $assembly.GetType('JimmCL.Desktop.Multiplayer.Engine.DesktopAdapter', $true)
$locale = [Globalization.CultureInfo]::GetCultureInfo('zh-CN')
$language = [Delegate]::CreateDelegate([Func[string]], $locale, $locale.GetType().GetMethod('get_Name'))
$adapter.GetProperty('Language').SetValue($null, $language)
return $assembly
