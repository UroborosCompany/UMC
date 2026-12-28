// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

namespace UMC.Core.Montages;

public sealed partial record Montage
{
    /// <summary>
    /// Отделить звук куска главной дорожки: кусок остаётся на месте без звука, а звук встаёт
    /// на свою звуковую дорожку с того же места. Дальше дорожку можно двигать, приглушать
    /// и убирать, не трогая картинку.
    /// </summary>
    /// <param name="index">Номер куска на главной дорожке.</param>
    /// <returns>Ролик, номер куска на звуковой дорожке и номер самой дорожки; null – отделять нечего.</returns>
    public (Montage Montage, int Item, int Layer)? SplitSound(int index)
    {
        if (index < 0 || index >= Clips.Count)
        {
            return null;
        }

        var clip = Clips[index];
        // Уже отделён или звука нет – второй раз ничего не делаем.
        if (clip.IsSoundDetached || MontagePlanner.Chosen(clip, MontageAudio.Main).FirstOrDefault() is null)
        {
            return null;
        }

        var at = StartOf(index);
        var montage = this with
        {
            Clips = [.. Clips.Select((c, i) => i == index ? c with { IsSoundDetached = true } : c)],
        };

        // Отделённому звуку – своя дорожка: на чужую он не встанет, если там уже что-то лежит.
        var layer = montage.NextId;
        montage = montage.WithLayer(LayerKind.Audio, Name(clip));
        var item = new LayerItem(montage.NextId, at) { Clip = clip with { IsSoundDetached = false } };
        return (montage.With(layer, item), item.Id, layer);
    }

    /// <summary>Вернуть звук на место: кусок снова звучит сам, отдельная дорожка убирается.</summary>
    /// <param name="index">Номер куска на главной дорожке.</param>
    /// <param name="item">Номер куска, который отделили; ноль – искать по дорожкам.</param>
    public Montage JoinSound(int index, int item = 0)
    {
        if (index < 0 || index >= Clips.Count || !Clips[index].IsSoundDetached)
        {
            return this;
        }

        var found = item > 0
            ? Layers.SelectMany(l => l.Items).FirstOrDefault(i => i.Id == item)
            : Layers.Where(l => l.Kind == LayerKind.Audio)
                .SelectMany(l => l.Items)
                .FirstOrDefault(i => i.Clip is { IsSoundDetached: false } c
                    && c.Source.Path == Clips[index].Source.Path && i.At == StartOf(index));
        var montage = this with { Clips = [.. Clips.Select((c, i) => i == index ? c with { IsSoundDetached = false } : c)] };
        if (found is null)
        {
            return montage;
        }

        // Дорожка, с которой убрали кусок, опустела – её тоже убираем.
        var owner = LayerOf(found.Id)?.Id;
        montage = montage.Without(found.Id);
        return montage.Layers.Any(l => l.Id == owner && l.Items.Count == 0)
            ? montage with { Layers = [.. montage.Layers.Where(l => l.Id != owner || l.Items.Count > 0)] }
            : montage;
    }

    /// <summary>Куски, звук которых отделён: по номерам на главной дорожке.</summary>
    public IEnumerable<int> DetachedSounds => Enumerable.Range(0, Clips.Count).Where(i => Clips[i].IsSoundDetached);

    private static string Name(MontageClip clip) => clip.Source.Path.Split('/', '\\')[^1] is { Length: > 0 } name
        ? "звук: " + name
        : "звук куска";
}
