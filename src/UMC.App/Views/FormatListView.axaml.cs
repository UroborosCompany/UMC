// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using UMC.App.ViewModels;

namespace UMC.App.Views;

public partial class FormatListView : UserControl
{
    public FormatListView()
    {
        InitializeComponent();
        Kinds.SelectionChanged += (_, _) =>
        {
            if (Kinds.SelectedItem is { } kind)
            {
                Kinds.ScrollIntoView(kind);
            }
        };

        // Стрелки листают список, не уводя курсор из поля поиска.
        Search.KeyDown += (_, e) =>
        {
            var step = e.Key switch { Key.Down => 1, Key.Up => -1, _ => 0 };
            if (step != 0 && Kinds.ItemCount > 0)
            {
                Kinds.SelectedIndex = Math.Clamp(Kinds.SelectedIndex + step, 0, Kinds.ItemCount - 1);
                e.Handled = true;
            }
        };
        Kinds.DoubleTapped += (_, _) => (this.FindAncestorOfType<DialogView>()?.DataContext as DialogViewModel)?.ConfirmCommand.Execute(null);
    }
}
