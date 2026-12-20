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
    readonly nint overlay;
    uint threadId;
    bool active;
    POINT start;

    public Lasso(Action<Box> moved, Action<Box, bool> ended)
    {
        (this.moved, this.ended) = (moved, ended);
        ui = DispatcherQueue.GetForCurrentThread();
        // LAYERED | TRANSPARENT | TOOLWINDOW | NOACTIVATE | TOPMOST, classe STATIC pintada pelo próprio DWM.
        overlay = CreateWindowEx(0x08080000 | 0xA8, "STATIC", "", 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);
        SetClassLongPtr(overlay, -10, CreateSolidBrush(0x00D77800)); // azul do Windows (BGR)
        SetLayeredWindowAttributes(overlay, 0, 60, 2);
        proc = Hook;
        focusProc = (_, _, hwnd, _, _, _, _) => Focus(hwnd);
        var thread = new Thread(() =>
        {
            threadId = GetCurrentThreadId();
            var focus = SetWinEventHook(3, 3, 0, focusProc, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND, fora do processo
            Focus(GetForegroundWindow());
            while (GetMessage(out _, 0, 0, 0) > 0) { }
            UnhookWinEvent(focus);
            if (mouseHook != 0) UnhookWindowsHookEx(mouseHook);
        }) { IsBackground = true };
        thread.Start();
    }

    public static bool IsDesktop(nint hwnd)
    {
        var name = new StringBuilder(32);
        GetClassName(hwnd, name, 32);
        return name.ToString() is "SHELLDLL_DefView" or "WorkerW" or "Progman";
    }

    void Focus(nint hwnd)
    {
        if (!IsDesktop(hwnd))
        {
            if (mouseHook != 0) UnhookWindowsHookEx(mouseHook);
            mouseHook = 0;
            active = false;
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
                active = IsDesktop(WindowFromPoint(p));
                start = p;
                if (active)
                {
                    var now = (uint)Environment.TickCount;
                    if (now - lastDown <= GetDoubleClickTime() && Math.Abs(p.X - lastPoint.X) <= 4 && Math.Abs(p.Y - lastPoint.Y) <= 4)
                    {
                        (lastDown, active) = (0, false);
                        ui.TryEnqueue(() => DoubleClick());
                    }
                    else (lastDown, lastPoint) = (now, p);
                }
            }
            else if (message == 0x207 && IsDesktop(WindowFromPoint(Marshal.PtrToStructure<POINT>(l)))) ui.TryEnqueue(() => MiddleClick()); // WM_MBUTTONDOWN
            else if (active && message is 0x200 or 0x202) // MOUSEMOVE, LBUTTONUP
            {
                var p = Marshal.PtrToStructure<POINT>(l);
                var box = new Box(Math.Min(p.X, start.X), Math.Min(p.Y, start.Y), Math.Abs(p.X - start.X), Math.Abs(p.Y - start.Y));
                var dragged = box.W + box.H > 8;
                var up = message == 0x202;
                if (up) active = false;
                ui.TryEnqueue(() =>
                {
                    if (up)
                    {
                        ShowWindow(overlay, SW_HIDE);
                        ended(box, dragged);
                    }
                    else if (dragged)
                    {
                        SetWindowPos(overlay, -1, box.X, box.Y, box.W, box.H, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                        moved(box);
                    }
                });
            }
        }
        return CallNextHookEx(0, code, w, l);
    }

    public void Dispose()
    {
        PostThreadMessage(threadId, 0x12, 0, 0); // WM_QUIT
        DestroyWindow(overlay);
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
    [DllImport("user32")] static extern bool PostThreadMessage(uint thread, uint msg, nint w, nint l);
    [DllImport("user32")] static extern nint WindowFromPoint(POINT p);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(nint hwnd, StringBuilder name, int max);
    [DllImport("user32", EntryPoint = "SetClassLongPtrW")] static extern nint SetClassLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("gdi32")] static extern nint CreateSolidBrush(uint color);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint GetModuleHandle(string? name);
}
