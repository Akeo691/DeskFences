using static DeskFences.Interop.Native;

namespace DeskFences.Services;

/// <summary>Menu Win32 (fecha ao clicar fora, o que um flyout XAML não faz numa janela que nunca é ativada).</summary>
static class PopupMenu
{
    /// <summary>Entradas com texto nulo viram separadores. Devolve o índice escolhido ou -1.</summary>
    public static int Show(nint owner, params (string? Text, bool Checked)[] entries)
    {
        var menu = CreatePopupMenu();
        for (var i = 0; i < entries.Length; i++)
            if (entries[i].Text is null) AppendMenu(menu, MF_SEPARATOR, 0, null);
            else AppendMenu(menu, entries[i].Checked ? 0x8u : MF_STRING, i + 1, entries[i].Text);
        GetCursorPos(out var p);
        SetForegroundWindow(owner);
        var chosen = TrackPopupMenu(menu, TPM_RETURNCMD, p.X, p.Y, 0, owner, 0);
        PostMessage(owner, WM_NULL, 0, 0);
        DestroyMenu(menu);
        return chosen - 1;
    }
}
