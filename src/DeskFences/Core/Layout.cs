using DeskFences.Models;

namespace DeskFences.Core;

record struct Box(int X, int Y, int W, int H)
{
    public readonly int Right => X + W;
    public readonly int Bottom => Y + H;
    public readonly bool Intersects(Box o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
}

/// <summary>Regras puras de encaixe e de distribuição dos itens (testadas em --selftest).</summary>
static class Layout
{
    const int Grid = 10, Reach = 12, Gap = 8;

    static int Snap(int value, IEnumerable<int> targets, bool grid = true)
    {
        var best = targets.Where(t => Math.Abs(t - value) <= Reach).OrderBy(t => Math.Abs(t - value)).ToList();
        return best.Count > 0 ? best[0] : grid ? (int)Math.Round(value / (double)Grid) * Grid : value;
    }

    /// <summary>grid: false deixa a posição livre fora dos encaixes (a linha de botões; com a grade, a diagonal saía em degraus de 10 px).</summary>
    public static Box SnapMove(Box b, IReadOnlyList<Box> others, IReadOnlyList<Box> areas, bool grid = true)
    {
        var xs = areas.SelectMany(a => new[] { a.X + Gap, a.Right - b.W - Gap })
            .Concat(others.SelectMany(o => new[] { o.X, o.Right - b.W, o.Right + Gap, o.X - b.W - Gap }));
        var ys = areas.SelectMany(a => new[] { a.Y + Gap, a.Bottom - b.H - Gap })
            .Concat(others.SelectMany(o => new[] { o.Y, o.Bottom - b.H, o.Bottom + Gap, o.Y - b.H - Gap }));
        return b with { X = Snap(b.X, xs, grid), Y = Snap(b.Y, ys, grid) };
    }

    /// <summary>Cerca que passa da tela volta para dentro do monitor onde mais aparece (ou o primeiro).</summary>
    /// <summary>mode: 0 nome A-Z, 1 nome Z-A, 2 mais recentes, 3 mais antigos, 4 tipo, 5 mais usados. Pastas sempre primeiro.</summary>
    public static List<string> Sort(IEnumerable<string> keys, int mode, Func<string, string> name, Func<string, bool> isFolder, Func<string, DateTime> date, Func<string, int>? uses = null)
    {
        var text = StringComparer.CurrentCultureIgnoreCase;
        var folders = keys.OrderBy(k => !isFolder(k));
        var sorted = mode switch
        {
            1 => folders.ThenByDescending(name, text),
            2 => folders.ThenByDescending(date),
            3 => folders.ThenBy(date),
            4 => folders.ThenBy(k => Path.GetExtension(k), text),
            5 when uses is not null => folders.ThenByDescending(uses),
            _ => folders.ThenBy(name, text),
        };
        return sorted.ThenBy(name, text).ToList();
    }

    /// <summary>Lugar do botão na linha do modo ícone, a partir do canto onde ela começa.</summary>
    public static Box RowSlot(Box row, int index, int side, int gap, bool vertical) =>
        new(row.X + (vertical ? 0 : index * (side + gap)), row.Y + (vertical ? index * (side + gap) : 0), side, side);

    /// <summary>
    /// Cerca aberta a partir de um botão da linha: cresce para o lado com mais espaço e sempre cobre o botão
    /// (senão ela abriria e fecharia sem parar). Strip diz onde fica o botão: 1 esquerda, 2 topo, 4 direita, 8 base.
    /// </summary>
    public static (Box Window, int Strip) RowPanel(Box slot, Box area, int width, int height, bool vertical)
    {
        if (vertical)
        {
            var left = slot.X - area.X <= area.Right - slot.Right;
            var w = Math.Min(width, left ? area.Right - slot.X : slot.Right - area.X);
            var h = Math.Min(height, area.H);
            return (new(left ? slot.X : slot.Right - w, Math.Clamp(slot.Y, area.Y, area.Bottom - h), w, h), left ? 1 : 4);
        }
        else
        {
            var top = slot.Y - area.Y <= area.Bottom - slot.Bottom;
            var h = Math.Min(height, top ? area.Bottom - slot.Y : slot.Bottom - area.Y);
            var start = slot.X - area.X <= area.Right - slot.Right; // como em cima/embaixo: abre para o lado com mais espaço
            var w = Math.Min(width, area.W);
            var x = start ? slot.X : slot.Right - w;
            return (new(Math.Clamp(x, area.X, area.Right - w), top ? slot.Y : slot.Bottom - h, w, h), top ? 2 : 8);
        }
    }

    public static Box Clamp(Box b, IReadOnlyList<Box> areas)
    {
        if (areas.Count == 0) return b; // sem monitor conhecido (troca em andamento): não mexe
        bool Inside(int x, int y) => areas.Any(a => x >= a.X && x < a.Right && y >= a.Y && y < a.Bottom);
        if (Inside(b.X, b.Y) && Inside(b.Right - 1, b.Y) && Inside(b.X, b.Bottom - 1) && Inside(b.Right - 1, b.Bottom - 1)) return b;
        var area = areas.MaxBy(a => (long)Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y)));
        int w = Math.Min(b.W, area.W), h = Math.Min(b.H, area.H);
        return new(Math.Clamp(b.X, area.X, area.Right - w), Math.Clamp(b.Y, area.Y, area.Bottom - h), w, h);
    }

    /// <summary>Altura (sem o cabeçalho, em DIPs) para todos os ícones caberem sem rolagem.</summary>
    public static int ContentHeight(int count, double width, int iconSize, int spacing, bool list)
    {
        var columns = list ? 1 : Math.Max(1, (int)((width - 14) / (iconSize + 34 + spacing)));
        var rows = Math.Max(1, (count + columns - 1) / columns);
        return rows * (list ? 30 : iconSize + 40 + spacing) + 8;
    }

    /// <summary>edges: 1 esquerda, 2 topo, 4 direita, 8 base.</summary>
    public static Box SnapResize(Box start, int dx, int dy, int edges, int minW, int minH, IReadOnlyList<Box> others, IReadOnlyList<Box> areas)
    {
        var xs = areas.SelectMany(a => new[] { a.X + Gap, a.Right - Gap }).Concat(others.SelectMany(o => new[] { o.X, o.Right, o.X - Gap, o.Right + Gap })).ToList();
        var ys = areas.SelectMany(a => new[] { a.Y + Gap, a.Bottom - Gap }).Concat(others.SelectMany(o => new[] { o.Y, o.Bottom, o.Y - Gap, o.Bottom + Gap })).ToList();
        int l = start.X, t = start.Y, r = start.Right, b = start.Bottom;
        if ((edges & 1) != 0) l = Math.Min(Snap(l + dx, xs), r - minW);
        if ((edges & 4) != 0) r = Math.Max(Snap(r + dx, xs), l + minW);
        if ((edges & 2) != 0) t = Math.Min(Snap(t + dy, ys), b - minH);
        if ((edges & 8) != 0) b = Math.Max(Snap(b + dy, ys), t + minH);
        return new(l, t, r - l, b - t);
    }

    /// <summary>Garante que todo item do desktop esteja em exatamente uma cerca (nenhum pode sumir).</summary>
    /// <summary>Destino de um item novo: o que o usuário ensinou, rules.json, a classificação automática, o tipo básico.</summary>
    public static bool Assign(Settings settings, IReadOnlyList<DesktopItem> items, IReadOnlyList<Rule>? rules = null,
        Func<DesktopItem, Fence?>? learned = null, Func<DesktopItem, Fence?>? smart = null)
    {
        var fences = settings.Fences.Where(f => f.Folder is null).ToList();
        if (items.Count == 0 || fences.Count == 0) return false; // enumeração falhou: não apagar nada
        var present = items.ToDictionary(i => i.Key, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var fence in fences)
            changed |= fence.Items.RemoveAll(k => !present.ContainsKey(k) || !seen.Add(k)) > 0;
        foreach (var item in items.Where(i => !seen.Contains(i.Key)))
        {
            var target = learned?.Invoke(item) ?? Rules.Target(rules ?? [], fences, item.Key) ?? smart?.Invoke(item) ?? fences.FirstOrDefault(f => f.Kind == item.Kind) ?? fences[0];
            target.Items.Add(item.Key);
            changed = true;
        }
        return changed;
    }

    public static void Move(Settings settings, IReadOnlyCollection<string> keys, Fence target, string? before = null)
    {
        foreach (var fence in settings.Fences)
            fence.Items.RemoveAll(k => keys.Contains(k, StringComparer.OrdinalIgnoreCase));
        var at = target.Items.FindIndex(k => k.Equals(before, StringComparison.OrdinalIgnoreCase));
        target.Items.InsertRange(at < 0 ? target.Items.Count : at, keys);
    }

    /// <summary>Primeira execução: os três grupos à direita do monitor principal.</summary>
    public static List<Fence> Defaults(Box area)
    {
        var rightW = Math.Min(820, area.W / 2);
        var leftW = Math.Min(560, area.W / 3);
        var x1 = area.Right - rightW - Gap;
        var x0 = x1 - leftW - Gap;
        return
        [
            new() { Title = "Programas", Kind = "apps", X = x1, Y = area.Y + Gap, Width = rightW, Height = Math.Min(700, area.H - 2 * Gap) },
            new() { Title = "Pastas", Kind = "folders", X = x0, Y = area.Y + Gap, Width = leftW, Height = 320 },
            new() { Title = "Arquivos e documentos", Kind = "files", X = x0, Y = area.Y + 320 + 2 * Gap, Width = leftW, Height = Math.Min(640, area.H - 320 - 3 * Gap) },
        ];
    }
}
