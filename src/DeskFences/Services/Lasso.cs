using System.Runtime.InteropServices;
using System.Text;
using DeskFences.Core;
using Microsoft.UI.Dispatching;
using static DeskFences.Interop.Native;

namespace DeskFences.Services;

/// <summary>
/// Laço no fundo vazio do desktop (que é do Explorer): hook de mouse em thread própria.
/// O hook só fica instalado enquanto a Área de Trabalho está em foco: com um jogo ou outro
/// programa na frente, nenhum evento de mouse passa por este processo.
/// </summary>
sealed class Lasso : IDisposable
{
    delegate nint HookProc(int code, nint w, nint l);

    readonly HookProc proc;
    delegate void WinEventProc(nint hook, uint evt, nint hwnd, int obj, int child, uint thread, uint time);
    readonly WinEventProc focusProc;
    nint mouseHook;
    uint lastDown;
    POINT lastPoint;
    public Action DoubleClick { get; set; } = () => { };
    public Action MiddleClick { get; set; } = () => { };
    public Action<bool> DesktopFocused { get; set; } = _ => { };
    readonly DispatcherQueue ui;
    readonly Action<Box> moved;
    readonly Action<Box, bool> ended; // bool: houve arrasto
    nint overlay; // nasce e é movido na thread do mouse: a fila da interface atrasava o retângulo
    uint threadId;
    bool active;
    POINT start;

    public Lasso(Action<Box> moved, Action<Box, bool> ended)
    {
        (this.moved, this.ended) = (moved, ended);
        ui = DispatcherQueue.GetForCurrentThread();
        proc = Hook;
        focusProc = (_, _, hwnd, _, _, _, _) => Focus(hwnd);
        var thread = new Thread(() =>
        {
            threadId = GetCurrentThreadId();
            // LAYERED | TRANSPARENT | TOOLWINDOW | NOACTIVATE | TOPMOST. Classe própria: a STATIC ignorava o pincel e saía cinza.
            var wc = new WNDCLASS { style = 3, lpfnWndProc = paint, lpszClassName = "DeskFences.Lasso" }; // 3: redesenha ao mudar de tamanho
            RegisterClass(ref wc);
            overlay = CreateWindowEx(0x08080000 | 0xA8, wc.lpszClassName, "", 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);
            var focus = SetWinEventHook(3, 3, 0, focusProc, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND, fora do processo
            Focus(GetForegroundWindow());
            while (GetMessage(out var message, 0, 0, 0) > 0) DispatchMessage(ref message); // sem despachar, o desenho nunca termina
            DestroyWindow(overlay);
            UnhookWinEvent(focus);
            if (mouseHook != 0) UnhookWindowsHookEx(mouseHook);
        }) { IsBackground = true };
        thread.Start();
    }

    // Como na Área de Trabalho: retângulo azul translúcido, ou só o contorno pontilhado quando
    // "Mostrar retângulo de seleção translúcido" está desligado no Windows.
    static bool translucent = true;
    static readonly nint fill = CreateSolidBrush(GetSysColor(26)), edge = CreateSolidBrush(GetSysColor(13)); // HOTLIGHT, HIGHLIGHT
    static readonly WndProc paint = (hwnd, msg, w, l) =>
    {
        if (msg != 0x14) return DefWindowProc(hwnd, msg, w, l); // WM_ERASEBKGND
        GetClientRect(hwnd, out var r);
        if (translucent)
        {
            FillRect(w, ref r, fill);
            FrameRect(w, ref r, edge);
        }
        else
        {
            FillRect(w, ref r, GetStockObject(4)); // preto é a cor transparente
            DrawFocusRect(w, ref r);
        }
        return 1;
    };

    void Style()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
        translucent = key?.GetValue("ListviewAlphaSelect") is not 0;
        SetLayeredWindowAttributes(overlay, 0, 90, translucent ? 2u : 1u); // LWA_ALPHA ou LWA_COLORKEY
    }

    public static bool IsDesktop(nint hwnd)
    {
        var name = new StringBuilder(32);
        GetClassName(hwnd, name, 32);
        return name.ToString() is "SHELLDLL_DefView" or "WorkerW" or "Progman";
    }

    // Com os ícones do Windows à mostra, o "papel de parede" é a própria lista deles.
    static bool IsIconList(nint hwnd)
    {
        var name = new StringBuilder(32);
        GetClassName(hwnd, name, 32);
        return name.ToString() == "SysListView32" && IsDesktop(GetParent(hwnd));
    }

    // Clique num ícone o deixa selecionado; no vazio, nenhum fica. (LVM_GETSELECTEDCOUNT)
    static bool OnEmpty(nint hwnd) => !IsIconList(hwnd) || SendMessageTimeout(hwnd, 0x1032, 0, 0, 2, 100, out var count) != 0 && count == 0;

    void Focus(nint hwnd)
    {
        if (!IsDesktop(hwnd))
        {
            if (mouseHook != 0) UnhookWindowsHookEx(mouseHook);
            mouseHook = 0;
            active = false;
            ShowWindow(overlay, SW_HIDE); // saiu da Área de Trabalho no meio do arraste
            // Menu, busca e diálogos do próprio app não contam como sair da Área de Trabalho.
            GetWindowThreadProcessId(hwnd, out var process);
            if (process != Environment.ProcessId) ui.TryEnqueue(() => DesktopFocused(false));
            return;
        }
        ui.TryEnqueue(() => DesktopFocused(true));
        if (mouseHook != 0) return;
        mouseHook = SetWindowsHookEx(14, proc, GetModuleHandle(null), 0); // WH_MOUSE_LL
        // O clique que trouxe o foco já passou: se o botão segue apertado no vazio, começa o laço dele.
        if (GetAsyncKeyState(1) < 0 && GetCursorPos(out var p) && IsDesktop(WindowFromPoint(p)))
        {
            (active, start) = (true, p);
            (lastDown, lastPoint) = ((uint)Environment.TickCount, p); // 1º clique de um possível duplo clique
        }
    }

    nint Hook(int code, nint w, nint l)
    {
        if (code >= 0)
        {
            var message = (int)w;
            if (message == 0x201) // WM_LBUTTONDOWN
            {
                var p = Marshal.PtrToStructure<POINT>(l);
                var under = WindowFromPoint(p);
                active = IsDesktop(under);
                start = p;
                if (active || IsIconList(under))
                {
                    var now = (uint)Environment.TickCount;
                    if (now - lastDown <= GetDoubleClickTime() && Math.Abs(p.X - lastPoint.X) <= 4 && Math.Abs(p.Y - lastPoint.Y) <= 4)
                    {
                        (lastDown, active) = (0, false);
                        ui.TryEnqueue(() => { if (OnEmpty(under)) DoubleClick(); });
                    }
                    else (lastDown, lastPoint) = (now, p);
                }
            }
            else if (message == 0x207 && WindowFromPoint(Marshal.PtrToStructure<POINT>(l)) is var at && (IsDesktop(at) || IsIconList(at))) ui.TryEnqueue(() => MiddleClick()); // WM_MBUTTONDOWN
            else if (active && message is 0x200 or 0x202) // MOUSEMOVE, LBUTTONUP
            {
                var p = Marshal.PtrToStructure<POINT>(l);
                var box = new Box(Math.Min(p.X, start.X), Math.Min(p.Y, start.Y), Math.Abs(p.X - start.X), Math.Abs(p.Y - start.Y));
                var dragged = box.W + box.H > 8;
                var up = message == 0x202;
                if (up) active = false;
                if (up)
                {
                    ShowWindow(overlay, SW_HIDE);
                    ui.TryEnqueue(() => ended(box, dragged));
                }
                else if (dragged)
                {
                    if (!IsWindowVisible(overlay)) Style(); // o ajuste pode ter mudado desde o último arraste
                    SetWindowPos(overlay, -1, box.X, box.Y, box.W, box.H, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                    ui.TryEnqueue(() => moved(box));
                }
            }
        }
        return CallNextHookEx(0, code, w, l);
    }

    public void Dispose()
    {
        PostThreadMessage(threadId, 0x12, 0, 0); // WM_QUIT
    }

    [StructLayout(LayoutKind.Sequential)] struct MSG { public nint Hwnd; public uint Message; public nint W, L; public uint Time; public POINT Point; }

    [DllImport("user32")] static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32")] static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32")] static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint hwnd, out int process);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern uint GetDoubleClickTime();
    [DllImport("user32")] static extern nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [DllImport("user32")] static extern int GetMessage(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32")] static extern nint DispatchMessage(ref MSG msg);
    [DllImport("user32")] static extern bool PostThreadMessage(uint thread, uint msg, nint w, nint l);
    [DllImport("user32")] static extern nint WindowFromPoint(POINT p);
    [DllImport("user32")] static extern nint GetParent(nint hwnd);
    [DllImport("user32", EntryPoint = "SendMessageTimeoutW")] static extern nint SendMessageTimeout(nint hwnd, uint msg, nint w, nint l, uint flags, uint timeout, out nint result);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(nint hwnd, StringBuilder name, int max);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32")] static extern bool GetClientRect(nint hwnd, out RECT r);
    [DllImport("user32")] static extern int FillRect(nint dc, ref RECT r, nint brush);
    [DllImport("user32")] static extern int FrameRect(nint dc, ref RECT r, nint brush);
    [DllImport("user32")] static extern bool DrawFocusRect(nint dc, ref RECT r);
    [DllImport("user32")] static extern uint GetSysColor(int index);
    [DllImport("gdi32")] static extern nint GetStockObject(int index);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("gdi32")] static extern nint CreateSolidBrush(uint color);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint GetModuleHandle(string? name);
}
