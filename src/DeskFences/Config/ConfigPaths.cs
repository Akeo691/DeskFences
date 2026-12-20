namespace DeskFences.Config;

static class ConfigPaths
{
    /// <summary>Pasta config\ ao lado do .exe (modo portátil) ou %AppData%\DeskFences.</summary>
    public static string Root { get; } = Resolve();

    static string Resolve()
    {
        var portable = Path.Combine(AppContext.BaseDirectory, "config");
        return Directory.Exists(portable)
            ? portable
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskFences");
    }
}
