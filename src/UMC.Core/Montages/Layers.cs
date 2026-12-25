// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using UMC.Core.Media;

namespace UMC.Core.Montages;

public enum LayerKind
{
    Text,
    Video,
    Audio,
}

/// <summary>Переключатели дорожки.</summary>
/// <param name="Gain">Громкость дорожки в децибелах: 0 – как в исходнике.</param>
/// <param name="IsVoice">Здесь говорят: под эту дорожку остальные могут становиться тише.</param>
/// <param name="IsDucked">Дорожка становится тише, когда говорят.</param>
public readonly record struct TrackState(bool IsHidden = false, bool IsMuted = false, bool IsLocked = false, int Gain = 0, bool IsVoice = false, bool IsDucked = false);

/// <summary>Место видео поверх главной дорожки.</summary>
/// <param name="Size">Сколько процентов ширины и высоты ролика ему отвести.</param>
/// <param name="X">Сдвиг середины вправо в процентах ширины.</param>
/// <param name="Y">Сдвиг середины вниз в процентах высоты.</param>
/// <param name="Opacity">Непрозрачность в процентах.</param>
/// <param name="Rotate">Поворот по часовой стрелке, градусы.</param>
public sealed record ItemFrame(
    int Size = 100, int X = 0, int Y = 0, int Opacity = 100, int Rotate = 0, ItemShape Shape = ItemShape.Whole, BlendMode Blend = BlendMode.Normal)
{
    public static ItemFrame Full { get; } = new();

    /// <summary>У куска задана форма или наложение.</summary>
    public bool IsShaped => Shape is not ItemShape.Whole || Blend is not BlendMode.Normal;
}

/// <summary>Какой формы кусок на дорожке: видно только то, что внутри неё.</summary>
public enum ItemShape
{
    /// <summary>Весь кусок.</summary>
    Whole,

    /// <summary>Прямоугольник со скруглёнными углами.</summary>
    Rounded,

    /// <summary>Круг или овал по меньшей стороне.</summary>
    Circle,
}

/// <summary>Как кусок ложится на то, что под ним.</summary>
public enum BlendMode
{
    /// <summary>Обычное: кусок закрывает то, что под ним.</summary>
    Normal,

    Multiply,
    Screen,
    Overlay,
    SoftLight,
    Difference,
}

/// <summary>Кусок дополнительной дорожки: видео, звук или текст.</summary>
/// <param name="At">С какого места ролика начинается.</param>
public sealed record LayerItem(int Id, TimeSpan At)
{
    /// <summary>null у текста.</summary>
    public MontageClip? Clip { get; init; }

    /// <summary>null у видео и звука.</summary>
    public MontageCaption? Text { get; init; }

    /// <summary>Сколько виден текст.</summary>
    public TimeSpan TextLength { get; init; } = TimeSpan.FromSeconds(4);

    public ItemFrame Frame { get; init; } = ItemFrame.Full;

    /// <summary>Куда кусок едет по ходу времени. Пустое – стоит на месте.</summary>
    public Motion Motion { get; init; } = Motion.None;

    /// <summary>Вырезание фона у видео.</summary>
    public ChromaKey Key { get; init; } = ChromaKey.Off;

    /// <summary>Кусок двигается или повёрнут: простой дорожки мало.</summary>
    public bool HasMotion => Motion.HasKeys || Frame.Rotate != 0;

    /// <summary>Плавное появление картинки и звука; ноль – сразу.</summary>
    public TimeSpan FadeIn { get; init; }

    public TimeSpan FadeOut { get; init; }

    public TimeSpan Length => Clip?.Length ?? TextLength;
    public TimeSpan End => At + Length;
}

/// <summary>Дополнительная дорожка. Куски на ней не накладываются друг на друга.</summary>
/// <param name="Items">По порядку времени.</param>
public sealed record MontageLayer(int Id, LayerKind Kind, string Name, IReadOnlyList<LayerItem> Items)
{
    public TrackState State { get; init; }

    /// <summary>Куски видны в ролике.</summary>
    internal bool IsSeen => Kind != LayerKind.Audio && !State.IsHidden && Items.Count > 0;

    /// <summary>Куски слышны в ролике.</summary>
    internal bool IsHeard => Kind != LayerKind.Text && !State.IsMuted && Items.Count > 0;

    /// <summary>Ставит кусок на ближайшее свободное место не раньше заказанного. Прежний с тем же номером заменяется.</summary>
    internal MontageLayer Put(LayerItem item)
    {
        var others = Items.Where(i => i.Id != item.Id).ToList();
        var at = item.At > TimeSpan.Zero ? item.At : TimeSpan.Zero;
        foreach (var other in others)
        {
            if (at < other.End && at + item.Length > other.At)
            {
                at = other.End;
            }
        }

        others.Add(item with { At = at });
        return this with { Items = [.. others.OrderBy(i => i.At)] };
    }
}

/// <summary>Метка на линейке: заметка о месте ролика. В готовый файл не попадает.</summary>
/// <param name="Color">Цвет вида «FFB74D».</param>
public sealed record MontageMark(TimeSpan At, string Note, string Color = MontageMark.DefaultColor)
{
    public const string DefaultColor = "FFB74D";
}

public sealed partial record Montage
{
    /// <summary>Дополнительные дорожки сверху вниз: текст, видео, звук. Верхнее видео закрывает нижнее, главная дорожка ниже всех видео.</summary>
    public IReadOnlyList<MontageLayer> Layers { get; init; } = [];

    /// <summary>Переключатели главной дорожки. Здесь обычно говорят.</summary>
    public TrackState Main { get; init; } = new(IsVoice: true);

    /// <summary>Насколько тише становятся дорожки, когда говорят: от 0 до 24 дБ.</summary>
    public int Duck { get; init; } = 12;

    /// <summary>Метки по порядку времени.</summary>
    public IReadOnlyList<MontageMark> Marks { get; init; } = [];

    /// <summary>Ролик длится, пока есть что показать. Звук его не продлевает: музыка кончается вместе с картинкой.</summary>
    public TimeSpan Length => Layers.Where(l => l.IsSeen).SelectMany(l => l.Items).Select(i => i.End).Append(MainLength).Max();

    /// <summary>Длина вместе с тем, что скрыто или не вошло в ролик.</summary>
    public TimeSpan FullLength => Layers.SelectMany(l => l.Items).Select(i => i.End).Append(Length).Max();

    /// <summary>Главной дорожки мало: ролик собирается слоями, и его придётся кодировать заново.</summary>
    public bool IsLayered => Main.IsHidden || Main.IsMuted || Layers.Any(l => l.IsSeen || l.IsHeard)
        || Clips.Any(c => c.Gap > TimeSpan.Zero || c.Applied.IsMotionChanged);

    /// <summary>Все видео и звук ролика.</summary>
    public IEnumerable<MediaInfo> Sources => Clips.Concat(Layers.SelectMany(l => l.Items).Select(i => i.Clip).OfType<MontageClip>()).Select(c => c.Source);

    public LayerItem? Find(int item) => Layers.SelectMany(l => l.Items).FirstOrDefault(i => i.Id == item);

    public MontageLayer? LayerOf(int item) => Layers.FirstOrDefault(l => l.Items.Any(i => i.Id == item));

    /// <summary>Номер для новой дорожки или нового куска.</summary>
    public int NextId => Layers.SelectMany(l => l.Items.Select(i => i.Id).Prepend(l.Id)).DefaultIfEmpty().Max() + 1;

    /// <summary>Добавляет пустую дорожку к дорожкам того же вида: видео и текст сверху, звук снизу.</summary>
    public Montage WithLayer(LayerKind kind, string name)
    {
        var layers = Layers.ToList();
        var place = kind == LayerKind.Audio ? layers.Count : layers.Count(l => l.Kind < kind);
        layers.Insert(place, new MontageLayer(NextId, kind, name, []));
        return this with { Layers = layers };
    }

    public Montage With(MontageLayer layer) => this with { Layers = [.. Layers.Select(l => l.Id == layer.Id ? layer : l)] };

    /// <summary>Ставит кусок на дорожку; с прежней он убирается.</summary>
    public Montage With(int layer, LayerItem item) =>
        this with { Layers = [.. Layers.Select(l => l.Id == layer ? l.Put(item) : l.Items.Any(i => i.Id == item.Id) ? Drop(l, item.Id) : l)] };

    /// <summary>Меняет кусок, не сдвигая его. Если он стал длиннее, следующие на его дорожке отодвигаются.</summary>
    public Montage Replace(LayerItem item) => this with
    {
        Layers = [.. Layers.Select(l =>
        {
            if (l.Items.All(i => i.Id != item.Id))
            {
                return l;
            }

            var end = item.End;
            return l with
            {
                Items = [.. l.Items.Select(i =>
                {
                    if (i.Id == item.Id || i.At < item.At)
                    {
                        return i.Id == item.Id ? item : i;
                    }

                    var moved = i.At < end ? i with { At = end } : i;
                    end = moved.End;
                    return moved;
                })],
            };
        })],
    };

    public Montage Without(int item) => this with { Layers = [.. Layers.Select(l => l.Items.Any(i => i.Id == item) ? Drop(l, item) : l)] };

    private static MontageLayer Drop(MontageLayer layer, int item) => layer with { Items = [.. layer.Items.Where(i => i.Id != item)] };

    /// <summary>Убирает кусок с главной дорожки.</summary>
    /// <param name="isClosed">Сдвинуть остальное на его место; иначе там останется пусто.</param>
    public Montage Take(int index, bool isClosed)
    {
        var clips = Clips.ToList();
        if (!isClosed && index + 1 < clips.Count)
        {
            clips[index + 1] = clips[index + 1] with { Gap = Positive(StartOf(index + 1) - EndOf(index - 1)) };
        }

        clips.RemoveAt(index);
        return this with { Clips = clips };
    }

    /// <summary>Ставит кусок на главную дорожку.</summary>
    /// <param name="isPushing">Раздвинуть соседей; иначе кусок займёт свободное место, если оно есть.</param>
    /// <returns>Номер, который он получил.</returns>
    public (Montage Montage, int Index) Insert(MontageClip clip, TimeSpan at, bool isPushing)
    {
        var index = Enumerable.Range(0, Clips.Count).Count(i => StartOf(i) + (Clips[i].Length / 2) <= at);
        var before = EndOf(index - 1);
        var clips = Clips.ToList();
        clip = clip with { Gap = TimeSpan.Zero };
        if (!isPushing)
        {
            if (index == clips.Count)
            {
                clip = clip with { Gap = Positive(at - before) };
            }
            else
            {
                var room = Positive(StartOf(index) - before - clip.Length);
                var gap = Positive(at - before);
                gap = gap < room ? gap : room;
                clip = clip with { Gap = gap };
                clips[index] = clips[index] with { Gap = room - gap };
            }
        }

        clips.Insert(index, clip);
        return (this with { Clips = clips }, index);
    }

    /// <summary>
    /// После правки главной дорожки двигает остальное следом: текст и звук остаются у того же места видео.
    /// То, что целиком лежало над вырезанным, вырезается вместе с ним. Запертые дорожки стоят на месте.
    /// </summary>
    /// <param name="before">Ролик до правки.</param>
    public Montage Follow(Montage before)
    {
        if ((Layers.Count == 0 && Marks.Count == 0) || before.Clips.SequenceEqual(Clips))
        {
            return this;
        }

        var (old, now) = (before.Clips, Clips);
        var (head, tail) = Same(old, now);
        var (from, to) = (before.PlaceOf(old.Count - tail), PlaceOf(now.Count - tail));
        var isSameCount = old.Count == now.Count;
        return this with
        {
            Layers = [.. Layers.Select(l => l.State.IsLocked ? l : Move(l))],
            Marks = [.. Marks.Select(m => Shift(m.At, m.At) is { } at ? m with { At = at } : null).OfType<MontageMark>().OrderBy(m => m.At)],
        };

        MontageLayer Move(MontageLayer layer)
        {
            var end = TimeSpan.Zero;
            List<LayerItem> items = [];
            foreach (var item in layer.Items)
            {
                if (Shift(item.At, item.End) is { } at)
                {
                    at = at < end ? end : at;
                    items.Add(at == item.At ? item : item with { At = at });
                    end = items[^1].End;
                }
            }

            return items.SequenceEqual(layer.Items) ? layer : layer with { Items = items };
        }

        // null, если отрезок целиком лежал над вырезанным.
        TimeSpan? Shift(TimeSpan at, TimeSpan end)
        {
            if (at >= from)
            {
                return Positive(at + to - from);
            }

            for (var i = head; i < old.Count - tail; i++)
            {
                var start = before.StartOf(i);
                if (at < start || at >= start + old[i].Length)
                {
                    continue;
                }

                if (old.Count > now.Count)
                {
                    return end <= start + old[i].Length ? null : to;
                }

                if (!isSameCount || old[i].Source.Path != now[i].Source.Path || (old[i].Start != now[i].Start && old[i].End != now[i].End))
                {
                    return at;
                }

                var (first, last) = (InFile(at), InFile(end));
                if (last <= now[i].Start || first > now[i].End || (first == now[i].End && end > at))
                {
                    return null;
                }

                return StartOf(i) + ((first < now[i].Start ? TimeSpan.Zero : first - now[i].Start) / now[i].Speed);

                TimeSpan InFile(TimeSpan time) => old[i].Start + ((time - start) * old[i].Speed);
            }

            return at;
        }
    }

    /// <summary>После правки главной дорожки возвращает следующие куски туда, где они стояли, если место для них осталось.</summary>
    /// <param name="before">Ролик до правки.</param>
    public Montage Keep(Montage before)
    {
        var (_, tail) = Same(before.Clips, Clips);
        if (tail == 0)
        {
            return this;
        }

        var index = Clips.Count - tail;
        var place = before.StartOf(before.Clips.Count - tail);
        return StartOf(index) == place ? this : With(index, Clips[index] with { Gap = Positive(place - EndOf(index - 1)) });
    }

    /// <summary>Сколько кусков в начале и в конце не изменилось.</summary>
    private static (int Head, int Tail) Same(IReadOnlyList<MontageClip> old, IReadOnlyList<MontageClip> now)
    {
        var most = Math.Min(old.Count, now.Count);
        var head = 0;
        while (head < most && old[head].Equals(now[head]))
        {
            head++;
        }

        var tail = 0;
        while (tail < most - head && old[^(tail + 1)].Equals(now[^(tail + 1)]))
        {
            tail++;
        }

        return (head, tail);
    }

    /// <summary>Картинка, звук и длина те же: отличаться могут только пометки, метки, имена и замки.</summary>
    public bool LooksLike(Montage other) =>
        Clips.Select(c => c.Plain).SequenceEqual(other.Clips.Select(c => c.Plain))
        && Main with { IsLocked = false } == other.Main with { IsLocked = false }
        && Layers.Count == other.Layers.Count
        && Layers.Zip(other.Layers).All(p => p.First.Kind == p.Second.Kind
            && p.First.State with { IsLocked = false } == p.Second.State with { IsLocked = false }
            && p.First.Items.Select(Plain).SequenceEqual(p.Second.Items.Select(Plain)))
        && this with { Clips = other.Clips, Layers = other.Layers, Main = other.Main, Marks = other.Marks } == other;

    private static LayerItem Plain(LayerItem item) => item with { Id = 0, Clip = item.Clip?.Plain };

    /// <summary>Где кончается кусок, если считать переход частью каждого из соседей.</summary>
    public TimeSpan EndOf(int index) => index < 0 ? TimeSpan.Zero : StartOf(index) + Clips[index].Length;

    /// <summary>Начало куска, а у последнего номера – конец дорожки.</summary>
    private TimeSpan PlaceOf(int index) => index < Clips.Count ? StartOf(index) : MainLength;

    private static TimeSpan Positive(TimeSpan time) => time > TimeSpan.Zero ? time : TimeSpan.Zero;
}
