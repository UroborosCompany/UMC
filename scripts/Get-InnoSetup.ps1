# SPDX-License-Identifier: GPL-2.0-only
# Copyright (C) 2026 UroborosCompany
#
# Ставит закреплённую версию Inno Setup в tools/innosetup. Нужна только для сборки установщика.
# Запуск из корня проекта: pwsh scripts/Get-InnoSetup.ps1

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# При обновлении меняем оба значения вместе.
$version = '6.7.4'
$sha256 = 'a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c'

$target = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../tools/innosetup'))
$stamp = Join-Path $target 'version.txt'
if ((Test-Path $stamp) -and (Get-Content $stamp -Raw).Trim() -eq $version) {
    Write-Host "Inno Setup уже на месте: $version"
    exit 0
}

$setup = Join-Path ([IO.Path]::GetTempPath()) "$([Guid]::NewGuid()).exe"
try {
    $tag = 'is-' + $version.Replace('.', '_')
    Invoke-WebRequest "https://github.com/jrsoftware/issrc/releases/download/$tag/innosetup-$version.exe" -OutFile $setup

    $actual = (Get-FileHash $setup -Algorithm SHA256).Hash
    if ($actual -ne $sha256) {
        throw "Контрольная сумма Inno Setup не совпала: $actual"
    }

    $process = Start-Process $setup -Wait -PassThru -ArgumentList `
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CURRENTUSER', '/NOICONS', "/DIR=`"$target`""
    if ($process.ExitCode -ne 0) {
        throw "Inno Setup не установился: код $($process.ExitCode)"
    }

    Set-Content $stamp $version
    Write-Host "Inno Setup установлен: $version"
}
finally {
    Remove-Item $setup -Force -ErrorAction SilentlyContinue
}
