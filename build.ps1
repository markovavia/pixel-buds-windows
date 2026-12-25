# Сборка встроенным в Windows компилятором: ничего устанавливать не нужно.
# Name — как программа называется в Windows: в уведомлениях, диспетчере задач и свойствах файла.
# Store — для Microsoft Store: без выхода в интернет и запуска других программ, обновляет её магазин.
param([string]$Out = "$PSScriptRoot\PixelBuds.exe", [string]$Name = 'Pixel Buds for Windows', [switch]$Store)
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$md = "$env:WINDIR\System32\WinMetadata"
$refs = @(
    "$md\Windows.ApplicationModel.winmd", "$md\Windows.Devices.winmd", "$md\Windows.Foundation.winmd", "$md\Windows.Storage.winmd", "$md\Windows.System.winmd",
    "$fw\System.Runtime.dll", "$fw\System.Runtime.WindowsRuntime.dll", "$fw\System.Runtime.InteropServices.WindowsRuntime.dll",
    "$fw\System.Web.Extensions.dll", "$fw\System.Drawing.dll", "$fw\System.Windows.Forms.dll", "$fw\System.Xaml.dll",
    "$fw\WPF\WindowsBase.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\PresentationFramework.dll",
    "$fw\WPF\UIAutomationTypes.dll", "$fw\WPF\UIAutomationProvider.dll"
) | ForEach-Object { "/r:$_" }
$title = [IO.Path]::GetTempFileName()
try {
    Set-Content $title "[assembly: System.Reflection.AssemblyTitle(`"$Name`"), System.Reflection.AssemblyProduct(`"$Name`")]" -Encoding UTF8
    & "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /warn:3 $(if ($Store) { '/define:STORE' }) "/out:$Out" "/win32icon:$PSScriptRoot\src\app.ico" $refs "$PSScriptRoot\src\*.cs" $title
    if ($LASTEXITCODE -ne 0) { throw 'Сборка не удалась' }
}
finally { Remove-Item $title }
"Готово: $Out"
