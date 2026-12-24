// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using UMC.App.Services;
using UMC.Core;
using UMC.Core.Conversion;
using Xunit;

namespace UMC.Tests;

/// <summary>Имена файлов, хранение настроек и тексты интерфейса.</summary>
public sealed class ServicesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("UMC ").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Output_never_replaces_a_source_or_another_result()
    {
        var source = Create("Фильм.mp4");
        var names = new OutputNames([source]);
        var wanted = OutputNames.Wanted(source, null, "mp4");

        Assert.False(names.WouldReplace(wanted));
        Assert.Equal(PathOf("Фильм (2).mp4"), names.Take(wanted, replace: true, NoSideFiles));
        Assert.Equal(PathOf("Фильм (3).mp4"), names.Take(wanted, replace: true, NoSideFiles));
    }

    [Fact]
    public void Existing_file_is_replaced_only_when_allowed()
    {
        var existing = Create("Фильм.mkv");

        Assert.True(new OutputNames([]).WouldReplace(existing));
        Assert.Equal(PathOf("Фильм (2).mkv"), new OutputNames([]).Take(existing, replace: false, NoSideFiles));
        Assert.Equal(existing, new OutputNames([]).Take(existing, replace: true, NoSideFiles));
    }

    [Fact]
    public void Number_is_added_when_side_subtitles_already_exist()
    {
        Create("Фильм.ru.srt");

        var path = new OutputNames([]).Take(PathOf("Фильм.avi"), replace: false, p => [Path.ChangeExtension(p, ".ru.srt")]);

        Assert.Equal(PathOf("Фильм (2).avi"), path);
    }

    [Fact]
    public void Settings_survive_a_restart_and_a_broken_file_is_kept_aside()
    {
        var path = PathOf("settings.json");
        var file = new JsonFile<AppSettings>(path);
        Assert.Null(file.Load().OutputFolder);

        var settings = new AppSettings { OutputFolder = @"D:\Видео", PreferredCard = VideoDevice.Amd };
        settings.For(VideoDevice.Nvidia).Jobs = 3;
        file.Save(settings);
        var loaded = file.Load();
        Assert.Equal(@"D:\Видео", loaded.OutputFolder);
        Assert.Equal(VideoDevice.Amd, loaded.PreferredCard);
        Assert.Equal(3, loaded.For(VideoDevice.Nvidia).Jobs);

        File.WriteAllText(path, "{ \"OutputFolder\": ");
        Assert.Null(file.Load().OutputFolder);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Theory]
    [InlineData(0.4, "1 с")]
    [InlineData(76, "1 мин 16 с")]
    [InlineData(120, "2 мин")]
    [InlineData(3590, "59 мин")]
    [InlineData(6000, "1 ч 40 мин")]
    public void Length_is_readable(double seconds, string expected) =>
        Assert.Equal(expected, InRussian(() => Texts.Length(TimeSpan.FromSeconds(seconds))).Replace('\u00A0', ' '));

    [Theory]
    [InlineData(1, "файл")]
    [InlineData(3, "файла")]
    [InlineData(5, "файлов")]
    [InlineData(12, "файлов")]
    [InlineData(21, "файл")]
    [InlineData(112, "файлов")]
    public void Files_are_counted_in_russian(int count, string expected) =>
        Assert.Equal(expected, InRussian(() => Texts.Files(count)));

    [Theory]
    [InlineData(1920, 800, "1080p")]
    [InlineData(3840, 2160, "4K")]
    [InlineData(720, 1280, "720p")]
    [InlineData(720, 576, "576p")]
    public void Resolution_has_a_familiar_name(int width, int height, string expected) =>
        Assert.Equal(expected, Texts.Resolution(width, height));

    [Fact]
    public void Portable_version_keeps_settings_nearby()
    {
        Assert.EndsWith("UrosMovieCore", AppServices.FolderFor(_folder), StringComparison.Ordinal);
        Create(UMC.Core.Updates.ProgramCopy.PortableMark);
        Assert.Equal(PathOf("data"), AppServices.FolderFor(_folder));
        Assert.Empty(Directory.GetFiles(PathOf("data")));

        // Записать рядом нельзя: здесь вместо папки лежит файл.
        Directory.Delete(PathOf("data"));
        Create("data");
        Assert.NotEqual(PathOf("data"), AppServices.FolderFor(_folder));
    }

    private static string InRussian(Func<string> read)
    {
        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ru-RU");
        try
        {
            return read();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }
    }

    private static IEnumerable<string> NoSideFiles(string path) => [];

    private string PathOf(string name) => Path.Combine(_folder, name);

    private string Create(string name)
    {
        File.WriteAllText(PathOf(name), "");
        return PathOf(name);
    }
}
