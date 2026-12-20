using System.Runtime.InteropServices;

namespace DeskFences.Core;

/// <summary>Pastas do sistema: o app nunca lista, monitora, grava, move ou renomeia nelas.</summary>
static class PathGuard
{
    static readonly string[] roots = new[]
        {
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
        }
        .Select(Environment.GetFolderPath).Where(p => p.Length > 0).Select(Normalize).ToArray();

    // Em qualquer unidade (a do sistema tem todas; as outras ao menos lixeira e pontos de restauração).
    static readonly string[] atDriveRoot = ["Boot", "Recovery", "System Volume Information", "$Recycle.Bin", "EFI"];

    static string Normalize(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path[8..];
        else if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) path = path[4..];
        // Sem unidade (relativo, \\?\Volume{...}, GLOBALROOT): não dá para conferir.
        if (!Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]) && !path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException(path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    /// <summary>O que pode ir para a Lixeira: arquivos de verdade, fora das pastas do sistema.</summary>
    public static List<string> Recyclable(IEnumerable<string> keys) =>
        keys.Where(k => !k.StartsWith("::", StringComparison.Ordinal) && !IsProtected(k)).ToList();

    public static bool IsProtected(string path)
    {
        if (path.StartsWith("::", StringComparison.Ordinal)) return false; // itens virtuais do Shell (Lixeira etc.)
        try
        {
            // Primeiro só o texto (rede de loopback recusada sem abrir nada); depois o caminho real no disco.
            var full = Normalize(path);
            return ByName(full) || ByName(Normalize(Final(full)));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException) { return true; } // na dúvida, protegido
    }

    static bool ByName(string full)
    {
        var drive = Path.GetPathRoot(full)!;
        if (full.Equals(Path.TrimEndingDirectorySeparator(drive), StringComparison.OrdinalIgnoreCase)) return true; // raiz de disco ou de compartilhamento
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = full[2..].Split('\\');
            var host = parts[0];
            var share = parts.Length > 1 ? parts[1] : "";
            // Compartilhamentos administrativos (C$, ADMIN$...) e o próprio computador pela rede chegam ao sistema por fora da guarda.
            if (share.EndsWith('$') || host is "." or "?" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".ipv6-literal.net", StringComparison.OrdinalIgnoreCase)
                || System.Net.IPAddress.TryParse(host, out var ip) && System.Net.IPAddress.IsLoopback(ip))
                return true;
        }
        return roots.Concat(atDriveRoot.Select(n => Path.Combine(drive, n)))
            .Any(r => full.Equals(r, StringComparison.OrdinalIgnoreCase) || full.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Caminho real (junção em qualquer pasta acima, subst, unidade mapeada, nomes 8.3). Pasta: ela mesma, então junção vale o destino.
    /// Arquivo ou nome ainda inexistente (destino de renomear): a pasta-mãe + o nome, já que renomear, mover e excluir agem sobre o próprio link.
    /// </summary>
    static string Final(string full)
    {
        var (folder, leaf) = Directory.Exists(full) ? (full, "") : (Path.GetDirectoryName(full) ?? throw new IOException(full), Path.GetFileName(full));
        using var handle = CreateFile(folder, 0x80, 7, 0, 3, 0x02000000, 0); // FILE_READ_ATTRIBUTES, compartilha tudo, OPEN_EXISTING, BACKUP_SEMANTICS (pasta)
        if (handle.IsInvalid) throw new IOException(folder);
        var buffer = new char[32768];
        var length = GetFinalPathNameByHandle(handle, buffer, buffer.Length, 0); // VOLUME_NAME_DOS
        if (length == 0 || length >= buffer.Length) throw new IOException(folder);
        return Path.Join(new string(buffer, 0, (int)length), leaf);
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW", SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, char[] path, int length, uint flags);
}
