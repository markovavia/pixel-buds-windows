# Собирает пакет для Microsoft Store. Нужен Windows SDK: на GitHub он есть, поэтому там пакет собирается сам (.github/workflows/build.yml).
# Подписывать пакет не надо: это делает магазин.
param([string]$Out = "$PSScriptRoot\..\PixelBuds.msix")
$ErrorActionPreference = 'Stop'
$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" -ErrorAction SilentlyContinue | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
if (-not $sdk) { throw 'Не найден Windows SDK' }
function Invoke-Kit([string]$Tool) {
    $ErrorActionPreference = 'Continue'     # предупреждение — ещё не ошибка, судим по коду завершения
    $said = & (Join-Path $sdk.DirectoryName $Tool) $args 2>&1
    if ($LASTEXITCODE -ne 0) { throw "$Tool`: $($said -join "`n")" }
}

$id = Import-PowerShellDataFile "$PSScriptRoot\identity.psd1"
$work = Join-Path ([IO.Path]::GetTempPath()) "store-$([Guid]::NewGuid())"
$box = "$work\box"
New-Item -ItemType Directory $box | Out-Null
try {
    & "$PSScriptRoot\..\build.ps1" -Out "$box\PixelBuds.exe" -Name $id.DisplayName -Store
    $p = Start-Process "$box\PixelBuds.exe" -ArgumentList '--logos', "`"$box\Images`"" -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw 'Логотипы не нарисованы' }
    Copy-Item "$PSScriptRoot\Strings" $box -Recurse
    Copy-Item "$PSScriptRoot\..\LICENSE", "$PSScriptRoot\..\THIRD-PARTY-NOTICES.md", "$PSScriptRoot\..\src\Symbols-LICENSE.txt" $box

    $x = New-Object Xml.XmlDocument
    $x.Load("$PSScriptRoot\AppxManifest.xml")
    $m = $x.Package
    $m.Identity.Name = $id.Name
    $m.Identity.Publisher = $id.Publisher
    $m.Identity.Version = (Get-Item "$box\PixelBuds.exe").VersionInfo.FileVersion
    $m.Properties['DisplayName'].InnerText = $id.DisplayName
    $m.Properties['PublisherDisplayName'].InnerText = $id.PublisherDisplayName
    $app = $m.Applications.Application
    $app.VisualElements.DisplayName = $id.DisplayName
    $app.Extensions.Extension.StartupTask.DisplayName = $id.DisplayName
    $x.Save("$box\AppxManifest.xml")

    # Указатель ресурсов: по нему Windows выбирает язык и размер значка. Всё остаётся в одном пакете.
    Invoke-Kit makepri.exe createconfig /cf "$work\pri.xml" /dq en-US /o
    $c = New-Object Xml.XmlDocument
    $c.Load("$work\pri.xml")
    $c.resources.RemoveChild($c.resources['packaging']) | Out-Null
    $c.Save("$work\pri.xml")
    Invoke-Kit makepri.exe new /pr $box /cf "$work\pri.xml" /mn "$box\AppxManifest.xml" /of "$box\resources.pri" /o
    Remove-Item "$box\Strings" -Recurse
    Invoke-Kit makeappx.exe pack /d $box /p $Out /o
}
finally { Remove-Item $work -Recurse -Force }
"Готово: $((Get-Item $Out).FullName), $($id.DisplayName) $($m.Identity.Version)"
