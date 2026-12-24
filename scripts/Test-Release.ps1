# SPDX-License-Identifier: GPL-2.0-only
# Copyright (C) 2026 UroborosCompany
#
# Проверяет готовые установщик и портативную версию: ставит, запускает, удаляет.
# Запуск из корня проекта после сборки: pwsh scripts/Test-Release.ps1

$ErrorActionPreference = 'Stop'
$release = Join-Path (Split-Path $PSScriptRoot) 'artifacts/release'
$work = Join-Path ([IO.Path]::GetTempPath()) "UMC проверка $([Guid]::NewGuid().ToString('N').Substring(0, 8))"
$settings = Join-Path $env:APPDATA 'UrosMovieCore'
if (Test-Path $settings) {
    throw "Проверка меняет настройки программы, а они уже есть: $settings. Запускайте её на чистой системе."
}

# .NET на сервере сборки установлен, а у пользователя его может не быть: прячем его от программы.
$env:DOTNET_ROOT = Join-Path $work 'нет'
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:UMC_FFMPEG_DIR = $null
$env:PATH = "$env:SystemRoot\System32;$env:SystemRoot"

function Test-App([string] $folder, [string] $data) {
    foreach ($tool in 'ffmpeg', 'ffprobe') {
        $lines = & "$folder/ffmpeg/$tool.exe" -version
        if ($LASTEXITCODE -ne 0) { throw "$tool не запустился: код $LASTEXITCODE" }
        Write-Host $lines[0]
    }

    $watch = [Diagnostics.Stopwatch]::StartNew()
    $app = Start-Process "$folder/UMC.exe" -PassThru
    try {
        while ($app.MainWindowTitle -ne 'UrosMovieCore') {
            if ($app.HasExited) { throw "UMC закрылась сама: код $($app.ExitCode)" }
            if ($watch.Elapsed.TotalSeconds -gt 60) { throw 'Окно UMC не появилось за минуту' }
            Start-Sleep -Milliseconds 50
            $app.Refresh()
        }

        Write-Host "Окно открылось за $($watch.ElapsedMilliseconds) мс"
        # За это время программа проверит видеокарты.
        Start-Sleep -Seconds 10
        $app.Refresh()
        if ($app.HasExited) { throw "UMC закрылась сама: код $($app.ExitCode)" }
        if (-not $app.CloseMainWindow() -or -not $app.WaitForExit(15000)) { throw 'UMC не закрылась' }
    }
    finally {
        if (-not $app.HasExited) { $app.Kill($true) }
        if (Test-Path "$data/errors.log") { Get-Content "$data/errors.log" | Write-Host }
    }

    if (Test-Path "$data/errors.log") { throw 'В журнале есть ошибки' }
}

# В аргументах <номер> – номер процесса прежней версии.
# Обновление так, как его запускает сама программа: она ещё открыта, новая версия ждёт её закрытия и открывает программу снова.
function Test-Update([string] $folder, [string] $file, [string[]] $arguments, [scriptblock] $prepare = {}) {
    # Файл прежнего FFmpeg: после обновления его быть не должно.
    Set-Content "$folder/ffmpeg/прежний.txt" 'прежний'
    $old = Start-Process "$folder/UMC.exe" -PassThru
    Start-Sleep -Seconds 8
    # При запуске программа убирает папку update, поэтому новая версия появляется в ней позже, как после загрузки.
    & $prepare
    Start-Process $file -ArgumentList ($arguments.Replace('<номер>', $old.Id))
    Start-Sleep -Seconds 4
    $old.Refresh()
    if ($old.HasExited -or -not (Test-Path "$folder/ffmpeg/прежний.txt")) { throw 'Обновление не дождалось закрытия программы' }
    if (-not $old.CloseMainWindow() -or -not $old.WaitForExit(15000)) { throw 'UMC не закрылась' }

    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($watch.Elapsed.TotalSeconds -gt 180) { throw 'После обновления программа не открылась' }
        Start-Sleep -Milliseconds 500
        $new = Get-CimInstance Win32_Process -Filter "Name = 'UMC.exe'" | Where-Object CommandLine -Like '*--updated*'
    } until ($new)
    $app = Get-Process -Id $new.ProcessId
    try {
        while ($app.MainWindowTitle -ne 'UrosMovieCore') {
            if ($watch.Elapsed.TotalSeconds -gt 240) { throw 'Окно новой версии не появилось' }
            Start-Sleep -Milliseconds 200
            $app.Refresh()
        }

        Write-Host "Обновилась и открылась за $([int] $watch.Elapsed.TotalSeconds) с"
        if ($app.Path -ne (Get-Item "$folder/UMC.exe").FullName) { throw "Открылась не та копия: $($app.Path)" }
        if (Test-Path "$folder/ffmpeg/прежний.txt") { throw 'Остались файлы прежней версии' }
        # За это время программа уберёт за собой скачанное.
        Start-Sleep -Seconds 12
        if (Test-Path "$folder/update") { throw 'Осталась папка обновления' }
        if (-not $app.CloseMainWindow() -or -not $app.WaitForExit(15000)) { throw 'UMC не закрылась' }
    }
    finally {
        if (-not $app.HasExited) { $app.Kill($true) }
    }
}

function Start-Setup([string] $file) {
    $process = Start-Process $file -Wait -PassThru -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CURRENTUSER', "/DIR=`"$work\установлена`""
    if ($process.ExitCode -ne 0) { throw "$file завершился с кодом $($process.ExitCode)" }
}

New-Item -ItemType Directory $work | Out-Null
try {
    Write-Host '--- Установщик'
    $setup = (Get-Item "$release/*-setup.exe").FullName
    Start-Setup $setup
    Test-App "$work/установлена" $settings
    Test-Update "$work/установлена" $setup '/SILENT', '/SP-', '/NORESTART', '/UPDATE=1', '/WAITPID=<номер>', "`"/DIR=$work\установлена`"", '/CURRENTUSER'
    $process = Start-Process "$work/установлена/unins000.exe" -Wait -PassThru -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'
    if ($process.ExitCode -ne 0) { throw "Удаление завершилось с кодом $($process.ExitCode)" }
    # Удаление доделывает копия программы удаления, запущенная из временной папки.
    for ($i = 0; (Test-Path "$work/установлена") -and $i -lt 60; $i++) { Start-Sleep -Milliseconds 500 }
    if (Test-Path "$work/установлена") { throw 'После удаления остались файлы' }

    Write-Host '--- Портативная версия'
    if (Test-Path $settings) { Remove-Item $settings -Recurse }
    [IO.Compression.ZipFile]::ExtractToDirectory((Get-Item "$release/*-portable.zip").FullName, $work)
    Test-App "$work/UrosMovieCore" "$work/UrosMovieCore/data"
    if (-not (Test-Path "$work/UrosMovieCore/data")) { throw 'Портативная версия не создала папку data' }
    Set-Content "$work/UrosMovieCore/data/заметка.txt" 'моя'
    Test-Update "$work/UrosMovieCore" "$work/UrosMovieCore/update/new/UrosMovieCore/UMC.exe" '--replace', "`"$work\UrosMovieCore`"", '<номер>' {
        [IO.Compression.ZipFile]::ExtractToDirectory((Get-Item "$release/*-portable.zip").FullName, "$work/UrosMovieCore/update/new")
    }
    if (-not (Test-Path "$work/UrosMovieCore/data/заметка.txt")) { throw 'Обновление тронуло папку data' }
    if (Test-Path "$work/UrosMovieCore/data/errors.log") { throw 'В журнале есть ошибки' }
    if (Test-Path $settings) { throw 'Портативная версия записала настройки в профиль пользователя' }
    Write-Host 'Всё работает'
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
