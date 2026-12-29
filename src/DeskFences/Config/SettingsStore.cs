using System.Text.Json;
using DeskFences.Models;

namespace DeskFences.Config;

/// <summary>settings.json, rules.json e layout_LxA.json: tudo local e editável à mão.</summary>
static class SettingsStore
{
    static readonly JsonSerializerOptions options = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static T Read<T>(string name) where T : new() => Read<T>(name, out _);

    static T Read<T>(string name, out Exception? error) where T : new()
    {
        error = null;
        var path = Path.Combine(ConfigPaths.Root, name);
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), options) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            error = e;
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

    public static Settings Load()
    {
        var settings = Read<Settings>("settings.json", out var error);
        settings.Locked = error is not null and not JsonException; // com defeito (JsonException) pode regravar: a cópia .bad já existe
        return settings;
    }
    public static void Save(Settings settings) { if (!settings.Locked) Write("settings.json", settings); }

    static bool rulesLocked; // preso por outro programa na abertura: gravar apagaria as regras do usuário
    public static List<Rule> LoadRules()
    {
        var rules = Read<List<Rule>>("rules.json", out var error);
        rulesLocked = error is not null and not JsonException;
        return rules;
    }
    public static void SaveRules(List<Rule> rules) { if (!rulesLocked) Write("rules.json", rules); }

    public static Categories LoadCategories()
    {
        var categories = Read<Categories>("categories.json", out var error).Clean();
        categories.Broken = error is not null;
        // Grava as listas padrão na primeira vez, para o usuário ter o que editar.
        if (!File.Exists(Path.Combine(ConfigPaths.Root, "categories.json"))) SaveCategories(categories);
        return categories;
    }
    public static void SaveCategories(Categories categories) { if (!categories.Broken) Write("categories.json", categories); }

    public static bool HasLayout(string resolution) => File.Exists(Path.Combine(ConfigPaths.Root, $"layout_{resolution}.json"));
    public static List<Placement> LoadLayout(string resolution) => Read<List<Placement>>($"layout_{resolution}.json");
    public static void SaveLayout(string resolution, List<Placement> layout) => Write($"layout_{resolution}.json", layout);
}
