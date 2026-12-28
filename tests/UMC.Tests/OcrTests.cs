// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text;
using Avalonia.Headless.XUnit;
using UMC.Core.Media;
using UMC.Core.Ocr;
using UMC.Core.Subtitles;
using Xunit;

namespace UMC.Tests;

/// <summary>Субтитры-картинки: разбор PGS, подготовка картинки, сборка строк, распознавание.</summary>
public sealed class OcrTests(SampleMedia samples)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Picture_gives_one_line_with_its_time()
    {
        var frames = Read(Pictures.Sup(1000, 2000));

        var frame = Assert.Single(frames, f => f.End > f.Start);
        Assert.Equal(1, frame.Start.TotalSeconds, 0.01);
        Assert.Equal(2, frame.End.TotalSeconds, 0.01);
        // Картинка 4×3 обрезана по буквам и перевёрнута: текст тёмный, фон белый.
        Assert.Equal((4, 3), (frame.Image.Width, frame.Image.Height));
        Assert.False(frame.Image.IsBlank());
        // Белый текст на прозрачном стал тёмным, обводка — светлой.
        Assert.Equal(20, frame.Image.Gray[0]);
    }

    [Fact]
    public void Empty_picture_ends_the_line_and_the_next_one_starts()
    {
        var frames = Read([.. Pictures.Sup(1000, 2000), .. Pictures.Sup(3000, 4000)], length: TimeSpan.FromSeconds(10));

        Assert.Equal(2, frames.Count);
        Assert.Equal([1.0, 3.0], frames.Select(f => f.Start.TotalSeconds));
        Assert.Equal([2.0, 4.0], frames.Select(f => f.End.TotalSeconds));
    }

    [Fact]
    public void Without_a_clear_the_line_ends_where_the_file_ends()
    {
        // В файле нет «убрать с экрана»: конец берётся из длины ролика.
        var frames = Read(Pictures.Sup(1000, null), length: TimeSpan.FromSeconds(5));

        Assert.Equal(5, Assert.Single(frames).End.TotalSeconds);
    }

    [Fact]
    public void Garbage_is_not_a_reason_to_fall()
    {
        var noise = new byte[64];
        Random.Shared.NextBytes(noise);

        Assert.Empty(PgsReader.Read(new MemoryStream(noise)));
        Assert.Empty(PgsReader.Read(new MemoryStream([])));
        Assert.Empty(PgsReader.Read(new MemoryStream("PG"u8.ToArray())));
    }

    [Fact]
    public void Image_is_cropped_flipped_and_enlarged()
    {
        // Белый фон, в середине тёмный квадрат 2×2.
        var gray = new byte[25];
        Array.Fill(gray, (byte)255);
        foreach (var (x, y) in new[] { (2, 2), (3, 2), (2, 3), (3, 3) })
        {
            gray[(y * 5) + x] = 0;
        }

        var image = new OcrImage(5, 5, gray);
        var cropped = image.Crop();
        Assert.Equal((2, 2), (cropped.Width, cropped.Height));
        Assert.False(image.IsBlank());
        // После переворота буквами стало всё светлое, а тёмным — поле вокруг.
        Assert.Equal((5, 5), (image.Invert().Crop().Width, image.Invert().Crop().Height));

        var big = cropped.Scale(3);
        Assert.Equal((6, 6), (big.Width, big.Height));
        Assert.All(big.Gray, one => Assert.Equal(0, one));

        // Туда и обратно через PGM — формат, который понимают движки распознавания.
        var back = OcrImage.FromPgm(cropped.ToPgm());
        Assert.Equal((cropped.Width, cropped.Height), (back.Width, back.Height));
        Assert.Equal(cropped.Gray, back.Gray);

        var black = new OcrImage(3, 3, [.. Enumerable.Repeat((byte)255, 9)]).Binarize(200);
        Assert.True(black.IsBlank());
        Assert.All(black.Gray, one => Assert.Equal(255, one));
    }

    [Fact]
    public void Recognised_text_is_tidy()
    {
        Assert.Equal("Привет\nмир", TesseractOcr.Text("  Привет  \r\n\r\n|мир_\r\n"));
        Assert.Equal("", TesseractOcr.Text(" \r\n\t "));
        Assert.Equal("а б", TesseractOcr.Text("а   б"));
    }

    [AvaloniaFact]
    public async Task Track_of_pictures_becomes_text_with_the_same_time()
    {
        var tools = samples.RequireTools();
        var file = Path.Combine(samples.NewFolder(), "Картинки.mkv");
        Pictures.MakeFile(tools, file, [.. Pictures.Sup(1000, 2000), .. Pictures.Sup(3000, 4000)]);

        var info = await new MediaReader(tools).ReadAsync(file, Token);
        var track = Assert.Single(info.Tracks, t => t.IsImageSubtitle);
        Assert.Equal("hdmv_pgs_subtitle", track.Codec);

        var share = new List<double>();
        var engine = new FakeOcr("Раз два", "Три четыре", "");
        var result = await new PictureSubtitles(tools, engine)
            .RecogniseAsync(info, track, new Progress<double>(share.Add), Token);

        Assert.Equal(2, result.Frames);
        Assert.Equal(0, result.Empty);
        Assert.Equal(["Раз два", "Три четыре"], result.Content.Lines.Select(l => l.Text));
        // В контейнере время отсчитывается от начала файла: 1 с и 2 с в исходном потоке стали 0 и 2.
        Assert.Equal([0.0, 2.0], result.Content.Lines.Select(l => l.Start.TotalSeconds));
        Assert.Equal([1.0, 3.0], result.Content.Lines.Select(l => l.End.TotalSeconds));
        Assert.Equal(1, share[^1], 0.001);
        Assert.True(engine.Calls >= 2);

        // Текстовая дорожка — не картинки: распознавать нечего.
        var text = new MediaTrack { Kind = TrackKind.Subtitle, Index = 0, Codec = "subrip" };
        await Assert.ThrowsAsync<SubtitleException>(() => new PictureSubtitles(tools, engine).RecogniseAsync(info, text, null, Token));
    }

    [Fact]
    public void Missing_tesseract_is_reported_not_hidden()
    {
        Assert.False(new TesseractOcr(Path.Combine(Path.GetTempPath(), "нет такого")).IsReady);
        Assert.NotNull(TesseractOcr.Text(""));
    }

    /// <summary>Разбирает поток .sup как он есть.</summary>
    private static List<PictureFrame> Read(byte[] sup, TimeSpan? length = null) =>
        [.. PgsReader.Read(new MemoryStream(sup), length)];

    /// <summary>Движок-заглушка: вместо распознавания отдаёт заранее известные строки.</summary>
    private sealed class FakeOcr(params string[] texts) : IOcrEngine
    {
        private int _at;

        public string Name => "Тест";

        public bool IsReady => true;

        public int Calls { get; private set; }

        public Task<string> ReadAsync(OcrImage image, CancellationToken cancellationToken = default)
        {
            Calls++;
            var text = texts[Math.Min(_at++, texts.Length - 1)];
            return Task.FromResult(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text)));
        }
    }
}
