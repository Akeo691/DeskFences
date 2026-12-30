using System.Runtime.InteropServices;
using static DeskFences.Interop.Native;

namespace DeskFences.Interop;

/// <summary>Prepara o HWND de uma cerca: sem moldura, transparente, e nunca sobe na ordem Z.</summary>
static class FenceHost
{
    const uint WM_ERASEBKGND = 0x14, WM_WINDOWPOSCHANGING = 0x46, WM_NCCALCSIZE = 0x83;
    static readonly nint WS_POPUP = unchecked((nint)0x80000000);
    const nint WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct BLURBEHIND { public uint Flags; public int Enable; public nint Region; public int Transition; }
    [StructLayout(LayoutKind.Sequential)] struct WINDOWPOS { public nint Hwnd, After; public int X, Y, Cx, Cy; public uint Flags; }

    delegate nint SubclassProc(nint hwnd, uint msg, nint w, nint l, nuint id, nint data);
    static readonly SubclassProc proc = Handle; // vive enquanto o processo viver

    /// <summary>Ligado pelo Peek, o único caso em que uma cerca pode subir.</summary>
    public static bool AllowRaise;

    [DllImport("comctl32")] static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nint data);
    [DllImport("comctl32")] static extern nint DefSubclassProc(nint hwnd, uint msg, nint w, nint l);
    [DllImport("dwmapi")] static extern int DwmEnableBlurBehindWindow(nint hwnd, ref BLURBEHIND b);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);
    [DllImport("gdi32")] static extern nint CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] static extern nint GetStockObject(int i);
    [DllImport("user32")] static extern bool GetClientRect(nint hwnd, out RECT r);
    [DllImport("user32")] static extern int FillRect(nint dc, ref RECT r, nint brush);
    [DllImport("user32")] static extern bool GetWindowRect(nint hwnd, out RECT r);

    public static void Prepare(nint hwnd)
    {
        SetWindowSubclass(hwnd, proc, 1, 0);
        SetWindowLongPtr(hwnd, -16, WS_POPUP | WS_CLIPCHILDREN | (GetWindowLongPtr(hwnd, -16) & WS_VISIBLE));
        int doNotRound = 1, noBorder = unchecked((int)0xFFFFFFFE);
        DwmSetWindowAttribute(hwnd, 33, ref doNotRound, 4);
        DwmSetWindowAttribute(hwnd, 34, ref noBorder, 4);
        var region = CreateRectRgn(-2, -2, -1, -1);
        var blur = new BLURBEHIND { Flags = 3, Enable = 1, Region = region };
        DwmEnableBlurBehindWindow(hwnd, ref blur);
        DeleteObject(region);
    }

    /// <summary>
    /// Às vezes o XAML perde o primeiro desenho e a janela fica vazia na tela; só mudar o tamanho faz pintar
    /// (RedrawWindow não adianta). Alarga 1 px e volta.
    /// </summary>
    // Um empurrão por vez em cada janela (thread da interface): dois ao mesmo tempo liam a largura já empurrada e o botão ficava 1-3 px mais largo.
    // Um pedido que chega com outro em andamento marca "de novo": passar rápido por vários botões deixava alguns vazios.
    static readonly Dictionary<nint, bool> pushing = [];

    public static void Repaint(nint hwnd, params int[] waits) => Repaint(hwnd, null, waits);

    /// <param name="canPush">Perguntado antes de cada empurrão: com a caixa aberta de novo, empurrar a faria tremer 1 px.</param>
    public static async void Repaint(nint hwnd, Func<bool>? canPush, params int[] waits)
    {
        // Sem tempos informados (janela nova): insiste, porque no início o XAML pode estar ocupado.
        // A espera fica fora do bloqueio: a da abertura dura 43 s e deixava os outros pedidos parados (todos os botões ficavam vazios).
        foreach (var wait in waits.Length > 0 ? waits : [500, 3000, 10000, 30000])
        {
            await Task.Delay(wait);
            if (!await Push(hwnd, canPush)) return;
        }

        static async Task<bool> Push(nint hwnd, Func<bool>? canPush)
        {
            if (pushing.ContainsKey(hwnd)) { pushing[hwnd] = true; return true; }
            pushing[hwnd] = true;
            try
            {
                while (pushing[hwnd])
                {
                    pushing[hwnd] = false;
                    if (canPush?.Invoke() == false) return true;
                    if (!GetWindowRect(hwnd, out var before)) return false;
                    var width = before.R - before.L;
                    Resize(hwnd, width + 1, before.B - before.T);
                    await Task.Delay(400); // curto demais e o XAML só vê o tamanho final, sem redesenhar
                    // Só desfaz se nada mexeu no tamanho nesse meio tempo (a cerca pode ter aberto ou fechado).
                    if (GetWindowRect(hwnd, out var now) && now.R - now.L == width + 1) Resize(hwnd, width, now.B - now.T);
                }
                return true;
            }
            finally { pushing.Remove(hwnd); }
        }

        static void Resize(nint hwnd, int w, int h) => SetWindowPos(hwnd, 0, 0, 0, w, h, 0x16); // NOMOVE | NOZORDER | NOACTIVATE
    }

    /// <summary>
    /// Manda para o fundo. Numa janela com dona, o Windows troca o HWND_BOTTOM por outro valor antes de avisar,
    /// e o filtro abaixo barraria a própria descida; por isso ele é liberado durante a chamada.
    /// </summary>
    public static void Lower(nint hwnd)
    {
        var allowed = AllowRaise;
        AllowRaise = true;
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, 0x13); // NOSIZE | NOMOVE | NOACTIVATE
        AllowRaise = allowed;
    }

    static nint Handle(nint hwnd, uint msg, nint w, nint l, nuint id, nint data)
    {
        switch (msg)
        {
            case WM_NCCALCSIZE when w != 0:
                return 0;
            case WM_ERASEBKGND:
                GetClientRect(hwnd, out var r);
                FillRect(w, ref r, GetStockObject(4)); // BLACK_BRUSH = alfa 0 para o DWM
                return 1;
            case WM_WINDOWPOSCHANGING:
                var pos = Marshal.PtrToStructure<WINDOWPOS>(l);
                if (!AllowRaise && pos.After != HWND_BOTTOM) { pos.Flags |= 0x4; Marshal.StructureToPtr(pos, l, false); } // SWP_NOZORDER
                break;
        }
        return DefSubclassProc(hwnd, msg, w, l);
    }
}

