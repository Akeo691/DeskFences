using DeskFences.Interop;
using static DeskFences.Interop.Native;

namespace DeskFences.Core;

/// <summary>Acesso às janelas do desktop do Explorer. Só altera a visibilidade do SysListView32; nenhum arquivo é tocado.</summary>
static class DesktopShell
{
    static bool hiddenByUs;

    public static nint Progman => FindWindow("Progman", null);

    static nint IconList()
    {
        var view = FindWindowEx(Progman, 0, "SHELLDLL_DefView", null);
        // Em builds antigos o DefView pode estar sob um WorkerW de topo.
        for (nint w = 0; view == 0 && (w = FindWindowEx(0, w, "WorkerW", null)) != 0;)
            view = FindWindowEx(w, 0, "SHELLDLL_DefView", null);
        return view == 0 ? 0 : FindWindowEx(view, 0, "SysListView32", null);
    }

    public static void HideIcons()
    {
        var list = IconList();
        // Se o usuário já deixou os ícones ocultos no Explorer, não "restaurar" depois.
        if (list == 0 || !IsWindowVisible(list)) return;
        ShowWindow(list, SW_HIDE);
        hiddenByUs = true;
    }

    public static void RestoreIcons()
    {
        if (!hiddenByUs) return;
        ForceRestoreIcons();
        hiddenByUs = false;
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
