// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using CommunityToolkit.Mvvm.ComponentModel;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.Core.Conversion;
using UMC.Core.Media;
using UMC.Core.Subtitles;

namespace UMC.App.ViewModels;

/// <summary>Диалог «Добавить субтитры в видео»: новой дорожкой или прямо в картинку.</summary>
public sealed partial class EmbedViewModel : ObservableObject
{
    private static readonly string[] Languages =
    [
        "rus", "eng", "ukr", "bel", "kaz", "deu", "fra", "spa", "ita", "por", "pol", "ces", "slk", "bul", "srp", "hrv", "ron", "hun",
        "ell", "tur", "ara", "heb", "fas", "hin", "jpn", "kor", "zho", "vie", "tha", "ind", "swe", "nor", "dan", "fin", "nld", "est",
        "lav", "lit", "hye", "kat", "aze", "uzb",
    ];

    private readonly AppServices _app;
    private readonly MediaInfo _media;
    private readonly SubtitleContent _content;
    private readonly string _name;

    /// <param name="name">Имя файла субтитров.</param>
    /// <param name="language">Язык дорожки, из которой взяты субтитры; null — определить по тексту.</param>
    public EmbedViewModel(AppServices app, MediaInfo media, SubtitleContent content, string name, string? language)
    {
        _app = app;
        _media = media;
        _content = content;
        _name = name;

        language ??= content.DetectLanguage();
        // У одного языка бывает два кода: «fre» и «fra». Сравниваем названия.
        var known = Languages.FirstOrDefault(l => Texts.Language(l) == Texts.Language(language)) ?? language;
        Language = new Picker(
            [
                new Choice(null, Strings.LanguageNone),
                .. Languages.Append(known).OfType<string>().Distinct()
                    .Select(l => new Choice(l, Texts.Capital(Texts.Language(l) ?? l)))
                    .OrderBy(c => c.Text, StringComparer.CurrentCulture),
            ],
            known);

        var plan = BurnPlan(null);
        Device = new Picker(
            plan.Devices.Append(VideoDevice.Cpu).Distinct()
                .Select(d => new Choice(d, d == VideoDevice.Cpu ? Strings.Processor : app.Hardware.Cards.GetValueOrDefault(d, Texts.Name(d)))),
            plan.Device,
            _ => ShowBurnHint());
        Size = new Picker([new(null, Strings.EmbedSizeMedium), new(21, Strings.EmbedSizeLarge), new(13, Strings.EmbedSizeSmall)], null);

        var track = TrackPlan();
        Way = new Picker(
            [
                new Choice(false, Strings.EmbedTrack)
                {
                    Note = Texts.Fill(Strings.EmbedTrackHint, Texts.Name(track.Container), Texts.Length(app.Estimator.Estimate(track).Time)),
                },
                new Choice(true, Strings.EmbedBurn),
            ],
            false,
            _ =>
            {
                OnPropertyChanged(nameof(IsBurned));
                OnPropertyChanged(nameof(CanSetSize));
                OnPropertyChanged(nameof(UsesStyles));
            });
        ShowBurnHint();
    }

    /// <summary>true — вшить в картинку.</summary>
    public Picker Way { get; }
    public Picker Language { get; }
    public Picker Device { get; }
    public Picker Size { get; }

    public bool IsBurned => (bool)Way.Value!;
    public bool CanSetSize => IsBurned && !_content.Kind.HasAssTags;
    public bool UsesStyles => IsBurned && _content.Kind.HasAssTags;

    [ObservableProperty]
    public partial bool IsDefault { get; set; } = true;

    public ConversionPlan Plan() => IsBurned ? BurnPlan((VideoDevice)Device.Value!) : TrackPlan();

    private ConversionPlan TrackPlan() => SubtitleEmbedding.AsTrack(_media, _content, _name, (string?)Language.Value, IsDefault);

    private ConversionPlan BurnPlan(VideoDevice? device) => SubtitleEmbedding.Burned(
        _media,
        _content,
        _name,
        (int?)Size?.Value,
        new ConversionPlanner(_app.Encoders, _app.Settings.PreferredCard),
        device);

    private void ShowBurnHint()
    {
        var plan = BurnPlan((VideoDevice)Device.Value!);
        Way.Find(true).Note = Texts.Fill(
            Strings.EmbedBurnHint, Texts.Name(plan.Container), Texts.Length(_app.Estimator.Estimate(plan).Time));
    }
}
