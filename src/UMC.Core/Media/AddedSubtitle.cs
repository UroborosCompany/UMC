// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Media;

/// <summary>
/// Субтитры, которых в исходном видео нет. Текст хранится здесь, а не в файле:
/// пока задача ждёт в очереди, субтитры могут изменить или удалить.
/// </summary>
/// <param name="Name">Имя для показа, например «Фильм.srt».</param>
/// <param name="Text">Содержимое в SubRip, а если есть оформление — в ASS.</param>
public sealed record AddedSubtitle(string Name, string Text, bool HasStyles)
{
    /// <summary>Размер букв при вшивании SubRip, если высота кадра — 288; null — обычный.</summary>
    public int? FontSize { get; init; }

    /// <summary>Имя кодека в FFmpeg.</summary>
    public string Codec => HasStyles ? "ass" : "subrip";

    public string Extension => HasStyles ? ".ass" : ".srt";
}
