// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace UMC.App.Views;

public partial class DialogView : UserControl
{
    public DialogView() => InitializeComponent();

    /// <summary>Поле ввода или главная кнопка сразу готовы к работе с клавиатуры.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (Body.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() is { } search)
        {
            search.Focus();
            search.SelectAll();
        }
        else if (Field.IsEffectivelyVisible)
        {
            Field.Focus();
            Field.SelectAll();
        }
        else
        {
            this.GetVisualDescendants().OfType<Button>().LastOrDefault(b => b.Classes.Contains("btn"))?.Focus(NavigationMethod.Unspecified);
        }
    }
}
