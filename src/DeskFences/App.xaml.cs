using DeskFences.Controls;
using DeskFences.Core;
using DeskFences.Interop;
using DeskFences.Services;
using Microsoft.UI.Xaml;

namespace DeskFences;

public sealed partial class App : Application
{
    readonly bool hideIcons;
    FenceManager? fences;
    TrayIcon? tray;

    public App(bool hideIcons)
    {
        this.hideIcons = hideIcons;
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        UnhandledException += (_, e) =>
        {
            // Um erro numa tela não fecha o app. Se ele cair mesmo assim, Program devolve os ícones.
            e.Handled = true;
            try { File.AppendAllText(Path.Combine(Config.ConfigPaths.Root, "erro.log"), $"{DateTime.Now:s} {e.Exception}\n"); }
            catch (IOException) { }
        };
        Shell.OleInitialize(0); // arrastar e soltar
        fences = new FenceManager();
        fences.ShowPalette = () => PaletteWindow.Toggle(fences);
        tray = new TrayIcon(fences, OpenSettings, Quit, Rebuild);
        fences.Start(tray.Hwnd);
        ApplyIcons();
        Updater.Exit = Quit;
        if (fences.Settings.CheckUpdates) Updater.CheckQuietly();
    }

    void OpenSettings() => SettingsWindow.Open(fences!, tray!, ApplyIcons);

    void ApplyIcons()
    {
        if (hideIcons && fences!.Settings.HideIcons) DesktopShell.HideIcons();
        else DesktopShell.RestoreIcons();
    }

    // O Explorer reiniciou: o Progman antigo (dono das cercas) não existe mais.
    void Rebuild()
    {
        fences?.Rebuild();
        ApplyIcons();
        // Logo depois do reinício a lista de ícones pode ainda não existir.
        _ = Task.Delay(3000).ContinueWith(_ => ApplyIcons(), TaskScheduler.FromCurrentSynchronizationContext());
    }

    void Quit()
    {
        DesktopShell.RestoreIcons();
        fences?.Save();
        fences?.Dispose();
        tray?.Dispose();
        // Desmontar as janelas XAML na saída travava o processo; tudo já foi salvo e os ícones voltaram.
        Environment.Exit(0);
    }
}
