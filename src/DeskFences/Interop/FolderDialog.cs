using System.Runtime.InteropServices;

namespace DeskFences.Interop;

/// <summary>
/// Seletor de pasta clássico, dentro do próprio processo: o FolderPicker do WinRT roda no
/// PickerHost.exe e abria minimizado aqui.
/// </summary>
static class FolderDialog
{
    const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, SIGDN_FILESYSPATH = 0x80058000;

    public static string? Pick(nint owner)
    {
        var dialog = (IFileOpenDialog)new FileOpenDialog();
        try
        {
            dialog.SetOptions(FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM);
            if (dialog.Show(owner) != 0) return null; // cancelado
            dialog.GetResult(out var item);
            try { return item.GetDisplayName(SIGDN_FILESYSPATH); }
            finally { Marshal.ReleaseComObject(item); }
        }
        finally { Marshal.FinalReleaseComObject(dialog); }
    }

    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialog;

    // A ordem segue a vtable; os métodos não usados só ocupam o lugar.
    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOpenDialog
    {
        [PreserveSig] int Show(nint owner);
        void SetFileTypes();
        void SetFileTypeIndex();
        void GetFileTypeIndex();
        void Advise();
        void Unadvise();
        void SetOptions(uint options);
        void GetOptions();
        void SetDefaultFolder();
        void SetFolder();
        void GetFolder();
        void GetCurrentSelection();
        void SetFileName();
        void GetFileName();
        void SetTitle();
        void SetOkButtonLabel();
        void SetFileNameLabel();
        void GetResult(out IShellItem item);
    }
}
