using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using DeskFences.Core;
using DeskFences.Models;

namespace DeskFences.Services;

/// <summary>
/// Classificação offline por camadas: atalho .url, destino do .lnk, nome e metadados do executável.
/// Só lê; roda sob demanda (item novo, primeira execução ou pelo botão). A memória do usuário e o rules.json vêm antes (Layout.Assign).
/// </summary>
static class SmartCategorizer
{
    static readonly string[] libraries =
    [
        @"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\XboxGames\", @"\GOG Galaxy\Games\", @"\Ubisoft Game Launcher\games\",
    ];
    static readonly string[] launchers =
    [
        "steam.exe", "EpicGamesLauncher.exe", "RiotClientServices.exe", "UbisoftConnect.exe", "EADesktop.exe", "Battle.net.exe", "GalaxyClient.exe", "Hydra.exe",
    ];
    // Atalho de um jogo que passa pelo launcher (Riot, Steam, Epic).
    static readonly string[] gameArguments = ["--launch-product", "-applaunch", "com.epicgames.launcher://apps/", "hydralauncher://run"];
    static readonly string[] schemes = ["gog", "origin", "ea2", "battlenet", "riotclient", "xbox", "uplay", "ubisoftconnect"];
    static readonly string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

    /// <summary>Tipo da cerca (games, stores, utilities...) ou o tipo básico do item. Nulo: item virtual.</summary>
    public static string? Classify(DesktopItem item, Categories categories)
    {
        if (item.Key.StartsWith("::", StringComparison.Ordinal)) return null;
        if (item.Kind != "apps") return item.Kind; // pastas e arquivos
        var extension = Path.GetExtension(item.Key).ToLowerInvariant();
        string? target = null;
        if (extension == ".url")
        {
            if (FromUrl(ReadUrl(item.Key)) is { } kind) return kind;
        }
        else if (extension == ".lnk")
        {
            (target, var arguments) = ReadLink(item.Key);
            if (gameArguments.Any(a => arguments.Contains(a, StringComparison.OrdinalIgnoreCase))) return "games";
        }
        else if (extension == ".exe") target = item.Key;

        if (target is { Length: > 0 })
        {
            // O launcher vem antes da biblioteca: o Riot e o Epic moram dentro da pasta dos jogos.
            if (launchers.Contains(Path.GetFileName(target), StringComparer.OrdinalIgnoreCase)) return "stores";
            if (libraries.Any(l => target.Contains(l, StringComparison.OrdinalIgnoreCase))) return "games";
        }
        var name = Path.GetFileNameWithoutExtension(item.Key);
        return ByKeyword(categories, name + " | " + Path.GetFileNameWithoutExtension(target ?? ""))
            ?? ByKeyword(categories, Metadata(target))
            ?? item.Kind;
    }

    public static string? FromUrl(string url)
    {
        var colon = url.IndexOf("://", StringComparison.Ordinal);
        if (colon <= 0) return null;
        var scheme = url[..colon].ToLowerInvariant();
        var rest = url[(colon + 3)..].TrimEnd('/');
        if (scheme == "steam") return rest.StartsWith("rungameid/", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("run/", StringComparison.OrdinalIgnoreCase) ? "games" : "stores";
        if (scheme == "com.epicgames.launcher") return rest.StartsWith("apps/", StringComparison.OrdinalIgnoreCase) ? "games" : "stores";
        if (schemes.Contains(scheme)) return rest.Length > 0 ? "games" : "stores";
        return null;
    }

    static string ReadUrl(string path)
    {
        try
        {
            return File.ReadLines(path).Take(30).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))?[4..].Trim() ?? "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    // Só Load + GetPath: nunca Resolve, que pode procurar no disco e regravar o atalho.
    // Lê o formato .lnk direto (~0,05 ms); a API do Shell custa ~3 ms por atalho e fica de reserva.
    internal static (string Target, string Arguments) ReadLink(string path) => ParseLink(path) is { Target.Length: > 0 } parsed ? parsed : LoadLink(path);

    /// <summary>[MS-SHLLINK]: cabeçalho, IDList (pulada), LinkInfo (destino local) e StringData (argumentos). Nulo: não entendeu.</summary>
    static (string Target, string Arguments)? ParseLink(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length is < 76 or > 1 << 20) return null;
            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            int U16(int at) => BitConverter.ToUInt16(data, at);
            int U32(int at) => BitConverter.ToInt32(data, at);
            string Ansi(int at) => Encoding.Latin1.GetString(data, at, Array.IndexOf(data, (byte)0, at) - at);
            string Wide(int at)
            {
                var end = at;
                while (U16(end) != 0) end += 2;
                return Encoding.Unicode.GetString(data, at, end - at);
            }
            if (U32(0) != 76) return null;
            var flags = U32(20);
            var at = 76;
            if ((flags & 1) != 0) at += 2 + U16(at);
            var target = "";
            if ((flags & 2) != 0)
            {
                var (size, header) = (U32(at), U32(at + 4));
                if ((U32(at + 8) & 1) != 0) // destino em unidade local
                    target = header >= 36 ? Wide(at + U32(at + 28)) + Wide(at + U32(at + 32)) : Ansi(at + U32(at + 16)) + Ansi(at + U32(at + 24));
                at += size;
            }
            var arguments = "";
            for (var bit = 4; bit <= 0x20; bit <<= 1) // nome, caminho relativo, pasta de trabalho, argumentos
            {
                if ((flags & bit) == 0) continue;
                var length = U16(at) * ((flags & 0x80) != 0 ? 2 : 1);
                if (bit == 0x20) arguments = ((flags & 0x80) != 0 ? Encoding.Unicode : Encoding.Latin1).GetString(data, at + 2, length);
                at += 2 + length;
            }
            return (target, arguments);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or OverflowException or IndexOutOfRangeException) { return null; }
    }

    // Só Load + GetPath: nunca Resolve, que pode procurar no disco e regravar o atalho.
    internal static (string Target, string Arguments) LoadLink(string path)
    {
        object? link = null;
        try
        {
            link = new ShellLinkObject();
            ((IPersistFile)link).Load(path, 0); // STGM_READ
            var target = new StringBuilder(1024);
            var arguments = new StringBuilder(1024);
            ((IShellLinkW)link).GetPath(target, target.Capacity, 0, 0);
            ((IShellLinkW)link).GetArguments(arguments, arguments.Capacity);
            return (target.ToString(), arguments.ToString());
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException) { return ("", ""); }
        finally { if (link is not null) Marshal.ReleaseComObject(link); }
    }

    static string Metadata(string? target)
    {
        // Nada de rede nem da pasta do Windows.
        if (target is not { Length: > 0 } || target.StartsWith(@"\\", StringComparison.Ordinal) || target.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
            || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return "";
        try
        {
            // Unidade de rede travaria a interface; arquivo só na nuvem seria baixado (Offline, RecallOnDataAccess).
            if (new DriveInfo(Path.GetPathRoot(target)!).DriveType != DriveType.Fixed || !File.Exists(target)
                || ((int)File.GetAttributes(target) & (0x1000 | 0x400000)) != 0) return "";
            var info = FileVersionInfo.GetVersionInfo(target);
            return $"{info.ProductName} | {info.FileDescription} | {info.CompanyName}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
    }

    // Palavra inteira: "Obsidian" não é "OBS" e "Editor" não é "Tor". Sem Regex: recompilar dezenas delas custava caro.
    static string? ByKeyword(Categories categories, string text) =>
        text.Length == 0 ? null : categories.List.FirstOrDefault(c => c.Keywords.Any(k => HasWord(text, k)))?.Kind;

    static bool HasWord(string text, string word)
    {
        for (var i = 0; word.Length > 0 && (i = text.IndexOf(word, i, StringComparison.OrdinalIgnoreCase)) >= 0; i++)
            if ((i == 0 || !char.IsLetterOrDigit(text[i - 1])) && (i + word.Length == text.Length || !char.IsLetterOrDigit(text[i + word.Length]))) return true;
        return false;
    }

    /// <summary>Cerca de uma categoria: pelo tipo ou, se o usuário a criou à mão, pelo título.</summary>
    public static Fence? Find(IEnumerable<Fence> fences, string kind, Categories categories)
    {
        var title = categories.List.FirstOrDefault(c => c.Kind == kind)?.Title;
        var virtuals = fences.Where(f => f.Folder is null).ToList();
        return virtuals.FirstOrDefault(f => f.Kind == kind) ?? virtuals.FirstOrDefault(f => f.Title.Equals(title, StringComparison.OrdinalIgnoreCase));
    }

    public static Fence? Learned(Settings settings, Categories categories, string key) =>
        categories.Learned.TryGetValue(Path.GetFileName(key), out var id) ? settings.Fences.FirstOrDefault(f => f.Id == id && f.Folder is null) : null;

    /// <summary>
    /// Prévia: o que mudaria de cerca. Não altera nada. Ficam de fora os itens ensinados pelo usuário,
    /// os de regra do rules.json e os que estão numa cerca criada à mão.
    /// </summary>
    public static List<Move> Plan(Settings settings, IReadOnlyList<DesktopItem> items, IReadOnlyList<Rule> rules, Categories categories)
    {
        var virtuals = settings.Fences.Where(f => f.Folder is null).ToList();
        var moves = new List<Move>();
        foreach (var item in items)
        {
            if (Learned(settings, categories, item.Key) is not null || Rules.Target(rules, virtuals, item.Key) is not null) continue;
            var from = virtuals.FirstOrDefault(f => f.Items.Contains(item.Key, StringComparer.OrdinalIgnoreCase));
            if (from is { Kind: "" } && !categories.List.Any(c => c.Title.Equals(from.Title, StringComparison.OrdinalIgnoreCase))) continue;
            if (Classify(item, categories) is not { } kind || categories.List.FirstOrDefault(c => c.Kind == kind) is not { } category) continue;
            if (from is null || Find(virtuals, kind, categories) != from) moves.Add(new(item, category, from?.Title ?? ""));
        }
        return moves;
    }

    /// <summary>Aplica a prévia. Cria só as cercas que faltam e que vão receber algum item. Só muda o modelo.</summary>
    public static void Apply(Settings settings, IReadOnlyList<Move> moves, Categories categories, Box area)
    {
        foreach (var group in moves.GroupBy(m => m.Category))
        {
            var fence = Find(settings.Fences, group.Key.Kind, categories);
            if (fence is null)
            {
                fence = new Fence { Title = group.Key.Title, Kind = group.Key.Kind };
                fence.CopyStyle(settings.Defaults);
                var box = Free(settings.Fences, area, fence.Width, fence.Height);
                (fence.X, fence.Y) = (box.X, box.Y);
                settings.Fences.Add(fence);
            }
            Layout.Move(settings, group.Select(m => m.Item.Key).ToList(), fence);
        }
    }

    // Primeiro espaço sem cerca; se a tela estiver cheia, em cascata.
    static Box Free(IReadOnlyList<Fence> fences, Box area, int w, int h)
    {
        var taken = fences.Where(f => f.TabOf is null).Select(f => new Box(f.X, f.Y, f.Width, f.Height)).ToList();
        for (var y = area.Y + 8; y + h <= area.Bottom; y += 40)
            for (var x = area.X + 8; x + w <= area.Right; x += 40)
                if (!taken.Any(t => t.Intersects(new(x, y, w, h)))) return new(x, y, w, h);
        var step = fences.Count % 8 * 30;
        return new(area.X + 80 + step, area.Y + 80 + step, w, h);
    }

    public sealed record Move(DesktopItem Item, Category Category, string From);

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    internal class ShellLinkObject;

    // Ordem da vtable de IShellLinkW; só o necessário (SetPath é usado pelo autoteste).
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, nint findData, uint flags);
        void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription(); void GetWorkingDirectory(); void SetWorkingDirectory();
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd(); void GetIconLocation(); void SetIconLocation(); void SetRelativePath(); void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
