using DeskFences.Interop;
using DeskFences.Models;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DeskFences.Services;

/// <summary>Lê o namespace Área de Trabalho (usuário + pública + itens virtuais como a Lixeira). Só leitura.</summary>
static class DesktopItems
{
    const string RecycleBin = "{645FF040-5081-101B-9F08-00AA002F954E}";
    public const string RecycleBinKey = "::" + RecycleBin;
    static readonly string[] appExtensions = [".lnk", ".url", ".exe", ".bat", ".cmd", ".appref-ms"];
    public static readonly string[] Folders =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
    ];

    /// <summary>Atalho que se passa por arquivo ("boleto.pdf.lnk"): a seta aparece mesmo com os selos ocultos.</summary>
    public static bool DisguisedLink(string key) => System.Text.RegularExpressions.Regex.IsMatch(key, @"\.[a-z][a-z0-9]{1,4}\s*\.(lnk|url|pif)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Conteúdo de um portal: só o primeiro nível, pastas antes, sem ocultos.</summary>
    public static List<DesktopItem> List(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true })
                .OrderBy(f => f is not DirectoryInfo).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(f => new DesktopItem(f.FullName, f.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(f.Name) : f.Name, "portal"))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return []; }
    }

    public static List<DesktopItem> Enumerate()
    {
        var items = new List<DesktopItem>();
        using var advanced = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
        var showHidden = advanced?.GetValue("Hidden") is 1;
        using var hidden = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel");
        var desktop = Shell.DesktopFolder();
        var list = (IEnumShellItems)desktop.BindToHandler(0, Shell.BHID_EnumItems, typeof(IEnumShellItems).GUID);
        try
        {
            while (list.Next(1, out var item, out var got) == 0 && got == 1)
                try { Add(item); }
                finally { Marshal.ReleaseComObject(item); } // roda a cada Refresh: sem esperar o GC
        }
        finally
        {
            Marshal.ReleaseComObject(list);
            Marshal.ReleaseComObject(desktop);
        }
        return items;

        void Add(IShellItem item)
        {
            var key = item.GetDisplayName(Shell.SIGDN_DESKTOPABSOLUTEPARSING);
            var name = item.GetDisplayName(Shell.SIGDN_NORMALDISPLAY);
            if (key.StartsWith("::", StringComparison.Ordinal))
            {
                // Itens virtuais: só os marcados em "Ícones da área de trabalho" (a Lixeira vem marcada de fábrica).
                var clsid = key[2..];
                var visible = hidden?.GetValue(clsid) is int v ? v == 0 : clsid.Equals(RecycleBin, StringComparison.OrdinalIgnoreCase);
                if (visible) items.Add(new(key, name, "folders"));
                return;
            }
            if (!Folders.Any(f => key.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase))) return;
            FileAttributes attributes;
            try { attributes = File.GetAttributes(key); }
            catch (IOException) { return; }
            if (attributes.HasFlag(FileAttributes.Hidden) && !(showHidden && !attributes.HasFlag(FileAttributes.System))) return;
            var kind = attributes.HasFlag(FileAttributes.Directory) ? "folders"
                : appExtensions.Contains(Path.GetExtension(key), StringComparer.OrdinalIgnoreCase) ? "apps" : "files";
            items.Add(new(key, name, kind));
        }
    }
}
