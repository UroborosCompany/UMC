// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Diagnostics;
using UMC.Core.FFmpeg;

namespace UMC.Core.Conversion;

public enum QueueItemState
{
    Waiting,
    Running,
    Done,
    Failed,
}

/// <summary>Задача в очереди. Меняет её только <see cref="ConversionQueue"/>.</summary>
public sealed class QueueItem
{
    private readonly Stopwatch _time = new();

    internal QueueItem(ConversionPlan plan, string outputPath, bool overwrite)
    {
        Plan = plan;
        OutputPath = outputPath;
        Overwrite = overwrite;
    }

    /// <summary>План с тем устройством, которое работает или будет работать.</summary>
    public ConversionPlan Plan { get; internal set; }

    public string OutputPath { get; internal set; }

    /// <summary>Готовый файл сохранён под другим именем: заказанное оказалось занято.</summary>
    public bool IsRenamed { get; internal set; }
    public bool Overwrite { get; }
    public QueueItemState State { get; internal set; }

    /// <summary>Приостановлена сама задача, а не вся очередь.</summary>
    public bool IsHeld { get; internal set; }

    public ConversionProgress? Progress { get; internal set; }
    public ConversionResult? Result { get; internal set; }
    public ConversionException? Error { get; internal set; }

    /// <summary>Сколько задача работает, без пауз.</summary>
    public TimeSpan Elapsed => _time.Elapsed;

    internal PauseSwitch Pause { get; } = new();
    internal CancellationTokenSource? Cancellation { get; set; }

    internal void RunClock(bool run)
    {
        if (run)
        {
            _time.Start();
        }
        else
        {
            _time.Stop();
        }
    }

    internal void Reset()
    {
        State = QueueItemState.Waiting;
        IsHeld = false;
        Pause.IsPaused = false;
        Progress = null;
        Result = null;
        Error = null;
        _time.Reset();
    }
}

/// <summary>
/// Очередь задач: видеокарты и процессор работают одновременно, у каждого свой предел.
/// Ошибка в одной задаче не мешает остальным. Все вызовы — из потока интерфейса, события приходят туда же.
/// </summary>
public sealed class ConversionQueue(MediaConverter converter)
{
    private static readonly TimeSpan LongestShutDown = TimeSpan.FromSeconds(20);

    private readonly List<QueueItem> _items = [];
    private int _running;

    public IReadOnlyList<QueueItem> Items => _items;

    /// <summary>Очередь стоит: её ещё не запускали, приостановили или она закончилась.</summary>
    public bool IsPaused { get; private set; } = true;

    /// <summary>Сколько задач одновременно дать устройству; 0 — не использовать.</summary>
    public Func<VideoDevice, int> LimitFor { get; set; } = _ => 1;

    /// <summary>Если видеокарта не справилась, повторить на процессоре.</summary>
    public bool FallBackToCpu { get; set; } = true;

    /// <summary>Изменилось состояние или ход задачи.</summary>
    public event Action<QueueItem>? ItemChanged;

    /// <summary>Изменился состав, порядок или пауза очереди.</summary>
    public event Action? ListChanged;

    /// <summary>Последняя задача закончилась, ждать больше нечего.</summary>
    public event Action? Finished;

    public QueueItem Add(ConversionPlan plan, string outputPath, bool overwrite = false)
    {
        var item = new QueueItem(plan, outputPath, overwrite);
        _items.Add(item);
        ListChanged?.Invoke();
        StartWaiting();
        return item;
    }

    /// <summary>Запускает ожидающие задачи, а приостановленные продолжает.</summary>
    public void Start()
    {
        IsPaused = false;
        foreach (var item in _items)
        {
            ApplyPause(item);
        }

        ListChanged?.Invoke();
        StartWaiting();
    }

    public void PauseAll()
    {
        IsPaused = true;
        foreach (var item in _items)
        {
            ApplyPause(item);
        }

        ListChanged?.Invoke();
    }

    /// <summary>Останавливает всё; прерванные задачи снова ждут и начнутся сначала.</summary>
    public void StopAll()
    {
        IsPaused = true;
        foreach (var item in _items.Where(i => i.State == QueueItemState.Running))
        {
            item.Cancellation!.Cancel();
        }

        ListChanged?.Invoke();
    }

    /// <summary>Приостановить или продолжить одну задачу. Пока она стоит, её место занимает следующая.</summary>
    public void Hold(QueueItem item, bool hold)
    {
        if (item.State != QueueItemState.Running)
        {
            return;
        }

        item.IsHeld = hold;
        ApplyPause(item);
        ItemChanged?.Invoke(item);
        StartWaiting();
    }

    /// <summary>Возвращает задачу в ожидание. Закончившуюся очередь после этого нужно запустить.</summary>
    public void Retry(QueueItem item)
    {
        if (item.State != QueueItemState.Failed)
        {
            return;
        }

        item.Reset();
        ItemChanged?.Invoke(item);
        StartWaiting();
    }

    /// <summary>Убирает задачу; работающую сначала останавливает.</summary>
    public void Remove(QueueItem item)
    {
        if (!_items.Remove(item))
        {
            return;
        }

        item.Cancellation?.Cancel();
        ListChanged?.Invoke();
        StartWaiting();
    }

    /// <summary>Ставит ожидающую задачу на место другой ожидающей.</summary>
    public void Move(QueueItem item, QueueItem place)
    {
        var from = _items.IndexOf(item);
        var to = _items.IndexOf(place);
        if (from < 0 || to < 0 || from == to
            || item.State != QueueItemState.Waiting || place.State != QueueItemState.Waiting)
        {
            return;
        }

        _items.RemoveAt(from);
        _items.Insert(to, item);
        ListChanged?.Invoke();
    }

    /// <summary>Раздаёт задачи свободным устройствам. Вызывать и после изменения пределов.</summary>
    public void StartWaiting()
    {
        if (IsPaused)
        {
            return;
        }

        foreach (var item in _items.Where(i => i.State == QueueItemState.Waiting).ToList())
        {
            if (item.Plan.Device is null)
            {
                // Копирование нагружает только диск, поэтому по одному и отдельно от остальных.
                if (Busy(null) == 0)
                {
                    _ = RunAsync(item);
                }

                continue;
            }

            var allowed = item.Plan.Devices.Where(d => LimitFor(d) > 0).DefaultIfEmpty(VideoDevice.Cpu).ToList();
            var free = allowed.Where(d => Busy(d) < Math.Max(1, LimitFor(d))).Select(d => (VideoDevice?)d).FirstOrDefault();
            // Показываем, чего ждём, даже если набор разрешённых устройств поменялся.
            if ((free ?? (allowed.Contains(item.Plan.Device.Value) ? null : allowed[0])) is { } device && device != item.Plan.Device)
            {
                item.Plan = item.Plan.On(device);
                ItemChanged?.Invoke(item);
            }

            if (free is not null)
            {
                _ = RunAsync(item);
            }
        }
    }

    /// <summary>Останавливает всё и ждёт, пока уберутся временные файлы. Перед выходом из программы.
    /// Слишком долго не ждёт: остаток уберёт следующий запуск.</summary>
    public async Task ShutDownAsync()
    {
        StopAll();
        var time = Stopwatch.StartNew();
        // Считаем и те задачи, которые уже убрали из очереди: большой файл исчезает не сразу.
        while (_running > 0 && time.Elapsed < LongestShutDown)
        {
            await Task.Delay(50);
        }
    }

    private int Busy(VideoDevice? device) =>
        _items.Count(i => i is { State: QueueItemState.Running, IsHeld: false } && i.Plan.Device == device);

    private void ApplyPause(QueueItem item)
    {
        if (item.State == QueueItemState.Running)
        {
            var pause = IsPaused || item.IsHeld;
            item.Pause.IsPaused = pause;
            item.RunClock(!pause);
        }
    }

    private async Task RunAsync(QueueItem item)
    {
        using var cancellation = new CancellationTokenSource();
        item.Cancellation = cancellation;
        item.State = QueueItemState.Running;
        _running++;
        item.RunClock(true);
        ItemChanged?.Invoke(item);

        var progress = new Progress<ConversionProgress>(p =>
        {
            // Сообщения приходят с задержкой и могут догнать уже остановленную задачу.
            if (item.State != QueueItemState.Running || item.Cancellation != cancellation)
            {
                return;
            }

            if (p.FellBackToCpu && item.Plan.Device != VideoDevice.Cpu)
            {
                item.Plan = item.Plan.On(VideoDevice.Cpu);
            }

            item.Progress = p;
            ItemChanged?.Invoke(item);
        });

        try
        {
            var job = item.Plan.ToJob(item.OutputPath, item.Overwrite, FallBackToCpu);
            item.Result = await converter.RunAsync(job, progress, item.Pause, cancellation.Token);
            item.IsRenamed = item.Result.OutputPath != Path.GetFullPath(item.OutputPath);
            item.OutputPath = item.Result.OutputPath;
            if (item.Result.FellBackToCpu)
            {
                item.Plan = item.Plan.On(VideoDevice.Cpu);
            }

            item.State = QueueItemState.Done;
        }
        catch (OperationCanceledException)
        {
            item.Reset();
        }
        catch (ConversionException e)
        {
            item.Error = e;
            item.State = QueueItemState.Failed;
        }
        catch (Exception e)
        {
            // Непредвиденная ошибка не должна молча остановить очередь.
            item.Error = new ConversionException(ConversionError.Unknown, e.ToString(), e);
            item.State = QueueItemState.Failed;
        }

        _running--;
        item.RunClock(false);
        item.Cancellation = null;
        ItemChanged?.Invoke(item);
        StartWaiting();

        if (item.State is QueueItemState.Done or QueueItemState.Failed
            && _items.All(i => i.State is QueueItemState.Done or QueueItemState.Failed))
        {
            // Следующие задачи начнутся, только когда об этом попросят.
            IsPaused = true;
            ListChanged?.Invoke();
            Finished?.Invoke();
        }
    }
}
