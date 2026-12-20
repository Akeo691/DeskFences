using System.Runtime.InteropServices;

namespace DeskFences.Interop;

[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellItem
{
    [return: MarshalAs(UnmanagedType.IUnknown)] object BindToHandler(nint bindContext, in Guid handler, in Guid iid);
    IShellItem GetParent();
    [return: MarshalAs(UnmanagedType.LPWStr)] string GetDisplayName(uint sigdn);
    uint GetAttributes(uint mask);
    int Compare(IShellItem other, uint hint);
}

[ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEnumShellItems
{
    [PreserveSig] int Next(int count, [MarshalAs(UnmanagedType.Interface)] out IShellItem item, out int fetched);
}

[ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellItemImageFactory
{
    [PreserveSig] int GetImage(SIZE size, uint flags, out nint bitmap);
}

[ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IContextMenu2
{
    [PreserveSig] int QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
    [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
    [PreserveSig] int GetCommandString(nint id, uint type, nint reserved, [MarshalAs(UnmanagedType.LPArray)] byte[] name, int max);
    [PreserveSig] int HandleMenuMsg(uint msg, nint w, nint l);
}

[ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IContextMenu3
{
    [PreserveSig] int QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
    [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
    [PreserveSig] int GetCommandString(nint id, uint type, nint reserved, [MarshalAs(UnmanagedType.LPArray)] byte[] name, int max);
    [PreserveSig] int HandleMenuMsg(uint msg, nint w, nint l);
    [PreserveSig] int HandleMenuMsg2(uint msg, nint w, nint l, out nint result);
}

[ComImport, Guid("46eb5926-582e-4017-9fdf-e8998daa0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IImageList
{
    void Add(); void ReplaceIcon(); void SetOverlayImage(); void Replace(); void AddMasked(); void Draw(); void Remove();
    [PreserveSig] int GetIcon(int index, uint flags, out nint icon);
    void GetImageInfo(); void Copy(); void Merge(); void Clone(); void GetImageRect(); void GetIconSize(); void SetIconSize();
    void GetImageCount(); void SetImageCount(); void SetBkColor(); void GetBkColor(); void BeginDrag(); void EndDrag();
    void DragEnter(); void DragLeave(); void DragMove(); void SetDragCursorImage(); void DragShowNolock(); void GetDragImage();
    void GetItemFlags();
    [PreserveSig] int GetOverlayImage(int overlay, out int index);
}

[ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDropTarget
{
    [PreserveSig] int DragEnter([MarshalAs(UnmanagedType.IUnknown)] object data, uint keys, long point, ref uint effect);
    [PreserveSig] int DragOver(uint keys, long point, ref uint effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int Drop([MarshalAs(UnmanagedType.IUnknown)] object data, uint keys, long point, ref uint effect);
}

[ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellFolder
{
    void ParseDisplayName(nint hwnd, nint bind, [MarshalAs(UnmanagedType.LPWStr)] string name, nint eaten, out nint pidl, nint attributes);
    void EnumObjects(); void BindToObject(); void BindToStorage(); void CompareIDs(); void CreateViewObject(); void GetAttributesOf();
    void GetUIObjectOf(nint hwnd, int count, [MarshalAs(UnmanagedType.LPArray)] nint[] pidls, in Guid iid, nint reserved, [MarshalAs(UnmanagedType.IUnknown)] out object result);
}

[StructLayout(LayoutKind.Sequential)] struct SIZE { public int Cx, Cy; }

[StructLayout(LayoutKind.Sequential)]
struct CMINVOKECOMMANDINFOEX
{
    public int Size; public uint Mask; public nint Hwnd, Verb, Parameters, Directory;
    public int Show; public uint HotKey; public nint Icon, Title, VerbW, ParametersW, DirectoryW, TitleW;
    public int X, Y;
}

static class Shell
{
    public const uint SIGDN_NORMALDISPLAY = 0, SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000;
    public static readonly Guid BHID_EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    public static readonly Guid BHID_SFUIObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");
    public static readonly Guid BHID_DataObject = new("b8c0bd9f-ed24-455c-83e6-d5390c4fe8c4");
    static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");

    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)]
    public static extern void SHCreateItemFromParsingName(string name, nint bind, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out object item);
    [DllImport("shell32", PreserveSig = false)]
    static extern void SHGetKnownFolderItem(in Guid folder, uint flags, nint token, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out object item);
    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHParseDisplayName(string name, nint bind, out nint pidl, uint mask, out uint attributes);
    [DllImport("shell32", PreserveSig = false)]
    static extern void SHCreateShellItemArrayFromIDLists(int count, nint[] pidls, [MarshalAs(UnmanagedType.IUnknown)] out object array);
    [DllImport("shell32", EntryPoint = "#727")] public static extern int SHGetImageList(int list, in Guid iid, out IImageList images);
    [DllImport("ole32")] public static extern int OleInitialize(nint reserved);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHELLEXECUTEINFO
    {
        public int Size; public uint Mask; public nint Hwnd;
        public string? Verb, File, Parameters, Directory;
        public int Show; public nint InstApp, IdList;
        public string? Class; public nint KeyClass; public uint HotKey; public nint IconOrMonitor, Process;
    }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO info);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT { public nint Hwnd; public uint Func; public string From, To; public ushort Flags; public int Aborted; public nint Mappings; public string? Title; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    public static T Item<T>(string parsingName)
    {
        SHCreateItemFromParsingName(parsingName, 0, typeof(T).GUID, out var item);
        return (T)item;
    }

    public static IShellItem DesktopFolder()
    {
        SHGetKnownFolderItem(new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), 0, 0, typeof(IShellItem).GUID, out var item);
        return (IShellItem)item;
    }

    /// <summary>Objeto do Shell (menu, data object, drop target) de um conjunto de itens.</summary>
    public static object ForItems(IReadOnlyList<string> keys, Guid handler, Guid? iid = null)
    {
        var pidls = new nint[keys.Count];
        object? array = null;
        try
        {
            for (var i = 0; i < keys.Count; i++) SHParseDisplayName(keys[i], 0, out pidls[i], 0, out _);
            SHCreateShellItemArrayFromIDLists(pidls.Length, pidls, out array);
            var bind = (IShellItemArray)array;
            return bind.BindToHandler(0, handler, iid ?? IID_IUnknown);
        }
        finally
        {
            if (array is not null) Marshal.ReleaseComObject(array);
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
        }
    }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemArray
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object BindToHandler(nint bind, in Guid handler, in Guid iid);
    }

    [DllImport("shell32", PreserveSig = false)] static extern void SHGetDesktopFolder(out IShellFolder folder);
    public static readonly Guid IID_IContextMenu = new("000214e4-0000-0000-c000-000000000046");
    static readonly Guid IID_IDataObject = new("0000010e-0000-0000-C000-000000000046");

    /// <summary>
    /// Menu ou dados de itens da Área de Trabalho, pedidos à própria pasta (como o Explorer):
    /// é o que permite misturar itens do usuário, da pasta pública e virtuais na mesma seleção.
    /// </summary>
    [DllImport("shell32", PreserveSig = false)]
    static extern void SHBindToParent(nint pidl, in Guid iid, out IShellFolder folder, out nint child);

    public static bool IsDesktopKey(string key) =>
        key.StartsWith("::", StringComparison.Ordinal) ||
        Services.DesktopItems.Folders.Any(f => string.Equals(Path.GetDirectoryName(key), f, StringComparison.OrdinalIgnoreCase));

    /// <summary>Itens de outra pasta (portais): pedidos à pasta deles, nunca casados por nome com o desktop.</summary>
    static object ForFolder(IReadOnlyList<string> keys, Guid iid, nint hwnd)
    {
        var parent = Path.GetDirectoryName(keys[0]);
        var same = keys.Where(k => string.Equals(Path.GetDirectoryName(k), parent, StringComparison.OrdinalIgnoreCase)).ToList();
        var full = new nint[same.Count];
        var children = new nint[same.Count];
        IShellFolder? folder = null;
        try
        {
            for (var i = 0; i < same.Count; i++)
            {
                SHParseDisplayName(same[i], 0, out full[i], 0, out _);
                if (folder is not null) { Marshal.ReleaseComObject(folder); folder = null; } // a mesma pasta-mãe para todos: fica a última; nulo para o finally não liberar duas vezes se o bind falhar
                SHBindToParent(full[i], typeof(IShellFolder).GUID, out folder, out children[i]); // child aponta para dentro de full
            }
            folder!.GetUIObjectOf(hwnd, children.Length, children, iid, 0, out var result);
            return result;
        }
        finally
        {
            if (folder is not null) Marshal.ReleaseComObject(folder);
            foreach (var p in full) Marshal.FreeCoTaskMem(p);
        }
    }

    static object ForDesktop(IReadOnlyList<string> keys, Guid iid, nint hwnd)
    {
        SHGetDesktopFolder(out var desktop);
        var pidls = new nint[keys.Count];
        try
        {
            for (var i = 0; i < keys.Count; i++)
            {
                var name = keys[i].StartsWith("::", StringComparison.Ordinal) ? keys[i] : Path.GetFileName(keys[i]);
                desktop.ParseDisplayName(0, 0, name, 0, out pidls[i], 0);
            }
            desktop.GetUIObjectOf(hwnd, pidls.Length, pidls, iid, 0, out var result);
            return result;
        }
        finally
        {
            Marshal.ReleaseComObject(desktop);
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
        }
    }

    static object Of(IReadOnlyList<string> keys, Guid iid, nint hwnd) => keys.All(IsDesktopKey) ? ForDesktop(keys, iid, hwnd) : ForFolder(keys, iid, hwnd);
    public static IContextMenu2 Menu(IReadOnlyList<string> keys, nint hwnd) => (IContextMenu2)Of(keys, IID_IContextMenu, hwnd);
    public static object Data(IReadOnlyList<string> keys, nint hwnd) => Of(keys, IID_IDataObject, hwnd);

    public static void Open(string key, nint hwnd)
    {
        nint pidl = 0;
        try
        {
            SHParseDisplayName(key, 0, out pidl, 0, out _);
            AllowSetForegroundWindow(-1); // o app aberto pode vir para a frente
            var info = new SHELLEXECUTEINFO { Size = Marshal.SizeOf<SHELLEXECUTEINFO>(), Mask = 0xC, Hwnd = hwnd, IdList = pidl, Show = 1 };
            ShellExecuteEx(ref info); // o próprio Shell mostra o erro
        }
        catch (Exception e) when (e is COMException or IOException) { } // item apagado há instantes
        finally { Marshal.FreeCoTaskMem(pidl); }
    }

    /// <summary>Arrasto OLE nativo: funciona com o Explorer e outros programas.</summary>
    /// <summary>Entrega arquivos soltos à pasta Área de Trabalho, com o mesmo mover/copiar e conflitos do Explorer.</summary>
    public static void DropOn(string? folder, IReadOnlyList<string> paths)
    {
        var data = ForItems(paths, BHID_DataObject);
        IShellItem? destination = null;
        object? target = null;
        try
        {
            destination = folder is null ? DesktopFolder() : Item<IShellItem>(folder);
            target = destination.BindToHandler(0, BHID_SFUIObject, typeof(IDropTarget).GUID);
            var drop = (IDropTarget)target;
            uint effect = 1 | 2 | 4;
            drop.DragEnter(data, 1, 0, ref effect);
            effect = 1 | 2 | 4;
            drop.Drop(data, 1, 0, ref effect);
        }
        finally
        {
            foreach (var o in new[] { target, destination, data }) if (o is not null) Marshal.ReleaseComObject(o);
        }
    }

    public static void Rename(nint hwnd, string path, string newPath)
    {
        var op = new SHFILEOPSTRUCT { Hwnd = hwnd, Func = 4, From = path + "\0", To = newPath + "\0", Flags = 0x40 }; // FO_RENAME, permite desfazer
        SHFileOperation(ref op);
    }

    /// <summary>Excluir sempre vai para a Lixeira, com a confirmação do Windows (Shift não apaga de vez).</summary>
    public static void Recycle(nint hwnd, IReadOnlyList<string> paths)
    {
        var op = new SHFILEOPSTRUCT { Hwnd = hwnd, Func = 3, From = string.Join("\0", paths) + "\0", To = "", Flags = 0x40 | 0x4000 }; // FO_DELETE, FOF_ALLOWUNDO | FOF_WANTNUKEWARNING
        SHFileOperation(ref op);
    }
}



