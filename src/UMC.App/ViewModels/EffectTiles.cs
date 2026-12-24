// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using UMC.Core.Montages;

namespace UMC.App.ViewModels;

/// <summary>Миниатюры, готовые для показа.</summary>
public sealed class TileSheet
{
    public TileSheet(PreviewSheet sheet)
    {
        Count = sheet.Count;
        Frames = [.. sheet.Frames.Select(f => Read(f, sheet.Count))];
    }

    public IReadOnlyList<Bitmap> Frames { get; }
    public int Count { get; }

    private static Bitmap Read(byte[] pixels, int count)
    {
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(
                PixelFormat.Bgra8888,
                AlphaFormat.Opaque,
                pin.AddrOfPinnedObject(),
                new PixelSize(MontagePreviews.Width, MontagePreviews.Height * count),
                new Vector(96, 96),
                MontagePreviews.Width * 4);
        }
        finally
        {
            pin.Free();
        }
    }
}

/// <summary>Вариант с миниатюрой.</summary>
/// <param name="index">Которая по счёту миниатюра.</param>
/// <param name="rest">Кадр, который виден без движения.</param>
public sealed partial class TileChoice(object value, string text, int index, int rest = 0) : Choice(value, text)
{
    public int Index { get; } = index;
    public int Rest { get; } = rest;

    [ObservableProperty]
    public partial TileSheet? Sheet { get; set; }
}

/// <summary>Держит миниатюры вариантов свежими. Прежние остаются на экране, пока не готовы новые.</summary>
public sealed class EffectTiles(Picker picker) : IDisposable
{
    // Пока тянут ползунок, переделывать миниатюры незачем.
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(250);

    private object? _key;
    private CancellationTokenSource? _work;
    private bool _hasSheet;

    /// <param name="key">От чего зависит картинка. Если ничего не изменилось, миниатюры не переделываются.</param>
    public async Task ShowAsync(object key, Func<CancellationToken, Task<PreviewSheet?>> make)
    {
        if (key.Equals(_key))
        {
            return;
        }

        _work?.Cancel();
        var work = _work = new CancellationTokenSource();
        _key = key;
        try
        {
            if (_hasSheet)
            {
                await Task.Delay(Delay, work.Token);
            }

            var sheet = await make(work.Token);
            work.Token.ThrowIfCancellationRequested();
            if (sheet is null)
            {
                return;
            }

            _hasSheet = true;
            var images = new TileSheet(sheet);
            foreach (var choice in picker.Choices.OfType<TileChoice>())
            {
                choice.Sheet = images;
            }
        }
        catch (OperationCanceledException)
        {
            // Уже нужны другие миниатюры.
        }
        catch (Exception e) when (e is IOException or Win32Exception)
        {
            // Файл пропал: останутся прежние миниатюры и подписи.
        }
    }

    public void Dispose() => _work?.Cancel();
}
