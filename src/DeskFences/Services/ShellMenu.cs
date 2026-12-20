using System.Runtime.InteropServices;
using System.Text;
using DeskFences.Interop;
using static DeskFences.Interop.Native;

namespace DeskFences.Services;

/// <summary>Menu de contexto real do Explorer (IContextMenu).</summary>
static class ShellMenu
{
    static object? current;

    /// <summary>Encaminhar do WndProc do dono: sem isso "Enviar para" e "Abrir com" abrem vazios.</summary>
    public static bool Forward(uint msg, nint w, nint l, out nint result)
    {
        result = 0;
        if (msg is not (0x117 or 0x2B or 0x2C or 0x120)) return false; // INITMENUPOPUP, DRAWITEM, MEASUREITEM, MENUCHAR
        if (current is IContextMenu3 three) return three.HandleMenuMsg2(msg, w, l, out result) == 0;
        return current is IContextMenu2 two && two.HandleMenuMsg(msg, w, l) == 0;
    }

    /// <summary>Devolve true se o usuário pediu "Renomear" (o Shell não renomeia sem uma exibição de pasta).</summary>
    public static bool Show(nint owner, IReadOnlyList<string> keys)
    {
        var menu = CreatePopupMenu();
        IContextMenu2? context = null;
        try
        {
            context = Shell.Menu(keys, owner);
            current = context;
            context.QueryContextMenu(menu, 0, 1, 0x7FFF, keys.Count == 1 ? 0x10u : 0u); // CMF_CANRENAME
            GetCursorPos(out var p);
            SetForegroundWindow(owner);
            var id = TrackPopupMenu(menu, TPM_RETURNCMD, p.X, p.Y, 0, owner, 0);
            PostMessage(owner, WM_NULL, 0, 0);
            if (id <= 0) return false;
            var buffer = new byte[520];
            var verb = context.GetCommandString(id - 1, 4, 0, buffer, 260) == 0 ? Encoding.Unicode.GetString(buffer).Split('\0')[0] : "";
            if (verb == "rename") return true;
            var files = keys.Where(k => !k.StartsWith("::", StringComparison.Ordinal)).ToList();
            if (verb.Equals("delete", StringComparison.OrdinalIgnoreCase) && files.Count > 0)
            {
                Shell.Recycle(owner, files); // nunca pelo InvokeCommand: com Shift ele apagaria de vez
                return false;
            }
            var info = new CMINVOKECOMMANDINFOEX { Size = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(), Mask = 0x20000000, Hwnd = owner, Verb = id - 1, VerbW = id - 1, Show = 1, X = p.X, Y = p.Y };
            info.Mask |= 0x4000; // CMIC_MASK_UNICODE
            context.InvokeCommand(ref info);
        }
        catch (Exception e) when (e is COMException or IOException or ArgumentException) { } // item apagado ou extensão com erro
        finally
        {
            current = null;
            DestroyMenu(menu);
            if (context is not null) Marshal.ReleaseComObject(context);
            CoFreeUnusedLibraries(); // descarrega as extensões do Shell que o menu carregou e já não estão em uso (atraso padrão do COM)
        }
        return false;
    }

    [DllImport("ole32")] static extern void CoFreeUnusedLibraries();
}

