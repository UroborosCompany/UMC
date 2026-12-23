// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

public sealed class SubtitleFilesTests : IDisposable
{
    private const string Russian = """
        1
        00:00:01,120 --> 00:00:03,240
        Туман сегодня не рассеется.

        2
        00:00:03,960 --> 00:00:05,880
        <i>Значит, пойдём по реке.</i>

        3
        00:00:07,520 --> 00:00:09,760
        Ты видел огонь
        на том берегу?

        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("UMC субтитры ").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("Туман сегодня не рассеется.", "windows-1251")]
    [InlineData("Туман сегодня не рассеется.", "cp866")]
    [InlineData("Туман сегодня не рассеется.", "koi8-r")]
    [InlineData("Туман сегодня не рассеется.", "utf-8")]
    [InlineData("Туман сегодня не рассеется.", "utf-16")]
    [InlineData("Туман сегодня не рассеется.", "utf-16be")]
    [InlineData("НЕ СТРЕЛЯЙТЕ, ЭТО Я!", "windows-1251")]
    [InlineData("НЕ СТРЕЛЯЙТЕ, ЭТО Я!", "cp866")]
    [InlineData("НЕ СТРЕЛЯЙТЕ, ЭТО Я!", "koi8-r")]
    [InlineData("Да.", "windows-1251")]
    [InlineData("Да.", "cp866")]
    [InlineData("Да.", "koi8-r")]
    [InlineData("Hello, Джон! OK", "windows-1251")]
    [InlineData("Hello, Джон! OK", "cp866")]
    [InlineData("Hello, Джон! OK", "koi8-r")]
    [InlineData("— «Привет…» — сказал он № 5", "windows-1251")]
    [InlineData("Це їхній ґанок, і я його знаю.", "windows-1251")]
    [InlineData("Ich weiß es nicht, schöne Grüße aus Köln.", "windows-1252")]
    [InlineData("Ça va être très difficile à l'école, déjà vu.", "windows-1252")]
    [InlineData("¿Dónde está el niño? ¡Mañana!", "windows-1252")]
    [InlineData("Zażółć gęślą jaźń, proszę się nie śmiać.", "windows-1250")]
    [InlineData("Η ομίχλη δεν θα φύγει σήμερα, πρέπει να πάμε.", "windows-1253")]
    [InlineData("Bugün sis dağılmayacak, şimdi gidiyoruz.", "windows-1254")]
    [InlineData("הערפל לא יתפזר היום, אנחנו הולכים", "windows-1255")]
    [InlineData("今日は霧が晴れないだろう。川に沿って行こう。", "shift_jis")]
    [InlineData("今天的雾不会散去，我们走吧。", "gb18030")]
    [InlineData("오늘 안개는 걷히지 않을 거야.", "euc-kr")]
    public void Encoding_is_detected(string text, string encoding)
    {
        text = $"1\n00:00:01,120 --> 00:00:03,240\n{text}\n";
        var data = TextEncoding.Named(encoding).Encoding.GetBytes(text);

        Assert.Equal(text, TextEncoding.Detect(data).Decode(data));
    }

    [Theory]
    [InlineData(".ass")]
    [InlineData(".vtt")]
    [InlineData(".ttml")]
    [InlineData(".sub")]
    [InlineData(".smi")]
    public void Windows_1251_converts_without_garbage(string extension)
    {
        var source = Save("Туман.srt", Russian, "windows-1251");
        var file = SubtitleFiles.Read(source);
        Assert.Equal("Windows-1251", file.Encoding!.Name);
        Assert.Equal(SubtitleKind.SubRip, file.Content.Kind);

        var kind = SubtitleKind.Common.Single(k => k.Extension == extension);
        var path = Path.Combine(_folder, "Туман" + extension);
        SubtitleFiles.Write(path, file.Content.ConvertTo(kind).ToText("Туман"), TextEncoding.Utf8);
        var result = SubtitleFiles.Read(path);

        Assert.Equal("UTF-8", result.Encoding!.Name);
        Assert.Equal(kind, result.Content.Kind);
        Assert.Equal(0, result.UnreadLines);
        Assert.False(result.NeedsFrameRate);
        Assert.Equal(file.Content.Lines.Select(l => l.PlainText), result.Content.Lines.Select(l => l.PlainText));
        Assert.All(file.Content.Lines.Zip(result.Content.Lines), p =>
        {
            Assert.InRange((p.First.Start - p.Second.Start).Duration().TotalMilliseconds, 0, 25);
            Assert.InRange((p.First.End - p.Second.End).Duration().TotalMilliseconds, 0, 25);
        });

        // Курсив и русский текст переживают обратную дорогу.
        Assert.Equal(Texts(file.Content), Texts(result.Content.ConvertTo(SubtitleKind.SubRip)));
    }

    [Fact]
    public void Every_format_keeps_the_text()
    {
        var content = SubtitleFiles.Read(Save("Туман.srt", Russian, "utf-8")).Content;
        var lossy = new List<string>();
        foreach (var kind in SubtitleKind.All)
        {
            var converted = content.ConvertTo(kind);
            if (!converted.IsTextKept(converted.ToText("Туман")))
            {
                lossy.Add(kind.Name);
            }
        }

        Assert.True(SubtitleKind.All.Count > 200);
        Assert.Equal(
            ["MacCaption 1.0", "Scenarist Closed Captions", "Scenarist Closed Captions Drop Frame", "SubUrbia"],
            lossy.Order(StringComparer.Ordinal));
    }

    /// <summary>Разборщики libse помнят прошлый файл: его строка не должна попасть в следующий.</summary>
    [Fact]
    public void Files_do_not_mix()
    {
        var first = SubtitleFiles.Read(Save("Туман.srt", Russian, "utf-8")).Content;
        foreach (var kind in SubtitleKind.All)
        {
            first.ConvertTo(kind).IsTextKept(first.ConvertTo(kind).ToText("Туман"));
        }

        var empty = Save("Пусто.srt", "", "utf-8");
        Assert.Throws<SubtitleException>(() => SubtitleFiles.Read(empty));
    }

    [Fact]
    public void Ass_loses_only_what_srt_cannot_show()
    {
        const string Ass = """
            [Script Info]
            ScriptType: v4.00+
            PlayResX: 1920

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
            Style: Титры,Arial,64,&H00FFFFFF,&H0000FFFF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,3,2,2,10,10,50,204

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Comment: 0,0:00:00.00,0:00:01.00,Титры,,0,0,0,,Заметка переводчика
            Dialogue: 0,0:00:05.00,0:00:06.00,Титры,,0,0,0,,{\fad(200,200)}Вторая\Nстрока
            Dialogue: 0,0:00:01.00,0:00:02.00,Титры,Анна,0,0,0,,{\i1}Первая{\i0}
            Dialogue: 0,0:00:03.00,0:00:04.00,Титры,,0,0,0,,{\p1}m 0 0 l 100 0 100 100{\p0}

            """;
        var file = SubtitleFiles.Read(Save("Стили.ass", Ass, "utf-8"));
        Assert.Equal(SubtitleKind.Ass, file.Content.Kind);

        // Без смены формата остаётся всё: стили, комментарий, рисунок.
        var same = file.Content.ToText("Стили");
        Assert.Contains("Style: Титры,Arial,64", same);
        Assert.Contains("Comment: 0", same);
        Assert.Contains("{\\p1}m 0 0", same);
        Assert.Contains("Титры,Анна", same);

        var srt = file.Content.ConvertTo(SubtitleKind.SubRip);
        Assert.Equal(["<i>Первая</i>", "Вторая\nстрока"], Texts(srt));

        var ssa = file.Content.ConvertTo(SubtitleKind.Ssa).ToText("Стили");
        Assert.Contains("[V4 Styles]", ssa);
        Assert.Contains("Титры,Arial,64", ssa);

        var ttml = srt.ConvertTo(SubtitleKind.Ttml).ToText("Стили");
        Assert.DoesNotContain("V4+", ttml);
    }

    [Fact]
    public void MicroDvd_uses_the_frame_rate()
    {
        var declared = SubtitleFiles.Read(Save("а.sub", "{1}{1}25.000\n{25}{75}Привет\n{100}{150}Два|строки\n", "windows-1251"));
        Assert.False(declared.NeedsFrameRate);
        Assert.Equal(25, declared.Content.FrameRate);
        Assert.Equal(["Привет", "Два\nстроки"], Texts(declared.Content));
        Assert.Equal(TimeSpan.FromSeconds(1), declared.Content.Lines[0].Start);

        var silent = Save("б.sub", "{24}{72}Привет\n{96}{144}Два\n", "windows-1251");
        Assert.True(SubtitleFiles.Read(silent).NeedsFrameRate);
        var given = SubtitleFiles.Read(silent, frameRate: 24);
        Assert.False(given.NeedsFrameRate);
        Assert.Equal(TimeSpan.FromSeconds(4), given.Content.Lines[1].Start);
        Assert.StartsWith("{1}{1}24.0\n{24}{72}Привет", given.Content.ToText(""));
    }

    [Fact]
    public void Wrong_files_are_explained()
    {
        Assert.Equal(SubtitleError.Unknown, Fail(Save("Письмо.txt", "Здравствуйте, это просто текст.", "utf-8")));
        Assert.Equal(SubtitleError.Unknown, Fail(Save("Пусто.srt", "", "utf-8")));
        var random = new byte[5000];
        new Random(1).NextBytes(random);
        Assert.Equal(SubtitleError.Unknown, Fail(SaveBytes("Мусор.srt", random)));
        Assert.Equal(SubtitleError.Pictures, Fail(Save("Диск.idx", "# VobSub index file, v7\nsize: 720x576\n", "utf-8")));
        byte[] pgs = [(byte)'P', (byte)'G', 0, 0, 0, 1, 0, 0, 0, 0, 0x16, 0, 11, 7, 128];
        Assert.Equal(SubtitleError.Pictures, Fail(SaveBytes("Диск.sup", pgs)));

        static SubtitleError Fail(string path) => Assert.Throws<SubtitleException>(() => SubtitleFiles.Read(path)).Error;
    }

    [Fact]
    public void Encoding_can_be_chosen_by_hand()
    {
        var path = Save("Туман.srt", Russian, "windows-1251");
        var wrong = SubtitleFiles.Read(path, TextEncoding.Named("koi8-r"));
        Assert.DoesNotContain("Туман", wrong.Content.Lines[0].Text);
        Assert.Equal("KOI8-R", wrong.Encoding!.Name);
    }

    [Fact]
    public void Saving_reports_missing_letters_and_keeps_the_mark()
    {
        var ansi = TextEncoding.Named("windows-1251");
        Assert.Equal("♪é", ansi.Missing("♪ Ёлка — «é» ♪"));
        Assert.Equal("", TextEncoding.Utf8.Missing("♪"));
        Assert.Equal(TextEncoding.Utf8, SubtitleFiles.EncodingFor(SubtitleKind.Ttml, ansi));
        Assert.Equal(TextEncoding.Utf8, SubtitleFiles.EncodingFor(SubtitleKind.WebVtt, ansi));
        Assert.Equal(ansi, SubtitleFiles.EncodingFor(SubtitleKind.Ass, ansi));

        var path = Path.Combine(_folder, "Метка.srt");
        SubtitleFiles.Write(path, Russian, new TextEncoding(Encoding.UTF8, HasBom: true));
        var file = SubtitleFiles.Read(path);
        Assert.True(file.Encoding!.HasBom);
        Assert.Equal(3, file.Content.Lines.Count);
        Assert.Single(Directory.GetFiles(_folder));
    }

    private static IEnumerable<string> Texts(SubtitleContent content) => content.Lines.Select(l => l.Text);

    private string Save(string name, string text, string encoding) =>
        SaveBytes(name, TextEncoding.Named(encoding).Encoding.GetBytes(text));

    private string SaveBytes(string name, byte[] data)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, data);
        return path;
    }
}
