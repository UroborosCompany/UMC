# SPDX-License-Identifier: GPL-2.0-only
# Copyright (C) 2026 UroborosCompany
#
# Скачивает закреплённую сборку FFmpeg для Windows в tools/ffmpeg.
# Запуск из корня проекта: pwsh scripts/Get-FFmpeg.ps1

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# При обновлении меняем все значения вместе. Берём сборку за последний день месяца: остальные удаляют.
$tag = 'autobuild-2026-11-30-12-45'
$name = 'ffmpeg-n9.1-7-gb19b76de55-win64-gpl-shared-9.1'
$commit = 'b19b76de55'
$sha256 = '65b78c3dd8e2885e1ac98f8ff39ae04fde4d88e9373fe30f24b87a4644ff3df4'

$target = Join-Path $PSScriptRoot '../tools/ffmpeg'
$stamp = Join-Path $target 'version.txt'
if ((Test-Path $stamp) -and (Get-Content $stamp -Raw).Trim() -eq $name -and (Test-Path "$target/SOURCE.txt")) {
    Write-Host "FFmpeg уже на месте: $name"
    exit 0
}

$work = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid())
New-Item -ItemType Directory $work | Out-Null
try {
    $zip = Join-Path $work 'ffmpeg.zip'
    Invoke-WebRequest "https://github.com/BtbN/FFmpeg-Builds/releases/download/$tag/$name.zip" -OutFile $zip

    $actual = (Get-FileHash $zip -Algorithm SHA256).Hash
    if ($actual -ne $sha256) {
        throw "Контрольная сумма FFmpeg не совпала: $actual"
    }

    Expand-Archive $zip $work
    if (Test-Path $target) { Remove-Item $target -Recurse }
    New-Item -ItemType Directory $target | Out-Null
    Copy-Item "$work/$name/bin/*" $target -Exclude 'ffplay.exe'
    Copy-Item "$work/$name/LICENSE.txt" $target
    # GPLv3 требует сказать, где взять исходный код именно этой сборки.
    Set-Content "$target/SOURCE.txt" @(
        "FFmpeg: $name"
        ''
        'UrosMovieCore запускает FFmpeg как отдельную программу. FFmpeg распространяется по GNU GPL версии 3, см. LICENSE.txt.'
        'UrosMovieCore runs FFmpeg as a separate program. FFmpeg is licensed under the GNU GPL version 3, see LICENSE.txt.'
        ''
        'Исходный код FFmpeg / FFmpeg source code:'
        "https://github.com/FFmpeg/FFmpeg/archive/$commit.tar.gz"
        ''
        'Сценарии сборки и точные версии x264, x265 и других библиотек / Build scripts and exact versions of x264, x265 and other libraries:'
        "https://github.com/BtbN/FFmpeg-Builds/archive/refs/tags/$tag.tar.gz"
        ''
        'Готовая сборка / Original build:'
        "https://github.com/BtbN/FFmpeg-Builds/releases/tag/$tag"
    )
    Set-Content $stamp $name
    Write-Host "FFmpeg установлен: $name"
}
finally {
    Remove-Item $work -Recurse -Force
}
