using DeskFences.Models;

namespace DeskFences.Core;

static class Rules
{
    public static bool Matches(Rule rule, string fileName, DateTime? modified, DateTime now)
    {
        var values = rule.Value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return rule.Type switch
        {
            "extension" => values.Any(v => Path.GetExtension(fileName).Equals("." + v.TrimStart('.', '*'), StringComparison.OrdinalIgnoreCase)),
            "prefix" => values.Any(v => fileName.StartsWith(v, StringComparison.OrdinalIgnoreCase)),
            "name" => values.Any(v => fileName.Contains(v, StringComparison.OrdinalIgnoreCase)),
            "older" => int.TryParse(rule.Value, out var days) && modified < now.AddDays(-days),
            "newer" => int.TryParse(rule.Value, out var recent) && modified >= now.AddDays(-recent),
            _ => false,
        };
    }

    public static Fence? Target(IEnumerable<Rule> rules, IReadOnlyList<Fence> virtualFences, string key)
    {
        if (key.StartsWith("::", StringComparison.Ordinal) || PathGuard.IsProtected(key)) return null;
        var modified = File.Exists(key) || Directory.Exists(key) ? File.GetLastWriteTime(key) : (DateTime?)null;
        foreach (var rule in rules.Where(r => Matches(r, Path.GetFileName(key), modified, DateTime.Now)))
            if (virtualFences.FirstOrDefault(f => f.Id == rule.Fence || f.Title.Equals(rule.Fence, StringComparison.OrdinalIgnoreCase)) is { } fence)
                return fence;
        return null;
    }
}
