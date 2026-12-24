// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core;
using UMC.Core.Updates;
using Xunit;

namespace UMC.Tests;

public sealed class UpdateTests : WindowTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("v0.1.3", "0.1.2", 1)]
    [InlineData("0.1.10", "0.1.9", 1)]
    [InlineData("0.2.0-beta", "0.2.0", -1)]
    [InlineData("0.2.0-beta", "0.1.9", 1)]
    [InlineData("1.0.0+abc", "1.0.0", 0)]
    public void Versions_are_ordered(string left, string right, int expected) =>
        Assert.Equal(expected, Math.Sign(Read(left).CompareTo(Read(right))));

    [Theory]
    [InlineData("0.1")]
    [InlineData("nightly")]
    [InlineData("1.2.3.4")]
    [InlineData(null)]
    public void Odd_tags_are_not_versions(string? text) => Assert.False(AppVersion.TryParse(text, out _));

    [Fact]
    public async Task Finds_the_newest_suitable_release()
    {
        var github = new FakeGitHub();
        github.Add("v0.1.4", [1]);
        github.Add("v0.1.10", [1, 2]);
        github.Add("v0.3.0", [1], isDraft: true);
        github.Add("v0.4.0", [1], place: "https://example.com/");
        github.Add("nightly", [1]);
        var source = github.Source;

        var found = await source.FindAsync(Read("0.1.3"), isPortable: false, Token);
        Assert.Equal(("0.1.10", "UrosMovieCore-0.1.10-setup.exe", 2L), (found!.Version.ToString(), found.FileName, found.Size));
        Assert.EndsWith("/releases/tag/v0.1.10", found.Page, StringComparison.Ordinal);
        Assert.Equal("UrosMovieCore-0.1.10-portable.zip", (await source.FindAsync(Read("0.1.3"), isPortable: true, Token))!.FileName);
        Assert.Null(await source.FindAsync(Read("0.1.10"), isPortable: false, Token));

        // Готовой версии предварительные не предлагаем.
        github.Add("v1.1.0-beta", [1]);
        Assert.Null(await source.FindAsync(Read("1.0.0"), isPortable: false, Token));
        github.Add("v1.0.1", [1], isPreview: false);
        Assert.Equal("1.0.1", (await source.FindAsync(Read("1.0.0"), isPortable: false, Token))!.Version.ToString());
    }

    [Fact]
    public async Task Keeps_only_a_whole_file()
    {
        var github = new FakeGitHub();
        var content = RandomNumberGenerator.GetBytes(500_000);
        github.Add("v0.1.4", content);
        var update = (await github.Source.FindAsync(Read("0.1.3"), isPortable: false, Token))!;
        var folder = Path.Combine(Folder, "Загрузка");
        var progress = new List<long>();

        var path = await github.Source.DownloadAsync(update, folder, progress.Add, Token);
        Assert.Equal(content, await File.ReadAllBytesAsync(path, Token));
        Assert.Equal(content.Length, progress[^1]);
        File.Delete(path);

        // Подмена одного байта, обрыв и лишнее.
        await FailAsync([.. content[..^1], (byte)(content[^1] + 1)]);
        await FailAsync(content[..^100]);
        await FailAsync([.. content, 0]);

        async Task FailAsync(byte[] sent)
        {
            github.Files[update.Url] = sent;
            await Assert.ThrowsAsync<DamagedUpdateException>(() => github.Source.DownloadAsync(update, folder, _ => { }, Token));
            Assert.Empty(Directory.GetFiles(folder));
        }
    }

    [Fact]
    public void Portable_version_replaces_itself()
    {
        var copy = MakePortable();
        var file = MakeArchive(copy.UpdateFolder);
        var program = copy.Prepare(file);
        Assert.False(File.Exists(file));

        copy.Replace(Path.GetDirectoryName(program)!);
        Assert.Equal("новая", Read("UMC.exe"));
        Assert.Equal("новый", Read("ffmpeg/ffmpeg.exe"));
        Assert.False(File.Exists(Path.Combine(copy.Folder, "ffmpeg/avcodec-61.dll")));
        Assert.Equal("мои", Read("data/settings.json"));
        Assert.Equal("заметки", Read("заметки.txt"));
        // Новая программа во время замены работает, поэтому свой файл не уносит.
        Assert.True(File.Exists(program));

        string Read(string name) => File.ReadAllText(Path.Combine(copy.Folder, name));
    }

    [Fact]
    public async Task Failed_replacement_returns_everything()
    {
        var copy = MakePortable();
        var before = Snapshot();
        var source = Path.GetDirectoryName(copy.Prepare(MakeArchive(copy.UpdateFolder)))!;
        // Вместо UMC.exe папка: она заменяется последней и скопироваться не может.
        File.Delete(Path.Combine(source, "UMC.exe"));
        Directory.CreateDirectory(Path.Combine(source, "UMC.exe"));

        Assert.ThrowsAny<Exception>(() => copy.Replace(source));
        await copy.CleanAsync();
        Assert.Equal(before, Snapshot());

        List<(string, string)> Snapshot() =>
        [
            .. Directory.GetFiles(copy.Folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => (f, File.ReadAllText(f))),
        ];
    }

    [Fact]
    public void Archive_without_the_program_is_refused()
    {
        var copy = MakePortable();
        Assert.Throws<InvalidDataException>(() => copy.Prepare(MakeArchive(copy.UpdateFolder, "readme.txt")));
    }

    [Fact]
    public void Copy_knows_its_origin()
    {
        Assert.Equal(CopyKind.Development, ProgramCopy.Find(Folder).Kind);
        File.WriteAllText(Path.Combine(Folder, "unins000.exe"), "");
        Assert.Equal(CopyKind.Installed, ProgramCopy.Find(Folder + Path.DirectorySeparatorChar).Kind);
        Assert.Equal(CopyKind.Portable, MakePortable().Kind);
    }

    [AvaloniaFact]
    public async Task Tells_about_a_new_version_and_updates()
    {
        var (window, main) = await OpenAsync(tools: null);
        main.App.Dialog!.Finish("ok");
        var github = new FakeGitHub();
        main.App.Updates = github.Source;
        main.App.Program = MakePortable();
        var update = main.Update;
        var bar = window.FindControl<Border>("UpdateBar")!;

        // Репозиторий закрыт: при запуске молчим, по кнопке объясняем.
        github.Status = HttpStatusCode.NotFound;
        await update.StartAsync();
        Assert.Equal((UpdateStage.Unknown, ""), (update.Stage, update.Text));
        await update.CheckCommand.ExecuteAsync(null);
        Assert.Contains("закрыта", update.Text, StringComparison.Ordinal);
        Assert.False(bar.IsVisible);
        main.App.GoTo(App.Services.Section.Settings, SettingsTab.About);
        Shoot(window, "Update-closed");

        github.Status = HttpStatusCode.OK;
        await update.CheckCommand.ExecuteAsync(null);
        Assert.Equal(UpdateStage.Latest, update.Stage);

        // Нашлась. Отложенная больше не мешает.
        github.Add("v0.9.0", MakeArchiveBytes());
        await update.CheckCommand.ExecuteAsync(null);
        Settle();
        Assert.True(bar.IsVisible);
        Assert.Contains("0.9.0", update.Text, StringComparison.Ordinal);
        Shoot(window, "Update-found");
        update.PostponeCommand.Execute(null);
        Assert.False(bar.IsVisible);
        await update.CheckCommand.ExecuteAsync(null);
        Assert.True(bar.IsVisible);

        // Файл испорчен, со второго раза скачался.
        var url = github.Files.Keys.Single(k => k.EndsWith(".zip", StringComparison.Ordinal));
        var good = github.Files[url];
        github.Files[url] = [1, 2, 3];
        await update.ActCommand.ExecuteAsync(null);
        Assert.Equal(UpdateStage.Failed, update.Stage);
        Assert.True(bar.IsVisible);
        Shoot(window, "Update-failed");
        github.Files[url] = good;

        // В очереди и редакторе есть работа: сама программа не закрывается.
        await main.Subtitles.OpenAsync(SaveSubtitles("Титры.srt"));
        main.Subtitles.DeleteLineCommand.Execute(null);
        Assert.True(main.Subtitles.IsChanged);
        await update.ActCommand.ExecuteAsync(null);
        Assert.Equal(UpdateStage.Ready, update.Stage);
        Assert.True(window.IsVisible);
        main.App.GoTo(App.Services.Section.Converter);
        Settle();
        Shoot(window, "Update-ready");
        (window.Width, window.Height) = (940, 540);
        Settle();
        Shoot(window, "Update-small");

        // Передумал закрывать: обновление тоже ждёт.
        update.ActCommand.Execute(null);
        await WaitAsync(() => main.App.Dialog is not null);
        Assert.True(update.IsRestarting);
        main.App.Dialog!.Finish(null);
        await WaitAsync(() => !update.IsRestarting);
        Assert.True(window.IsVisible);
        Assert.Equal(UpdateStage.Ready, update.Stage);

        // Запустить не вышло: программа остаётся открытой.
        Directory.Delete(main.App.Program.UpdateFolder, recursive: true);
        update.ActCommand.Execute(null);
        await WaitAsync(() => main.App.Dialog is not null);
        main.App.Dialog!.Finish("no");
        await WaitAsync(() => update.Stage == UpdateStage.Failed);
        Assert.True(window.IsVisible);

        window.Close();
        await WaitAsync(() => main.App.Dialog is not null);
        main.App.Dialog!.Finish("no");
        await WaitAsync(() => !window.IsVisible);
    }

    [AvaloniaFact]
    public async Task Check_at_start_can_be_turned_off()
    {
        var (window, main) = await OpenAsync(tools: null);
        main.App.Dialog!.Finish("ok");
        var github = new FakeGitHub();
        github.Add("v0.9.0", [1]);
        main.App.Updates = github.Source;
        main.App.Program = MakePortable();
        main.App.GoTo(App.Services.Section.Settings, SettingsTab.General);
        Shoot(window, "Settings-updates");

        main.Settings.CheckForUpdates = false;
        await main.Update.StartAsync();
        Assert.Equal(0, github.Requests);
        main.Settings.CheckForUpdates = true;
        await main.Update.StartAsync();
        Assert.Equal(UpdateStage.Found, main.Update.Stage);
        await CloseAsync(window);
    }

    private static AppVersion Read(string text) => AppVersion.TryParse(text, out var version) ? version : throw new FormatException(text);

    private ProgramCopy MakePortable()
    {
        var folder = Path.Combine(Folder, "Программа");
        foreach (var (name, text) in new[]
        {
            ("UMC.exe", "прежняя"), (ProgramCopy.PortableMark, ""), ("ffmpeg/ffmpeg.exe", "прежний"), ("ffmpeg/avcodec-61.dll", "прежний"),
            ("data/settings.json", "мои"), ("заметки.txt", "заметки"),
        })
        {
            var path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        return ProgramCopy.Find(folder);
    }

    private static byte[] MakeArchiveBytes(string program = "UMC.exe")
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create))
        {
            foreach (var (name, text) in new[] { (program, "новая"), (ProgramCopy.PortableMark, ""), ("ffmpeg/ffmpeg.exe", "новый") })
            {
                using var writer = new StreamWriter(archive.CreateEntry($"{AppInfo.Name}/{name}").Open());
                writer.Write(text);
            }
        }

        return memory.ToArray();
    }

    private static string MakeArchive(string folder, string program = "UMC.exe")
    {
        var path = Path.Combine(Directory.CreateDirectory(folder).FullName, "новая.zip");
        File.WriteAllBytes(path, MakeArchiveBytes(program));
        return path;
    }

    /// <summary>Отвечает как GitHub, но без сети.</summary>
    private sealed class FakeGitHub : HttpMessageHandler
    {
        private readonly List<object> _releases = [];

        public FakeGitHub() => Source = new UpdateSource(new HttpClient(this));

        public UpdateSource Source { get; }
        public Dictionary<string, byte[]> Files { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public int Requests { get; private set; }

        public void Add(string tag, byte[] content, bool isPreview = true, bool isDraft = false, string? place = null)
        {
            var version = tag.TrimStart('v');
            var assets = new[] { $"UrosMovieCore-{version}-setup.exe", $"UrosMovieCore-{version}-portable.zip" }.Select(name =>
            {
                var url = (place ?? $"{UpdateSource.Repository}/releases/download/{tag}/") + name;
                Files[url] = content;
                return new
                {
                    name,
                    size = content.Length,
                    digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(content)),
                    browser_download_url = url,
                };
            });
            _releases.Add(new { tag_name = tag, draft = isDraft, prerelease = isPreview, assets = assets.ToArray() });
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            Assert.NotEmpty(request.Headers.UserAgent);
            var url = request.RequestUri!.AbsoluteUri;
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = url.StartsWith("https://api.github.com/", StringComparison.Ordinal)
                    ? new StringContent(JsonSerializer.Serialize(_releases))
                    : new ByteArrayContent(Files[url]),
            });
        }
    }
}
