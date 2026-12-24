// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using UMC.App.Resources;
using UMC.App.Services;
using UMC.App.ViewModels;
using UMC.App.Views;
using UMC.Core;
using UMC.Core.FFmpeg;
using UMC.Core.Updates;

namespace UMC.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new AppServices(AppServices.FolderFor(AppContext.BaseDirectory), FfmpegTools.Find());
            // Из-за ошибки в одной команде не должны пропасть очередь и несохранённые субтитры.
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                services.Report(e.Exception);
            };
            TaskScheduler.UnobservedTaskException += (_, e) => services.Errors.Write(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => services.Errors.Write((Exception)e.ExceptionObject);
            UseLanguage(services.Settings.Culture());
            ApplyTheme(services.Settings.Theme);
            var main = new MainViewModel(services, ApplyTheme);
            desktop.MainWindow = new MainWindow { DataContext = main };
            _ = main.StartAsync();
            _ = main.Update.StartAsync();
            _ = Task.Run(services.Temporary.CleanAsync);
            if (desktop.Args is [ProgramCopy.UpdatedWord])
            {
                services.Show(Texts.Fill(Strings.UpdateDone, AppInfo.Version));
            }
            else if (desktop.Args is [ProgramCopy.NotUpdatedWord])
            {
                services.Show(Strings.UpdateNotDone, Strings.ShowDetails, () => SystemActions.ShowInFolder(services.Errors.FilePath));
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static void UseLanguage(CultureInfo culture)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    public void ApplyTheme(AppTheme theme) => RequestedThemeVariant = theme switch
    {
        AppTheme.Dark => ThemeVariant.Dark,
        AppTheme.Light => ThemeVariant.Light,
        _ => ThemeVariant.Default,
    };
}
