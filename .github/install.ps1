# Настоящие установка, обновление, замена и удаление. Только для одноразового компьютера GitHub: запускает check.ps1 и пользуется его функциями.
if (-not $env:CI) { throw 'Только на GitHub' }
$there = "$env:LOCALAPPDATA\Programs\PixelBudsPC"
$exe = "$there\PixelBuds.exe"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PixelBudsPC'
$run = { (Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Run).PixelBudsPC }
$link = "$([Environment]::GetFolderPath('Programs'))\$((Get-Item "$root\PixelBuds.exe").VersionInfo.FileDescription).lnk"
function Assert([string]$What, $Is) { if (-not $Is) { throw "Не так: $What" }; "верно: $What" }
function Wait-For([string]$What, [scriptblock]$Is) { foreach ($try in 1..80) { if (& $Is) { "верно: $What"; return }; Start-Sleep -Milliseconds 250 }; throw "Не дождались: $What" }
function Get-Running { @(Get-Process PixelBuds -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) }

# Две версии новее нынешней: одну отдаст сервер, другую «скачает» человек.
foreach ($v in '9.8.0', '9.9.0') {
    New-Item -ItemType Directory "$dir\$v" | Out-Null
    Copy-Item "$root\src", "$root\build.ps1" "$dir\$v" -Recurse
    $p = "$dir\$v\src\Program.cs"
    [IO.File]::WriteAllText($p, ([IO.File]::ReadAllText($p) -replace '(Assembly(File)?Version\(")[\d.]+', "`${1}$v.0"))
    & "$dir\$v\build.ps1" | Out-Null
    Assert "собрана версия $v" ((Get-Item "$dir\$v\PixelBuds.exe").VersionInfo.FileVersion -like "$v*")
}
$sha = (Get-FileHash "$dir\9.8.0\PixelBuds.exe").Hash.ToLower()
$reply = "{`"tag_name`":`"v9.8.0`",`"assets`":[{`"name`":`"PixelBuds.exe`",`"browser_download_url`":`"http://127.0.0.1:8765/file`",`"digest`":`"sha256:$sha`"}]}"
$server = Start-Job -ArgumentList $reply, "$dir\9.8.0\PixelBuds.exe" {
    param($reply, $file)
    $h = New-Object Net.HttpListener; $h.Prefixes.Add('http://127.0.0.1:8765/'); $h.Start()
    while ($true) {
        $c = $h.GetContext()
        $b = if ($c.Request.RawUrl -eq '/file') { [IO.File]::ReadAllBytes($file) } else { [Text.Encoding]::UTF8.GetBytes($reply) }
        $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close()
        "$($c.Request.RawUrl) $($c.Request.UserAgent)"
    }
}
$env:PIXELBUDS_UPDATES = 'http://127.0.0.1:8765/latest'

Get-Process SystemSettings -ErrorAction SilentlyContinue | Stop-Process -Force        # в их окне те же слова
try {
    $app = & $start ''
    Push-Row 'Settings'
    Push-Row 'Install on this PC'
    Push-Row 'Install'
    Wait-For 'работает установленная копия' { (Get-Running).Count -eq 1 }
    $app = (Get-Running)[0].Id
    Find-Text 'Settings' | Out-Null
    Assert 'файл такой же' ((Get-FileHash $exe).Hash -eq (Get-FileHash "$root\PixelBuds.exe").Hash)
    Assert 'ярлык в меню «Пуск»' (Test-Path $link)
    Assert 'есть в списке программ' ((Get-ItemProperty $key).UninstallString -eq "`"$exe`" --uninstall")
    Wait-For 'автозапуск ведёт на установленную' { (& $run) -eq "`"$exe`" --tray" }

    Push-Row 'Settings'
    Push-Row 'Check'
    Push-Row 'Update'
    Wait-For 'установлена версия 9.8.0' { (Get-Item $exe).VersionInfo.FileVersion -like '9.8.0*' }
    Wait-For 'обновлённая копия работает, прежний файл убран' { (Get-Running).Count -eq 1 -and -not (Test-Path "$exe.old") -and (Get-Running)[0].Id -ne $app }
    $app = (Get-Running)[0].Id
    Wait-For 'в списке программ новая версия' { (Get-ItemProperty $key).DisplayVersion -eq '9.8.0' }
    Find-Text 'Settings' | Out-Null
    Receive-Job $server

    $old = Start-Process "$root\PixelBuds.exe" -PassThru
    Assert 'старый файл уступает установленной программе' ($old.WaitForExit(15000))
    Assert 'и не заменяет её' ((Get-Item $exe).VersionInfo.FileVersion -like '9.8.0*')
    Start-Process "$dir\9.9.0\PixelBuds.exe"
    Wait-For 'новый файл заменил установленную программу' { (Get-Item $exe).VersionInfo.FileVersion -like '9.9.0*' -and (Get-Running).Count -eq 1 -and (Get-Running)[0].Id -ne $app }
    $app = (Get-Running)[0].Id
    Find-Text 'Settings' | Out-Null

    $gone = Start-Process $exe '--uninstall --quiet' -PassThru
    Assert 'удаление закончилось' ($gone.WaitForExit(20000) -and $gone.ExitCode -eq 0)
    Assert 'программа закрылась' ((Get-Running).Count -eq 0 -and -not (Get-Process -Id $app -ErrorAction SilentlyContinue))
    $rest = @($there, "$env:LOCALAPPDATA\PixelBudsPC", $link, $key | Where-Object { Test-Path $_ }) + @(& $run | Where-Object { $_ })
    $rest | ForEach-Object { "осталось: $_"; if (Test-Path $_ -PathType Container) { Get-ChildItem $_ -Recurse -Force | ForEach-Object { "   $_" } } }
    Assert 'не осталось ни файлов, ни настроек, ни записей' (-not $rest)
}
finally {
    if (Test-Path "$env:LOCALAPPDATA\PixelBudsPC\log.txt") { Get-Content "$env:LOCALAPPDATA\PixelBudsPC\log.txt" -Encoding UTF8 }
    Stop-Job $server
}
