// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using Avalonia.Controls;

namespace UMC.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // Содержимое не шире 900 и прижато влево.
        Resources["PaneWidth"] = Math.Min(900, e.NewSize.Width - 56);
    }
}
