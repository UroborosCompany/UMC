// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Collections.Frozen;

namespace UMC.App.Controls;

public enum IconKind
{
    None,
    Converter,
    Queue,
    Subtitles,
    Settings,
    Minimize,
    Maximize,
    Close,
    Arrow,
    AddFile,
    AddFolder,
    Remove,
    Trash,
    Folder,
    DropIn,
    Bolt,
    Chip,
    Card,
    Warning,
    Stopped,
    Check,
    Star,
    Pen,
    Left,
    Right,
    Up,
    Down,
    Play,
    Pause,
    Stop,
    FullScreen,
    Volume,
    Loop,
    Plus,
    SetStartAndShift,
    SetStart,
    SetEnd,
    Horizontal,
    Vertical,
    Follow,
    Center,
    More,
    Balance,
    Unbreak,
    Place,
    Italic,
    New,
    Open,
    Save,
    Find,
    Replace,
    Fix,
    Gear,
    Layout,
    Help,
    Extract,
    Embed,
    Again,
    Grip,
    Video,
    Audio,
    Copy,
    Disk,
    Spinner,
    Minus,
    Scissors,
    Undo,
    Redo,
    Magnet,
    Flag,
    Ripple,
    Text,
    Eye,
    EyeOff,
    VolumeOff,
    Lock,
    Unlock,
    ArrowLeft,
    ArrowRight,
}

internal enum StrokeKind
{
    Line,
    Dash,
    Fill,
    Both,

    /// <summary>Линия цвета фона поверх закрашенной фигуры.</summary>
    Cut,
}

/// <summary>Значки из макета. Сетка 24×24, толщина линии 1,5.</summary>
internal static class IconShapes
{
    public static FrozenDictionary<IconKind, (StrokeKind Kind, string Path)[]> All { get; } =
        new Dictionary<IconKind, (StrokeKind, string)[]>
        {
            [IconKind.Converter] =
            [
                (StrokeKind.Line, "M4 8.5h14.5M15 5l3.5 3.5L15 12M20 15.5H5.5M9 12l-3.5 3.5L9 19"),
            ],
            [IconKind.Queue] =
            [
                (StrokeKind.Line, "M4 6h16M4 12h16M4 18h9M16.5 15.5v5l4-2.5z"),
            ],
            [IconKind.Subtitles] =
            [
                (StrokeKind.Line, "M5 5h14a2 2 0 0 1 2 2v10a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-10a2 2 0 0 1 2 -2z"),
                (StrokeKind.Line, "M6.5 15h6M15 15h2.5M6.5 11.5h3M12 11.5h5.5"),
            ],
            [IconKind.Settings] =
            [
                (StrokeKind.Line, "M4 7h9M18 7h2M4 17h2M11 17h9"),
                (StrokeKind.Line, "M13 7a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0 -5 0z"),
                (StrokeKind.Line, "M6 17a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0 -5 0z"),
            ],
            [IconKind.Minimize] =
            [
                (StrokeKind.Line, "M4 12h16"),
            ],
            [IconKind.Maximize] =
            [
                (StrokeKind.Line, "M5 5h14v14H5z"),
            ],
            [IconKind.Close] =
            [
                (StrokeKind.Line, "M6 6l12 12M18 6 6 18"),
            ],
            [IconKind.Arrow] =
            [
                (StrokeKind.Line, "M3 12h17M14 6l6 6-6 6"),
            ],
            [IconKind.AddFile] =
            [
                (StrokeKind.Line, "M13 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h4M13 3l6 6v3M13 3v6h6M17.5 15v6M14.5 18h6"),
            ],
            [IconKind.AddFolder] =
            [
                (StrokeKind.Line, "M11 19H4.5A1.5 1.5 0 0 1 3 17.5v-11A1.5 1.5 0 0 1 4.5 5H9l2.5 2.5h8A1.5 1.5 0 0 1 21 9v3M17.5 15v6M14.5 18h6"),
            ],
            [IconKind.Remove] =
            [
                (StrokeKind.Line, "M6 12h12"),
                (StrokeKind.Line, "M3 12a9 9 0 1 0 18 0a9 9 0 1 0 -18 0z"),
            ],
            [IconKind.Trash] =
            [
                (StrokeKind.Line, "M4 6.5h16M9 6.5V4h6v2.5M6 6.5l1 14h10l1-14M10 10.5v6M14 10.5v6"),
            ],
            [IconKind.Folder] =
            [
                (StrokeKind.Line, "M4.5 19A1.5 1.5 0 0 1 3 17.5v-11A1.5 1.5 0 0 1 4.5 5H9l2.5 2.5h8A1.5 1.5 0 0 1 21 9v8.5a1.5 1.5 0 0 1-1.5 1.5z"),
            ],
            [IconKind.DropIn] =
            [
                (StrokeKind.Line, "M12 3v11M7.5 9.5 12 14l4.5-4.5M4 15v4a1.5 1.5 0 0 0 1.5 1.5h13A1.5 1.5 0 0 0 20 19v-4"),
            ],
            [IconKind.Bolt] =
            [
                (StrokeKind.Line, "M13 3 5 13.5h6L10.5 21 19 10h-6.5z"),
            ],
            [IconKind.Chip] =
            [
                (StrokeKind.Line, "M7.5 6h9a1.5 1.5 0 0 1 1.5 1.5v9a1.5 1.5 0 0 1 -1.5 1.5h-9a1.5 1.5 0 0 1 -1.5 -1.5v-9a1.5 1.5 0 0 1 1.5 -1.5z"),
                (StrokeKind.Line, "M9.5 9.5h5v5h-5zM9 6V3M15 6V3M9 21v-3M15 21v-3M6 9H3M6 15H3M21 9h-3M21 15h-3"),
            ],
            [IconKind.Card] =
            [
                (StrokeKind.Line, "M3 4v16M3 6.5h17A1 1 0 0 1 21 7.5v8a1 1 0 0 1-1 1H3M6.5 16.5v2.5h7v-2.5"),
                (StrokeKind.Line, "M11.7 11.5a2.8 2.8 0 1 0 5.6 0a2.8 2.8 0 1 0 -5.6 0z"),
                (StrokeKind.Line, "M6.5 9.5v4"),
            ],
            [IconKind.Warning] =
            [
                (StrokeKind.Line, "M12 4 2.8 20h18.4zM12 10v5M12 17.5v.1"),
            ],
            [IconKind.Stopped] =
            [
                (StrokeKind.Line, "M3 12a9 9 0 1 0 18 0a9 9 0 1 0 -18 0z"),
                (StrokeKind.Line, "m9 9 6 6M15 9l-6 6"),
            ],
            [IconKind.Check] =
            [
                (StrokeKind.Line, "m5 12.5 4.5 4.5L19 7.5"),
            ],
            [IconKind.Star] =
            [
                (StrokeKind.Line, "m12 3.5 2.6 5.4 5.9.8-4.3 4.1 1 5.9-5.2-2.8-5.2 2.8 1-5.9L3.5 9.7l5.9-.8z"),
            ],
            [IconKind.Pen] =
            [
                (StrokeKind.Line, "M4 20l1-4.5L16.5 4 20 7.5 8.5 19zM14 6.5l3.5 3.5"),
            ],
            [IconKind.Left] =
            [
                (StrokeKind.Line, "m14.5 6-6 6 6 6"),
            ],
            [IconKind.Right] =
            [
                (StrokeKind.Line, "m9.5 6 6 6-6 6"),
            ],
            [IconKind.Up] =
            [
                (StrokeKind.Line, "m5 15 7-7 7 7"),
            ],
            [IconKind.Down] =
            [
                (StrokeKind.Line, "m5 9 7 7 7-7"),
            ],
            [IconKind.Play] =
            [
                (StrokeKind.Fill, "M7 4.5v15L20 12z"),
            ],
            [IconKind.Pause] =
            [
                (StrokeKind.Fill, "M6.5 5h4v14h-4zM13.5 5h4v14h-4z"),
            ],
            [IconKind.Stop] =
            [
                (StrokeKind.Fill, "M6.5 5.5h11a1 1 0 0 1 1 1v11a1 1 0 0 1 -1 1h-11a1 1 0 0 1 -1 -1v-11a1 1 0 0 1 1 -1z"),
            ],
            [IconKind.FullScreen] =
            [
                (StrokeKind.Line, "M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5"),
            ],
            [IconKind.Volume] =
            [
                (StrokeKind.Both, "M3.5 9.5v5h3.5l5 4.5V5L7 9.5z"),
                (StrokeKind.Line, "M15.5 9a4.2 4.2 0 0 1 0 6M18 6.5a7.8 7.8 0 0 1 0 11"),
            ],
            [IconKind.VolumeOff] =
            [
                (StrokeKind.Line, "M4 9.5v5h3.5L12 18.5v-13L7.5 9.5zM16 10l4.5 4.5M20.5 10 16 14.5"),
            ],
            [IconKind.Magnet] =
            [
                (StrokeKind.Line, "M6 4v8a6 6 0 0 0 12 0V4h-4v8a2 2 0 0 1-4 0V4zM6 8h4M14 8h4"),
            ],
            [IconKind.Flag] =
            [
                (StrokeKind.Line, "M6 21V4h12l-3 4 3 4H6"),
            ],
            [IconKind.Ripple] =
            [
                (StrokeKind.Line, "M4 5v14M20 12H9M13 8l-4 4 4 4"),
            ],
            [IconKind.Text] =
            [
                (StrokeKind.Line, "M5 7V5h14v2M12 5v14M9 19h6"),
            ],
            [IconKind.Eye] =
            [
                (StrokeKind.Line, "M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12zM12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z"),
            ],
            [IconKind.EyeOff] =
            [
                (StrokeKind.Line, "M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12zM4 4l16 16"),
            ],
            [IconKind.Lock] =
            [
                (StrokeKind.Line, "M6 11h12v9H6zM8.5 11V8a3.5 3.5 0 0 1 7 0v3"),
            ],
            [IconKind.Unlock] =
            [
                (StrokeKind.Line, "M6 11h12v9H6zM8.5 11V7a3.5 3.5 0 0 1 6.8-1.2"),
            ],
            [IconKind.Loop] =
            [
                (StrokeKind.Line, "M19.5 12a7.5 7.5 0 1 1-2.2-5.3L19.5 9M19.5 4v5h-5"),
            ],
            [IconKind.Plus] =
            [
                (StrokeKind.Line, "M12 5v14M5 12h14"),
            ],
            [IconKind.SetStartAndShift] =
            [
                (StrokeKind.Line, "M4 5v14M8 12h12M15 7l5 5-5 5"),
            ],
            [IconKind.SetStart] =
            [
                (StrokeKind.Both, "M2.9 12a2.6 2.6 0 1 0 5.2 0a2.6 2.6 0 1 0 -5.2 0z"),
                (StrokeKind.Line, "M8 12h13"),
            ],
            [IconKind.SetEnd] =
            [
                (StrokeKind.Both, "M15.9 12a2.6 2.6 0 1 0 5.2 0a2.6 2.6 0 1 0 -5.2 0z"),
                (StrokeKind.Line, "M3 12h13"),
            ],
            [IconKind.Horizontal] =
            [
                (StrokeKind.Line, "M3 12h18M7 8l-4 4 4 4M17 8l4 4-4 4"),
            ],
            [IconKind.Vertical] =
            [
                (StrokeKind.Line, "M12 3v18M8 7l4-4 4 4M8 17l4 4 4-4"),
            ],
            [IconKind.Follow] =
            [
                (StrokeKind.Line, "M8 16H4.5V4.5H16V8"),
                (StrokeKind.Line, "M8 8h11.5v11.5H8z"),
                (StrokeKind.Fill, "M12 11v5.5l4.2-2.7z"),
            ],
            [IconKind.Center] =
            [
                (StrokeKind.Line, "M12 3v18M5 9h14M8 15h8"),
            ],
            [IconKind.More] =
            [
                (StrokeKind.Fill, "M10.3 5.5a1.7 1.7 0 1 0 3.4 0a1.7 1.7 0 1 0 -3.4 0z"),
                (StrokeKind.Fill, "M10.3 12a1.7 1.7 0 1 0 3.4 0a1.7 1.7 0 1 0 -3.4 0z"),
                (StrokeKind.Fill, "M10.3 18.5a1.7 1.7 0 1 0 3.4 0a1.7 1.7 0 1 0 -3.4 0z"),
            ],
            [IconKind.Balance] =
            [
                (StrokeKind.Line, "M12 4v15M7.5 20h9M5 7h14M5 7l-2.8 6.5h5.6zM19 7l-2.8 6.5h5.6z"),
            ],
            [IconKind.Unbreak] =
            [
                (StrokeKind.Line, "M3.5 8h6M3.5 12h6M3.5 16h6M12 12h3.5M14 9.8l2.2 2.2-2.2 2.2M18.5 12h2.5"),
            ],
            [IconKind.Place] =
            [
                (StrokeKind.Line, "M4.5 5h15a1.5 1.5 0 0 1 1.5 1.5v11a1.5 1.5 0 0 1 -1.5 1.5h-15a1.5 1.5 0 0 1 -1.5 -1.5v-11a1.5 1.5 0 0 1 1.5 -1.5z"),
                (StrokeKind.Line, "M8 15.8h8M12 7.5v5M10 9.3l2-2 2 2"),
            ],
            [IconKind.Italic] =
            [
                (StrokeKind.Line, "M10 5h7M7 19h7M14 5l-4 14"),
            ],
            [IconKind.New] =
            [
                (StrokeKind.Line, "M6 9.5V4.5A1.5 1.5 0 0 1 7.5 3H14l5 5v11.5A1.5 1.5 0 0 1 17.5 21H13M14 3v5h5"),
                (StrokeKind.Fill, "M2.4 17a4.6 4.6 0 1 0 9.2 0a4.6 4.6 0 1 0 -9.2 0z"),
                (StrokeKind.Cut, "M7 14.7v4.6M4.7 17h4.6"),
            ],
            [IconKind.Open] =
            [
                (StrokeKind.Line, "M3.5 18.8V6A1.5 1.5 0 0 1 5 4.5h4.3l2.2 2.5h7A1.5 1.5 0 0 1 20 8.5v2M3.5 18.8l2.3-7.2a1.5 1.5 0 0 1 1.4-1.1h13.3a1 1 0 0 1 1 1.3l-2 6.6a1.5 1.5 0 0 1-1.4 1.1H4a.5.5 0 0 1-.5-.7z"),
            ],
            [IconKind.Save] =
            [
                (StrokeKind.Line, "M5 3.5h11.5l4 4V19a1.5 1.5 0 0 1-1.5 1.5H5A1.5 1.5 0 0 1 3.5 19V5A1.5 1.5 0 0 1 5 3.5zM7.5 3.5V9h8V3.5M7 20.5v-7h10v7"),
            ],
            [IconKind.Find] =
            [
                (StrokeKind.Line, "M3.5 10.5a7 7 0 1 0 14 0a7 7 0 1 0 -14 0z"),
                (StrokeKind.Line, "M15.7 15.7 21 21"),
            ],
            [IconKind.Replace] =
            [
                (StrokeKind.Line, "M4 10.5a8.2 8.2 0 0 1 14.5-3.8M19 3v4.2h-4.2"),
                (StrokeKind.Dash, "M20 13.5a8.2 8.2 0 0 1-14.5 3.8M5 21v-4.2h4.2"),
            ],
            [IconKind.Fix] =
            [
                (StrokeKind.Line, "M3 5.5h18M3 9.5h18M3 13.5h7.5M3 17.5h7"),
                (StrokeKind.Fill, "M12.3 16.5a4.7 4.7 0 1 0 9.4 0a4.7 4.7 0 1 0 -9.4 0z"),
                (StrokeKind.Cut, "m14.9 16.6 1.5 1.5 2.8-3"),
            ],
            [IconKind.Gear] =
            [
                (StrokeKind.Line, "M10.39 5.29 10.44 2.93 13.56 2.93 13.61 5.29 15.61 6.12 17.31 4.49 19.51 6.69 17.88 8.39 18.71 10.39 21.07 10.44 21.07 13.56 18.71 13.61 17.88 15.61 19.51 17.31 17.31 19.51 15.61 17.88 13.61 18.71 13.56 21.07 10.44 21.07 10.39 18.71 8.39 17.88 6.69 19.51 4.49 17.31 6.12 15.61 5.29 13.61 2.93 13.56 2.93 10.44 5.29 10.39 6.12 8.39 4.49 6.69 6.69 4.49 8.39 6.12z"),
                (StrokeKind.Line, "M9 12a3 3 0 1 0 6 0a3 3 0 1 0 -6 0z"),
            ],
            [IconKind.Layout] =
            [
                (StrokeKind.Line, "M4.5 4.5h15a1.5 1.5 0 0 1 1.5 1.5v12a1.5 1.5 0 0 1 -1.5 1.5h-15a1.5 1.5 0 0 1 -1.5 -1.5v-12a1.5 1.5 0 0 1 1.5 -1.5z"),
                (StrokeKind.Line, "M3 14h18M12 4.5V14"),
            ],
            [IconKind.Help] =
            [
                (StrokeKind.Line, "M2.8 12a9.2 9.2 0 1 0 18.4 0a9.2 9.2 0 1 0 -18.4 0z"),
                (StrokeKind.Line, "M9.3 9.6a2.7 2.7 0 1 1 4 2.4c-.9.5-1.3 1.1-1.3 2.1M12 16.8v.1"),
            ],
            [IconKind.Extract] =
            [
                (StrokeKind.Line, "M4.5 4h15a1.5 1.5 0 0 1 1.5 1.5v7a1.5 1.5 0 0 1 -1.5 1.5h-15a1.5 1.5 0 0 1 -1.5 -1.5v-7a1.5 1.5 0 0 1 1.5 -1.5z"),
                (StrokeKind.Line, "M6.5 11h7M12 14v7M8.5 17.5 12 21l3.5-3.5"),
            ],
            [IconKind.Embed] =
            [
                (StrokeKind.Line, "M4.5 10h15a1.5 1.5 0 0 1 1.5 1.5v7.5a1.5 1.5 0 0 1 -1.5 1.5h-15a1.5 1.5 0 0 1 -1.5 -1.5v-7.5a1.5 1.5 0 0 1 1.5 -1.5z"),
                (StrokeKind.Line, "M6.5 17h7M12 2.5v9M8.5 8 12 11.5 15.5 8"),
            ],
            [IconKind.Scissors] =
            [
                (StrokeKind.Line, "M8.7 6.5a2.7 2.7 0 1 1-5.4 0a2.7 2.7 0 1 1 5.4 0zM8.7 17.5a2.7 2.7 0 1 1-5.4 0a2.7 2.7 0 1 1 5.4 0zM8.3 8L20 17.5M8.3 16L20 6.5"),
            ],
            [IconKind.Undo] =
            [
                (StrokeKind.Line, "M4 9.5h10a5.5 5.5 0 0 1 0 11H8M8 5L3.5 9.5L8 14"),
            ],
            [IconKind.Redo] =
            [
                (StrokeKind.Line, "M20 9.5H10a5.5 5.5 0 0 0 0 11h6M16 5l4.5 4.5L16 14"),
            ],
            [IconKind.Again] =
            [
                (StrokeKind.Line, "M4.5 12a7.5 7.5 0 1 0 2.2-5.3L4.5 9M4.5 4v5h5"),
            ],
            [IconKind.Grip] =
            [
                (StrokeKind.Fill, "M7.5 6a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0 -3 0z"),
                (StrokeKind.Fill, "M13.5 6a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0 -3 0z"),
                (StrokeKind.Fill, "M7.5 12a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0 -3 0z"),
                (StrokeKind.Fill, "M13.5 12a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0 -3 0z"),
                (StrokeKind.Fill, "M7.5 18a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0 -3 0z"),
                (StrokeKind.Fill, "M13.5 18a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0 -3 0z"),
            ],
            [IconKind.Video] =
            [
                (StrokeKind.Line, "M4.5 5h15a1.5 1.5 0 0 1 1.5 1.5v11a1.5 1.5 0 0 1 -1.5 1.5h-15a1.5 1.5 0 0 1 -1.5 -1.5v-11a1.5 1.5 0 0 1 1.5 -1.5z"),
                (StrokeKind.Line, "M7 5v14M17 5v14M3 9.7h4M3 14.3h4M17 9.7h4M17 14.3h4"),
            ],
            [IconKind.Audio] =
            [
                (StrokeKind.Line, "M9 17.5V5.5l10-2v12"),
                (StrokeKind.Line, "M4 17.5a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0 -5 0z"),
                (StrokeKind.Line, "M14 15.5a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0 -5 0z"),
            ],
            [IconKind.Copy] =
            [
                (StrokeKind.Line, "M8 8h12v12H8zM16 8V4H4v12h4"),
            ],
            [IconKind.Disk] =
            [
                (StrokeKind.Line, "M3 14.5 6 5h12l3 9.5V19H3zM3 14.5h18M17.5 16.8v.1"),
            ],
            [IconKind.Spinner] =
            [
                (StrokeKind.Line, "M12 3a9 9 0 1 0 9 9"),
            ],
            [IconKind.Minus] =
            [
                (StrokeKind.Line, "M4.5 12h15"),
            ],
            [IconKind.ArrowLeft] =
            [
                (StrokeKind.Line, "M14.5 5 7.5 12l7 7"),
            ],
            [IconKind.ArrowRight] =
            [
                (StrokeKind.Line, "M9.5 5l7 7-7 7"),
            ],
        }.ToFrozenDictionary();
}
