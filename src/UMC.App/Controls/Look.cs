// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia;
using Avalonia.Controls;

namespace UMC.App.Controls;

/// <summary>Смысл цвета. Сами цвета заданы в Styles/Controls.axaml.</summary>
public enum Tone
{
    None,
    Good,
    Warn,
    Bad,
    Dim,
}

/// <summary>Переносит смысл цвета из модели в классы стилей: good, warn, bad, dim.</summary>
public static class Look
{
    public static readonly AttachedProperty<Tone> ToneProperty =
        AvaloniaProperty.RegisterAttached<Control, Tone>("Tone", typeof(Look));

    static Look() => ToneProperty.Changed.AddClassHandler<Control>((control, change) =>
    {
        control.Classes.Set(Class((Tone)change.OldValue!), false);
        control.Classes.Set(Class((Tone)change.NewValue!), true);
    });

    public static Tone GetTone(Control control) => control.GetValue(ToneProperty);

    public static void SetTone(Control control, Tone value) => control.SetValue(ToneProperty, value);

    private static string Class(Tone tone) => tone.ToString().ToLowerInvariant();
}
