using System.Text.Json;
using DeskFences.Models;

namespace DeskFences.Config;

/// <summary>settings.json, rules.json e layout_LxA.json: tudo local e editável à mão.</summary>
static class SettingsStore
{
    static readonly JsonSerializerOptions options = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static T Read<T>(string name) where T : new() => Read<T>(name, out _);

    static T Read<T>(string name, out bool broken) where T : new()
    {
        broken = false;
        var path = Path.Combine(ConfigPaths.Root, name);
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), options) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            broken = true;
            // Não perder o que foi editado à mão: guarda o arquivo com defeito antes de seguir.
            try { File.Copy(path, path + ".bad", true); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            return new();
        }
    }

    static void Write<T>(string name, T value)
    {
        try
        {
            Directory.CreateDirectory(ConfigPaths.Root);
            var path = Path.Combine(ConfigPaths.Root, name);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, options));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // tenta de novo na próxima alteração
    }

    public static Settings Load() => Read<Settings>("settings.json");
    public static void Save(Settings settings) => Write("settings.json", settings);

    public static List<Rule> LoadRules() => Read<List<Rule>>("rules.json");
    public static void SaveRules(List<Rule> rules) => Write("rules.json", rules);

    public static Categories LoadCategories()
    {
        var categories = Read<Categories>("categories.json", out var broken).Clean();
        categories.Broken = broken;
        // Grava as listas padrão na primeira vez, para o usuário ter o que editar.
        if (!File.Exists(Path.Combine(ConfigPaths.Root, "categories.json"))) SaveCategories(categories);
        return categories;
    }
    public static void SaveCategories(Categories categories) { if (!categories.Broken) Write("categories.json", categories); }

    public static bool HasLayout(string resolution) => File.Exists(Path.Combine(ConfigPaths.Root, $"layout_{resolution}.json"));
    public static List<Placement> LoadLayout(string resolution) => Read<List<Placement>>($"layout_{resolution}.json");
    public static void SaveLayout(string resolution, List<Placement> layout) => Write($"layout_{resolution}.json", layout);
}
