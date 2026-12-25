# Сборка встроенным в Windows компилятором: ничего устанавливать не нужно.
param([string]$Out = "$PSScriptRoot\PixelBuds.exe")
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$md = "$env:WINDIR\System32\WinMetadata"
$refs = @(
    "$md\Windows.Devices.winmd", "$md\Windows.Foundation.winmd", "$md\Windows.Storage.winmd",
    "$fw\System.Runtime.dll", "$fw\System.Runtime.WindowsRuntime.dll", "$fw\System.Runtime.InteropServices.WindowsRuntime.dll",
    "$fw\System.Drawing.dll", "$fw\System.Windows.Forms.dll", "$fw\System.Xaml.dll",
    "$fw\WPF\WindowsBase.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\PresentationFramework.dll",
    "$fw\WPF\UIAutomationTypes.dll", "$fw\WPF\UIAutomationProvider.dll"
) | ForEach-Object { "/r:$_" }
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /warn:3 "/out:$Out" "/win32icon:$PSScriptRoot\src\app.ico" $refs "$PSScriptRoot\src\*.cs"
if ($LASTEXITCODE -ne 0) { throw 'Сборка не удалась' }
"Готово: $Out"
