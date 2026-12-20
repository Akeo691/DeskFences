using DeskFences.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace DeskFences;

static class Program
{
    /// <summary>Argumentos: --restore (mostra os ícones e sai) · --selftest · --no-hide (não oculta os ícones; para testes).</summary>
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        // Antes de qualquer inicialização do WinUI: tem que funcionar mesmo com o resto quebrado.
        if (args.Contains("--restore"))
            return DesktopShell.ForceRestoreIcons() ? 0 : 1;

        if (args.Contains("--selftest"))
            {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Interop.Shell.OleInitialize(0);
            return SelfTest.Run();
        }

        using var single = new Mutex(true, @"Local\DeskFences", out var first);
        if (!first)
        {
            // Abrir o programa de novo (atalho) mostra a janela da instância que já roda.
            var tray = Interop.Native.FindWindow(Services.TrayIcon.ClassName, null);
            AllowSetForegroundWindow(-1);
            Interop.Native.PostMessage(tray, Services.TrayIcon.WM_OPEN, 0, 0);
            return 0;
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) => DesktopShell.RestoreIcons();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => DesktopShell.RestoreIcons();
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                new App(hideIcons: !args.Contains("--no-hide"));
            });
        }
        finally
        {
            DesktopShell.RestoreIcons();
        }
        return 0;
    }
}

