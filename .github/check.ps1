# Самопроверка на GitHub: разделы идут одновременно, каждый в своём процессе.
# С -Package всё то же происходит внутри установленного пакета Microsoft Store. На своём компьютере так не запускайте:
# пакет подписывается одноразовым сертификатом, и Windows начинает ему доверять.
param([string]$Package)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path $PSScriptRoot
$dir = Join-Path $(if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }) "check-$(Get-Random)"
New-Item -ItemType Directory $dir | Out-Null

if ($Package) {
    $id = Import-PowerShellDataFile "$root\store\identity.psd1"
    $cert = New-SelfSignedCertificate -Type Custom -Subject $id.Publisher -KeyUsage DigitalSignature -CertStoreLocation Cert:\CurrentUser\My -TextExtension '2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}'
    Export-Certificate -Cert $cert -FilePath "$dir\test.cer" | Out-Null
    Import-Certificate -FilePath "$dir\test.cer" -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
    Copy-Item $Package "$dir\test.msix"
    $sign = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" | Select-Object -Last 1
    & $sign.FullName sign /fd SHA256 /sha1 $cert.Thumbprint "$dir\test.msix"
    if ($LASTEXITCODE -ne 0) { throw 'Пакет не подписан' }
    Add-AppxPackage "$dir\test.msix"
    $family = (Get-AppxPackage $id.Name).PackageFamilyName
    Add-Type @'
using System;
using System.Runtime.InteropServices;
[ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IActivation { void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string app, [MarshalAs(UnmanagedType.LPWStr)] string line, int options, out int process); }
[ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] class Activation { }
public static class Packaged { public static int Start(string app, string line) { int p; ((IActivation)new Activation()).ActivateApplication(app, line, 0, out p); return p; } }
'@
    $start = { param($line) [Packaged]::Start("$family!App", $line) }
}
else { $start = { param($line) if ($line) { (Start-Process "$root\PixelBuds.exe" $line -PassThru).Id } else { (Start-Process "$root\PixelBuds.exe" -PassThru).Id } } }

$parts = 1..4 + 6..11        # пятому разделу нужен Bluetooth, а на GitHub его нет
foreach ($n in $parts) { & $start "--selftest `"$dir\$n.txt`" $n" | Out-Null }
$end = (Get-Date).AddMinutes(4)
while (($parts | Where-Object { -not (Test-Path "$dir\$_.txt") }) -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 500 }
Start-Sleep 1
$bad = 0
foreach ($n in $parts) {
    if (-not (Test-Path "$dir\$n.txt")) { "раздел $n не закончил"; $bad++; continue }
    $said = Get-Content "$dir\$n.txt" -Encoding UTF8
    $said
    $bad += @($said -like 'FAIL*').Count
}
if ($bad) { throw "Ошибок: $bad" }
if (-not $env:CI) { return }        # дальше — настоящий запуск, он для одноразового компьютера GitHub

# Программа открывает окно, показывает пример, хранит настройки где положено, открывает параметры Windows и включает автозапуск.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$desk = [Windows.Automation.AutomationElement]::RootElement
function Get-Text([string]$Name) { $desk.FindFirst('Descendants', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), $Name)) }
function Find-Text([string]$Name) {
    foreach ($try in 1..40) { $e = Get-Text $Name; if ($e) { return $e }; Start-Sleep -Milliseconds 250 }
    $mine = $desk.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $app))
    throw "На экране нет «$Name», есть: $(($mine | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' | ')"
}
function Push-Row([string]$Name) {
    # Только то, что нажимается: так же, как кнопка, может называться чужое окно.
    $a = [Windows.Automation.AutomationElement]
    $what = New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $a::NameProperty, $Name), (New-Object Windows.Automation.PropertyCondition $a::IsInvokePatternAvailableProperty, $true), (New-Object Windows.Automation.PropertyCondition $a::IsEnabledProperty, $true)
    foreach ($try in 1..40) {
        $e = $desk.FindFirst('Descendants', $what)
        if ($e) { $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); "нажал: $Name"; return }
        Start-Sleep -Milliseconds 250
    }
    Find-Text $Name | Out-Null      # расскажет, что на экране есть
    throw "«$Name» не нажимается"
}
function Test-Startup { (Get-ItemProperty "HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\$family\Autostart" -ErrorAction SilentlyContinue).State -eq 2 }
$log = if ($Package) { "$env:LOCALAPPDATA\Packages\$family\LocalState\log.txt" } else { "$env:LOCALAPPDATA\PixelBudsPC\log.txt" }
Remove-Item $log
Get-Process SystemSettings -ErrorAction SilentlyContinue | Stop-Process -Force
$app = & $start ''
try {
    # При первом запуске программа спрашивает: обычная — установить ли её, а из магазина — включить ли автозапуск.
    if (-not $Package) { Push-Row "Don’t install" }
    else {
        Find-Text 'Turn on startup' | Out-Null
        if (Test-Startup) { throw 'Автозапуск включился без спроса' }
        Push-Row 'Turn on startup'
    }
    Push-Row 'PC connection'
    Push-Row 'See a demo'
    "на экране: $((Find-Text 'Demo: no earbuds connected').Current.Name)"
    & $start '' | Out-Null          # второй запуск открывает окно первой копии
    foreach ($try in 1..40) { if (-not (Get-Text 'Demo: no earbuds connected')) { break }; Start-Sleep -Milliseconds 250 }     # пример закрывается
    Push-Row 'PC connection'
    Push-Row 'Turn on'
    foreach ($try in 1..40) { if (Get-Process SystemSettings -ErrorAction SilentlyContinue) { break }; Start-Sleep -Milliseconds 250 }
    if (-not (Get-Process SystemSettings -ErrorAction SilentlyContinue)) { throw 'Параметры Windows не открылись' }
    'параметры Windows открылись'
}
finally { Get-Content $log -Encoding UTF8 }
Stop-Process -Id $app
$on = if ($Package) { Test-Startup } else { (Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Run).PSObject.Properties.Value -contains "`"$root\PixelBuds.exe`" --tray" }
if (-not $on) { throw 'Автозапуск не включился' }
'автозапуск включён'
if (-not $Package) { & "$PSScriptRoot\install.ps1"; return }

# Та же проверка, что в самом магазине: Windows App Certification Kit.
Get-AppxPackage $id.Name | Remove-AppxPackage
$kit = "${env:ProgramFiles(x86)}\Windows Kits\10\App Certification Kit\appcert.exe"
& $kit reset | Out-Null
& $kit test -appxpackagepath "$dir\test.msix" -reportoutputpath "$dir\store.xml" | Out-Null
$tests = ([xml](Get-Content "$dir\store.xml" -Encoding UTF8)).REPORT.REQUIREMENTS.REQUIREMENT.TEST
"проверка магазина, пунктов: $($tests.Count)"
$tests | Where-Object { $_.RESULT.InnerText -ne 'PASS' } | ForEach-Object { "$($_.RESULT.InnerText): $($_.NAME)"; $_.MESSAGES.MESSAGE | ForEach-Object { "      $($_.TEXT)" } }
if (-not $tests -or ($tests | Where-Object { $_.RESULT.InnerText -eq 'FAIL' -and $_.OPTIONAL -eq 'FALSE' })) { throw 'Пакет не прошёл проверку магазина' }
