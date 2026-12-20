using System.Runtime.InteropServices;
using DeskFences.Core;
using DeskFences.Models;
using static DeskFences.Interop.Native;

namespace DeskFences.Services;

/// <summary>
/// Janela Win32 oculta: ícone da bandeja, atalhos globais, reinício do Explorer,
/// mudança de resolução e pedido de abrir a janela (segunda execução).
/// </summary>
sealed class TrayIcon : IDisposable
{
    public const string ClassName = "DeskFences.Tray";
    public const uint WM_OPEN = WM_APP + 2;
    const uint WM_TRAY = WM_APP + 1, WM_DISPLAYCHANGE = 0x7E, WM_HOTKEY = 0x312, WM_SETTINGCHANGE = 0x1A;
    const nint SPI_SETWORKAREA = 0x2F;
    enum Cmd { Open = 1, NewFence, Portal, Palette, Privacy, Hide, Icons, Row, SaveSnapshot, RestoreSnapshot, Exit }

    readonly WndProc proc; // mantém o delegate vivo enquanto a janela existir
    readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    readonly FenceManager manager;
    readonly Action open, exit, explorerRestarted;
    readonly nint hwnd;
    public nint Hwnd => hwnd;
    public string FailedHotkeys { get; private set; } = "";

    public TrayIcon(FenceManager manager, Action open, Action exit, Action explorerRestarted)
    {
        (this.manager, this.open, this.exit, this.explorerRestarted) = (manager, open, exit, explorerRestarted);
        proc = Handle;
        var wc = new WNDCLASS { lpfnWndProc = proc, lpszClassName = ClassName };
        RegisterClass(ref wc);
        // Janela de topo (não message-only) para receber o broadcast TaskbarCreated.
        hwnd = CreateWindowEx((uint)WS_EX_TOOLWINDOW, ClassName, ClassName, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        Notify(NIM_ADD);
        RegisterHotkeys(manager.Settings);
    }

    public void RegisterHotkeys(Settings settings)
    {
        var failed = new List<string>();
        var keys = new[] { settings.PaletteKey, settings.PeekKey, settings.PrivacyKey };
        for (var i = 0; i < keys.Length; i++)
        {
            UnregisterHotKey(hwnd, i + 1);
            if (keys[i].Length == 0) continue;
            if (!TryParse(keys[i], out var mods, out var key) || !RegisterHotKey(hwnd, i + 1, mods | 0x4000, key)) failed.Add(keys[i]);
        }
        FailedHotkeys = string.Join(", ", failed);
    }

    /// <summary>"Ctrl+Alt+Space" → modificadores e tecla virtual.</summary>
    public static bool TryParse(string text, out uint mods, out uint key)
    {
        (mods, key) = (0, 0);
        foreach (var part in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = part.ToUpperInvariant();
            if (name == "ALT") mods |= 1;
            else if (name is "CTRL" or "CONTROL") mods |= 2;
            else if (name == "SHIFT") mods |= 4;
            else if (name == "WIN") mods |= 8;
            else if (name is "SPACE" or "ESPAÇO") key = 0x20;
            else if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0])) key = name[0];
            else if (name.StartsWith('F') && int.TryParse(name[1..], out var f) && f is >= 1 and <= 24) key = (uint)(0x6F + f);
            else return false;
        }
        return mods != 0 && key != 0;
    }

    void Notify(uint message)
    {
        var data = new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAY,
            // Ícone do próprio .exe (recurso 32512): compartilhado, não destruir.
            hIcon = LoadIcon(GetModuleHandle(null), 32512),
            szTip = "DeskFences",
            szInfo = "",
            szInfoTitle = "",
        };
        Shell_NotifyIcon(message, ref data);
    }

    nint Handle(nint h, uint msg, nint w, nint l)
    {
        if (ShellMenu.Forward(msg, w, l, out var result)) return result;
        if (msg == taskbarCreated)
        {
            Notify(NIM_ADD);
            explorerRestarted();
        }
        else if (msg == WM_TRAY && (uint)l == WM_LBUTTONUP) open();
        else if (msg == WM_TRAY && (uint)l is WM_RBUTTONUP or WM_CONTEXTMENU) ShowMenu();
        else if (msg == WM_OPEN) open();
        else if (msg == WM_DISPLAYCHANGE) manager.DisplayChanged();
        else if (msg == WM_SETTINGCHANGE && w == SPI_SETWORKAREA) manager.WorkAreaChanged(); // barra de tarefas movida, redimensionada ou com ocultar automático
        else if (msg == WM_HOTKEY)
        {
            if (w == 1) manager.ShowPalette();
            else if (w == 2) manager.TogglePeek();
            else manager.TogglePrivacy();
        }
        else if (msg == WM_CLOSE)
        {
            exit();
            return 0;
        }
        return DefWindowProc(h, msg, w, l);
    }

    void ShowMenu()
    {
        (Cmd Id, string? Text, bool Checked)[] entries =
        [
            (Cmd.Open, "Abrir o DeskFences", false),
            (0, null, false),
            (Cmd.NewFence, "Nova cerca", false),
            (Cmd.Portal, "Novo portal de pasta...", false),
            (Cmd.Palette, "Paleta de busca rápida", false),
            (0, null, false),
            (Cmd.Privacy, "Modo privacidade", manager.Settings.Privacy),
            (Cmd.Icons, "Modo ícone (cercas como botões)", manager.Settings.IconMode),
            (Cmd.Row, "Manter botões juntos", manager.Settings.IconRow),
            (Cmd.Hide, "Ocultar/mostrar cercas", false),
            (Cmd.SaveSnapshot, "Salvar snapshot de layout", false),
            (Cmd.RestoreSnapshot, "Restaurar snapshot", false),
            (0, null, false),
            (Cmd.Exit, "Sair (restaurando ícones do Windows)", false),
        ];
        var chosen = PopupMenu.Show(hwnd, entries.Select(e => (e.Text, e.Checked)).ToArray());
        if (chosen < 0) return;
        switch (entries[chosen].Id)
        {
            case Cmd.Open: open(); break;
            case Cmd.NewFence: manager.NewFence(); break;
            case Cmd.Portal: manager.NewPortal(); break;
            case Cmd.Palette: manager.ShowPalette(); break;
            case Cmd.Privacy: manager.TogglePrivacy(); break;
            case Cmd.Hide: manager.ToggleHidden(); break;
            case Cmd.Icons: manager.SetIconMode(!manager.Settings.IconMode); break;
            case Cmd.Row: manager.SetIconRow(!manager.Settings.IconRow); break;
            case Cmd.SaveSnapshot: manager.SaveSnapshot(); break;
            case Cmd.RestoreSnapshot: manager.RestoreSnapshot(); break;
            case Cmd.Exit: exit(); break;
        }
    }

    public void Dispose()
    {
        for (var i = 1; i <= 3; i++) UnregisterHotKey(hwnd, i);
        Notify(NIM_DELETE);
        DestroyWindow(hwnd);
    }

    [DllImport("user32")] static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint GetModuleHandle(string? name);
}
