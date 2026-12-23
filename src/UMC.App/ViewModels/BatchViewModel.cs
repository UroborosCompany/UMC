// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Файл в пакетной конвертации.</summary>
public sealed partial class BatchFile(string path) : ObservableObject
{
    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileName(path);

    /// <summary>null, пока файл читается или если это не субтитры.</summary>
    public SubtitleFile? File { get; private set; }

    /// <summary>«SubRip, Windows-1251» или что с файлом не так.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = Strings.BatchReading;

    [ObservableProperty]
    public partial bool IsBad { get; private set; }

    public async Task ReadAsync()
    {
        try
        {
            File = await Task.Run(() => SubtitleFiles.Read(Path));
            Note = Texts.Join(File.FormatName, File.Encoding?.Name);
        }
        catch (Exception e) when (e is SubtitleException or IOException or UnauthorizedAccessException)
        {
            Note = Texts.Error(e);
            IsBad = true;
        }
    }
}

/// <summary>Конвертация нескольких файлов субтитров сразу.</summary>
public sealed partial class BatchViewModel : ObservableObject
{
    private static readonly double[] KnownRates = [23.976, 24, 25, 29.97, 30, 50, 59.94, 60];

    private readonly AppServices _app;
    private Task _reading = Task.CompletedTask;

    public BatchViewModel(AppServices app)
    {
        _app = app;
        Kind = new Picker(SubtitleKind.All.Select(k => new Choice(k, k.Name)), SubtitleKind.SubRip, _ => Refresh());
        Encoding = new Picker(
            [new("UTF-8", "UTF-8"), new(null, Strings.EncodingSource), new("windows-1251", "Windows-1251")],
            app.Settings.SubtitleEncoding,
            _ => Refresh());
        Rate = new Picker(Rates(), SubtitleContent.DefaultFrameRate);
        Folder = app.Settings.OutputFolder;
    }

    public ObservableCollection<BatchFile> Files { get; } = [];
    public Picker Kind { get; }
    public Picker Encoding { get; }
    public Picker Rate { get; }

    /// <summary>Папка для готовых файлов; null — рядом с исходными.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderText), nameof(HasFolder))]
    public partial string? Folder { get; set; }

    public string FolderText => Folder ?? Strings.NextToSource;
    public bool HasFolder => Folder is not null;
    public bool HasFiles => Files.Count > 0;

    /// <summary>Частота кадров нужна, только если время записано кадрами.</summary>
    public bool NeedsRate => ((SubtitleKind)Kind.Value!).IsFrameBased || Files.Any(f => f.File is { NeedsFrameRate: true });

    /// <summary>XML и WebVTT бывают только в UTF-8.</summary>
    public bool CanSetEncoding =>
        SubtitleFiles.EncodingFor((SubtitleKind)Kind.Value!, TextEncoding.Named("windows-1251")) != TextEncoding.Utf8;

    public static IEnumerable<Choice> Rates() => KnownRates.Select(ToChoice);

    public static Choice ToChoice(double rate) => new(rate, Texts.Fill(Strings.Fps, rate.ToString("0.###")));

    public void Add(IEnumerable<string> paths)
    {
        var added = paths
            .Where(p => Files.All(f => !f.Path.Equals(p, StringComparison.OrdinalIgnoreCase)))
            .Select(p => new BatchFile(p))
            .ToList();
        added.ForEach(Files.Add);
        Refresh();
        _reading = Task.WhenAll(_reading, ReadAsync(added));
    }

    /// <summary>Что мешает начать; null, если всё готово.</summary>
    public string? Check() => Files.Any(f => !f.IsBad) ? null : Strings.BatchNone;

    public async Task RunAsync()
    {
        await _reading;
        var files = Files.Where(f => f.File is not null).Select(f => f.File!).ToList();
        var kind = (SubtitleKind)Kind.Value!;
        var names = new OutputNames(files.Select(f => f.Path));
        var rule = _app.Settings.IfExists;
        var existing = files.Where(f => names.WouldReplace(Wanted(f))).ToList();
        if (rule == ExistingFile.Ask && existing.Count > 0)
        {
            var answer = await _app.AskAboutExistingAsync(Path.GetFileName(Wanted(existing[0])), existing.Count);
            if (answer is null)
            {
                return;
            }

            rule = answer == "replace" ? ExistingFile.Replace : rule;
            files = answer == "skip" ? [.. files.Except(existing)] : files;
        }

        var rate = (double)Rate.Value!;
        var chosen = (string?)Encoding.Value;
        var errors = new StringBuilder();
        string? last = null;
        var done = 0;
        var inUtf8 = 0;
        await Task.Run(() =>
        {
            foreach (var file in files)
            {
                try
                {
                    var source = file.NeedsFrameRate ? SubtitleFiles.Read(file.Path, file.Encoding, rate) : file;
                    var content = (source.Content with { FrameRate = source.Content.FrameRate ?? rate }).ConvertTo(kind);
                    var text = content.ToText(Path.GetFileNameWithoutExtension(file.Path));
                    if (!content.IsTextKept(text))
                    {
                        errors.AppendLine($"{Path.GetFileName(file.Path)}: {Texts.Fill(Strings.LossyText, kind.Name)}");
                        continue;
                    }

                    var encoding = SubtitleFiles.EncodingFor(
                        kind,
                        chosen is null ? file.Encoding ?? TextEncoding.Utf8 : TextEncoding.Named(chosen));
                    if (encoding.Missing(text).Length > 0)
                    {
                        encoding = TextEncoding.Utf8;
                        inUtf8++;
                    }

                    last = names.Take(Wanted(file), rule == ExistingFile.Replace, _ => []);
                    SubtitleFiles.Write(last, text, encoding);
                    done++;
                }
                catch (Exception e) when (e is SubtitleException or IOException or UnauthorizedAccessException)
                {
                    errors.AppendLine($"{Path.GetFileName(file.Path)}: {Texts.Error(e)}");
                }
            }
        });

        foreach (var bad in Files.Where(f => f.IsBad))
        {
            errors.AppendLine($"{bad.Name}: {bad.Note}");
        }

        _app.Show(
            Texts.Fill(Strings.BatchDone, done, files.Count + Files.Count(f => f.IsBad)),
            last is null ? null : Strings.OpenFolder,
            () => SystemActions.ShowInFolder(last!));
        if (inUtf8 > 0)
        {
            _app.Show(Texts.Fill(Strings.BatchUtf8, TextEncoding.Named(chosen ?? "utf-8").Name, inUtf8));
        }

        if (errors.Length > 0)
        {
            await _app.AskAsync(new DialogViewModel(Strings.BatchErrors) { Document = errors.ToString().TrimEnd() }
                .With("ok", Strings.Close, isPrimary: true));
        }

        string Wanted(SubtitleFile file) => OutputNames.Wanted(file.Path, Folder, kind.Extension);
    }

    private async Task ReadAsync(List<BatchFile> files)
    {
        foreach (var file in files)
        {
            await file.ReadAsync();
        }

        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(NeedsRate));
        OnPropertyChanged(nameof(CanSetEncoding));
    }

    [RelayCommand]
    private void Remove(BatchFile file)
    {
        Files.Remove(file);
        Refresh();
    }

    [RelayCommand]
    private async Task AddFiles()
    {
        var files = await _app.Storage!.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.AddFiles,
            AllowMultiple = true,
            FileTypeFilter =
            [
                new(Strings.FilterSubtitles) { Patterns = [.. SubtitleKind.Extensions.Order().Select(e => "*" + e)] },
                new(Strings.FilterAll) { Patterns = ["*"] },
            ],
        });
        Add(files.Select(f => f.TryGetLocalPath()).OfType<string>());
    }

    [RelayCommand]
    private async Task ChooseFolder()
    {
        var folders = await _app.Storage!.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Strings.BatchFolder });
        Folder = folders.Count > 0 && folders[0].TryGetLocalPath() is { } path ? path : Folder;
    }

    [RelayCommand]
    private void UseSourceFolder() => Folder = null;
}
