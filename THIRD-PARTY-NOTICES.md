# Сторонний код и авторы

UrosMovieCore (UMC) распространяется по лицензии GNU GPL версии 2, см. файл LICENSE.
Copyright (C) 2026 UroborosCompany.

## 1. Библиотеки в составе программы

| Библиотека | Авторы | Лицензия |
|---|---|---|
| [libse](https://github.com/SubtitleEdit/subtitleedit) 5.5.0 | Nikolaj Olsson | MIT |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) 12.2.2 | AvaloniaUI | MIT |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) 8.4.2 | .NET Foundation | MIT |
| [SkiaSharp, HarfBuzzSharp](https://github.com/mono/SkiaSharp) | Microsoft | MIT |
| [ANGLE](https://chromium.googlesource.com/angle/angle) | The ANGLE Project Authors | BSD-3-Clause |
| [MicroCom](https://github.com/kekekeks/MicroCom) | Nikita Tsukanov | MIT |
| [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus) | Tom Deseyn | MIT |
| [Microsoft.ML.OnnxRuntime](https://github.com/microsoft/onnxruntime) 1.20.1 | Microsoft | MIT |
| [UTF.Unknown](https://github.com/CharsetDetector/UTF-unknown) 2.8.0 | Mozilla, Shy Shalom, Rudi Pettazzi, J. Verdurmen | MPL 1.1 / GPL 2.0+ / LGPL 2.1+; здесь используется по GPL 2.0 |
| [.NET](https://github.com/dotnet/runtime) 10 | .NET Foundation | MIT |

Полные тексты лицензий лежат в папке `licenses` рядом с `UMC.exe`. Их собирает `scripts/Build-Release.ps1`:
берёт из самих пакетов, а если в пакете текста нет, то из папки `licenses` репозитория.

Установщик сделан в [Inno Setup](https://jrsoftware.org/isinfo.php) (Jordan Russell, Martijn Laan), в программу он не входит.

### Отдельные программы

| Программа | Авторы | Лицензия |
|---|---|---|
| [FFmpeg](https://ffmpeg.org) 9.1, [сборка BtbN](https://github.com/BtbN/FFmpeg-Builds) `n9.1-7-gb19b76de55` | FFmpeg developers, в составе x264, x265, SVT-AV1 и другие | GPLv3 (сборка с `--enable-gpl --enable-version3`) |

UMC не связывается с FFmpeg, а запускает его как отдельный процесс и общается с ним через командную строку.

### Распознавание текста

Субтитры-картинки распознаёт [Tesseract](https://github.com/tesseract-ocr/tesseract) (Apache 2.0),
если он установлен в системе или лежит в папке `tesseract` рядом с программой. В сборку UMC
он не входит и запускается как отдельная программа, как FFmpeg: программе достаются только
картинки и готовый текст.

### Модели перевода

Переводят модели [OPUS-MT](https://github.com/Helsinki-NLP/OPUS-MT-train) (Helsinki-NLP,
упакованы для ONNX проектом [Xenova](https://huggingface.co/Xenova)). Они распространяются
по лицензии [CC-BY-4.0](https://creativecommons.org/licenses/by/4.0/): авторство указано здесь,
а сами модели в сборку UMC не входят — их скачивают один раз и кладут в папку `translate`
рядом с программой. Условия лицензии от этого не меняются, но и на код UMC они не влияют:
программа только читает файлы модели.

| Модель | Авторы | Лицензия |
|---|---|---|
| `opus-mt-ru-en` (encoder, decoder, tokenizer) | Helsinki-NLP, OPUS; упаковка для ONNX — Xenova | CC-BY-4.0 |

Считает модели [ONNX Runtime](https://github.com/microsoft/onnxruntime) — он входит в программу
как обычная библиотека (MIT, в таблице выше).

### Словари орфографии

| Словарь | Авторы | Лицензия |
|---|---|---|
| `dict/ru_RU.aff`, `dict/ru_RU.dic` | Alexander I. Lebedev и участники [hunspell-ru](https://github.com/LibreOffice/dictionaries/tree/master/ru_RU) | BSD, LGPL 2.1 или MPL 1.1 — на выбор |
| `dict/en_US.aff`, `dict/en_US.dic` | Kevin Atkinson ([SCOWL](http://wordlist.aspell.net)), поддержка в LibreOffice — Marco A. G. Pinto | BSD-подобная, текст в `en_US.aff` |

Словари — обычные данные: программа читает их своим разбором Hunspell и не связывается
с библиотекой Hunspell, поэтому их лицензии на UMC не влияют.
Поэтому GPLv3 у FFmpeg и GPLv2 у UMC не конфликтуют.

Где взять исходный код именно этой сборки, написано в файле `ffmpeg/SOURCE.txt` рядом с `UMC.exe`.

## 2. Перенесённый код

Пока нет.

| Файл UMC | Исходный файл | Проект, коммит | Авторы | Лицензия |
|---|---|---|---|---|

## 3. Откуда можно переносить код

| Проект | Лицензия | Можно |
|---|---|---|
| [Subtitle Edit](https://github.com/SubtitleEdit/subtitleedit) | MIT | Да |
| [FFUI](https://github.com/muyuanjin/ffui) | MIT | Да |
| [HandBrake](https://github.com/HandBrake/HandBrake) | GPLv2 | Да |
| [MKVToolNix](https://codeberg.org/mbunkus/mkvtoolnix) | GPLv2 | Да |
| [Shutter Encoder](https://github.com/paulpacifico/shutter-encoder) | в файлах кода GPLv2 или новее, файл LICENSE — GPLv3 | Да, только файлы с пометкой «version 2 or later» |
| [FFmpeg Batch](https://github.com/eibols/ffmpeg_batch) | LGPL 2.1 | Да |
| [GPAC](https://github.com/gpac/gpac) | LGPL 2.1 | Да |
| [ffmpeg-libav-tutorial](https://github.com/leandromoreira/ffmpeg-libav-tutorial) | BSD-3-Clause | Да |
| [ffmprovisr](https://github.com/amiaopensource/ffmprovisr) | CC BY 4.0 | Только сами команды, не тексты |
| [QWinFF](https://github.com/qwinff/qwinff) | GPLv3 или новее | **Нет**, несовместима с GPLv2 |

### Правила переноса

1. В начале файла сохраняем исходное уведомление об авторских правах и лицензии.
2. Там же пишем: проект, ссылку, коммит, что изменено и когда. Этого требует GPLv2, пункт 2а.
3. Перевод кода на C# с другого языка — тоже перенос, правила те же.
4. Добавляем строку в таблицу раздела 2.
5. Библиотеки под Apache-2.0 в программу не включаем: они несовместимы с GPLv2.
