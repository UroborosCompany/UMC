# SPDX-License-Identifier: GPL-2.0-only
# Copyright (C) 2026 UroborosCompany
#
# Собирает установщик и портативную версию в папку artifacts/release.
# Запуск из корня проекта: pwsh scripts/Build-Release.ps1

param(
    # Без параметра версия берётся из Directory.Build.props.
    [string] $Version,
    # Компилятор Inno Setup. Без параметра скрипт скачает его сам.
    [string] $Iscc
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$root = Split-Path $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$release = Join-Path $artifacts 'release'
$app = Join-Path $artifacts 'UrosMovieCore'
$project = Join-Path $root 'src/UMC.App'

& "$PSScriptRoot/Get-FFmpeg.ps1"
if (-not $Iscc) {
    & "$PSScriptRoot/Get-InnoSetup.ps1"
    $Iscc = Join-Path $root 'tools/innosetup/ISCC.exe'
}
if (-not $Version) {
    $Version = dotnet msbuild $project -getProperty:Version
}

foreach ($folder in $app, $release) {
    if (Test-Path $folder) { Remove-Item $folder -Recurse }
    New-Item -ItemType Directory $folder | Out-Null
}

# 1. Программа вместе с .NET и FFmpeg.
dotnet publish $project -p:PublishProfile=Windows -p:Version=$Version --artifacts-path "$artifacts/build" -o $app

# 1б. Пустая папка для моделей перевода: человеку видно, куда их класть.
#      Сами модели (около 120 МБ на пару языков) в поставку не входят.
$translate = Join-Path $app 'translate'
New-Item -ItemType Directory $translate | Out-Null
Set-Content (Join-Path $translate 'readme.txt') -Encoding UTF8 -Value @'
Сюда кладутся модели перевода субтитров. Модель — это папка с четырьмя файлами:
encoder_model_quantized.onnx, decoder_model_quantized.onnx, tokenizer.json, config.json.

Например, русский -> английский:
  translate\opus-mt-ru-en\encoder_model_quantized.onnx
  translate\opus-mt-ru-en\decoder_model_quantized.onnx
  translate\opus-mt-ru-en\tokenizer.json
  translate\opus-mt-ru-en\config.json

Модели OPUS-MT (Helsinki-NLP) бесплатны и работают без интернета; скачать их можно
с huggingface.co/Xenova (например, Xenova/opus-mt-ru-en). Лицензия моделей CC-BY-4.0,
авторство и условия — в THIRD-PARTY-NOTICES.txt.

Моделей нет — программа работает как раньше: в меню «Перевод» она скажет, чего не хватает.
'@

# 2. Лицензии. Если у библиотеки нет текста, сборка останавливается: без него её нельзя распространять.
$licenses = Join-Path $app 'licenses'
New-Item -ItemType Directory $licenses | Out-Null
$assets = Get-Content "$artifacts/build/obj/UMC.App/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$framework = $assets.project.frameworks.Values | Select-Object -First 1
$used = @($assets.targets['net10.0/win-x64'].GetEnumerator() |
    Where-Object { $_.Value.type -eq 'package' -and ($_.Value.runtime.Keys + $_.Value.native.Keys | Where-Object { $_ -notlike '*/_._' }) } |
    ForEach-Object { , ($_.Key -split '/') })
# Среда .NET — тоже пакет, но записана отдельно.
$used += @($framework.downloadDependencies | Where-Object name -like 'Microsoft.NETCore.App.Runtime.*' |
    ForEach-Object { , @($_.name, ($_.version -split '[\[,\]]')[1].Trim()) })
$own = Get-ChildItem "$root/licenses" -Filter *.txt

foreach ($package in $used) {
    $name, $number = $package
    $folder = $assets.packageFolders.Keys |
        ForEach-Object { Join-Path $_ "$name/$number".ToLowerInvariant() } | Where-Object { Test-Path $_ } | Select-Object -First 1
    $texts = @(Get-ChildItem $folder -File | Where-Object Name -Match '^(licen[sc]e|copying|third-?party-?notices)(\.(txt|md))?$' | Sort-Object Name)
    if ($texts) {
        $lines = $texts | ForEach-Object { "===== $($_.Name) ====="; ''; Get-Content $_; '' }
        Set-Content (Join-Path $licenses "$name.txt") $lines
        continue
    }

    # Avalonia.txt подходит и для Avalonia.Skia.
    $text = $own | Where-Object { "$name." -like "$($_.BaseName).*" } | Select-Object -First 1
    if (-not $text) { throw "Нет текста лицензии для $name. Положите его в папку licenses и допишите THIRD-PARTY-NOTICES.md." }
    Copy-Item $text $licenses
}

# Имя с .txt: такой файл открывается двойным щелчком.
Copy-Item "$root/LICENSE" "$app/LICENSE.txt"
Copy-Item "$root/THIRD-PARTY-NOTICES.md" "$app/THIRD-PARTY-NOTICES.txt"

foreach ($file in 'UMC.exe', 'ffmpeg/ffmpeg.exe', 'ffmpeg/ffprobe.exe', 'ffmpeg/LICENSE.txt', 'ffmpeg/SOURCE.txt', 'dict/ru_RU.dic', 'dict/en_US.dic') {
    if (-not (Test-Path "$app/$file")) { throw "В сборке нет файла $file" }
}

# 3. Установщик.
$numbers = ($Version -split '[-+]')[0]
& $Iscc /Qp "/DVersion=$Version" "/DFileVersion=$numbers" "/DSource=$app" "/DOutput=$release" "$root/installer/UMC.iss"

# 4. Портативная версия: те же файлы и метка, с которой настройки хранятся рядом с программой.
Set-Content "$app/portable.txt" @(
    'Это портативная версия UrosMovieCore: настройки хранятся рядом, в папке data.'
    'Если удалить этот файл, они будут храниться в профиле пользователя Windows.'
    ''
    'This is the portable version of UrosMovieCore: settings are kept in the data folder next to it.'
    'Delete this file to keep them in your Windows user profile instead.'
)
[IO.Compression.ZipFile]::CreateFromDirectory(
    $app, "$release/UrosMovieCore-$Version-portable.zip", [IO.Compression.CompressionLevel]::SmallestSize, $true)
Remove-Item "$app/portable.txt"

# 5. Контрольные суммы.
$sums = Get-ChildItem $release -File | Sort-Object Name |
    ForEach-Object { "$((Get-FileHash $_ -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)" }
Set-Content "$release/SHA256SUMS.txt" $sums
Get-ChildItem $release | ForEach-Object { Write-Host ('{0}  {1:N1} МБ' -f $_.Name, ($_.Length / 1MB)) }
