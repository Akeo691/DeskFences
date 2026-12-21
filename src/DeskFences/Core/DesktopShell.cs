using DeskFences.Interop;
using static DeskFences.Interop.Native;

namespace DeskFences.Core;

/// <summary>Acesso às janelas do desktop do Explorer. Só altera a visibilidade do SysListView32; nenhum arquivo é tocado.</summary>
static class DesktopShell
{
    delegate void WinEventProc(nint hook, uint evt, nint hwnd, int obj, int child, uint thread, uint time);
    static nint hook;

    // O Explorer reexibe a lista sozinho (troca de tela, "Mostrar ícones", reinício): esconde de novo.
    static readonly WinEventProc shown = (_, _, hwnd, obj, _, _, _) =>
    {
        if (hook != 0 && obj == 0 && hwnd == IconList()) ShowWindow(hwnd, SW_HIDE);
    };

    [System.Runtime.InteropServices.DllImport("user32")] static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc proc, uint process, uint thread, uint flags);
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool UnhookWinEvent(nint hook);
    [System.Runtime.InteropServices.DllImport("user32")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);

    public static nint Progman => FindWindow("Progman", null);

    static nint IconList()
    {
        var view = FindWindowEx(Progman, 0, "SHELLDLL_DefView", null);
        // Em builds antigos o DefView pode estar sob um WorkerW de topo.
        for (nint w = 0; view == 0 && (w = FindWindowEx(0, w, "WorkerW", null)) != 0;)
            view = FindWindowEx(w, 0, "SHELLDLL_DefView", null);
        return view == 0 ? 0 : FindWindowEx(view, 0, "SysListView32", null);
    }

    /// <summary>Chamar na thread da interface: os avisos do Explorer chegam pela fila dela.</summary>
    public static void HideIcons()
    {
        Unhook();
        GetWindowThreadProcessId(Progman, out var explorer);
        if (explorer != 0) hook = SetWinEventHook(0x8002, 0x8002, 0, shown, explorer, 0, 0); // EVENT_OBJECT_SHOW
        var list = IconList();
        if (list != 0) ShowWindow(list, SW_HIDE);
    }

    public static void RestoreIcons()
    {
        Unhook();
        // Vale também quando quem escondeu foi uma execução anterior, encerrada à força.
        // Só respeita quem desligou "Mostrar ícones da área de trabalho" no próprio Windows.
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
        if (key?.GetValue("HideIcons") is not 1) ForceRestoreIcons();
    }

    static void Unhook()
    {
        if (hook != 0) UnhookWinEvent(hook);
        hook = 0;
    }

    public static bool ForceRestoreIcons()
    {
        var list = IconList();
        if (list == 0) return false;
        ShowWindow(list, SW_SHOW);
        return true;
    }

    /// <summary>
    /// Ancora a janela no desktop: pertence ao Progman (sobrevive ao Win+D), fica no fundo,
    /// fora do Alt+Tab e da barra de tarefas. Evita SetParent entre processos, que uniria as filas de entrada.
    /// </summary>
    public static void Anchor(nint hwnd, int x, int y, int width, int height)
    {
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, Progman);
        SetWindowPos(hwnd, HWND_BOTTOM, x, y, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        FenceHost.Lower(hwnd);
    }
}
