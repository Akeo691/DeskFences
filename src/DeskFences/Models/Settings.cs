namespace DeskFences.Models;

sealed class Settings
{
    /// <summary>O arquivo existia, mas não deu para ler (preso por outro programa): não gravar os padrões por cima.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Locked { get; set; }
    public List<Fence> Fences { get; set; } = [];
    public bool HideIcons { get; set; } = true;
    public bool QuickHide { get; set; } = true;
    public bool MiddleClickPalette { get; set; } = true;
    public bool Privacy { get; set; }
    /// <summary>Como o ícone escondido aparece: blur, line, block, lock ou none.</summary>
    public string PrivacyStyle { get; set; } = "blur";
    /// <summary>A altura da cerca acompanha a quantidade de ícones.</summary>
    public bool AutoSize { get; set; } = true;
    /// <summary>Duplo clique no título recolhe e expande a cerca.</summary>
    public bool DoubleClickRollUp { get; set; } = true;
    /// <summary>Cada cerca vira um botão pequeno, que abre ao passar o mouse.</summary>
    public bool IconMode { get; set; }
    /// <summary>No modo ícone, os botões ficam juntos numa linha, que pode ser arrastada.</summary>
    public bool IconRow { get; set; }
    /// <summary>A linha de botões em pé (coluna).</summary>
    public bool RowVertical { get; set; }
    /// <summary>Animação dos botões (quadrado com o desenho) ao passar o mouse: off, glow (brilho), pop (vibração) ou both.</summary>
    public string ButtonAnimation { get; set; } = "both";
    /// <summary>Animação da cerca (fundo e contorno da caixa que abre); mesmos valores de ButtonAnimation. Os itens dentro não animam.</summary>
    public string FenceAnimation { get; set; } = "off";
    /// <summary>Arrastar a linha de botões pode levá-la para outro monitor. Desligado, ela fica no monitor onde está.</summary>
    public bool RowAcrossMonitors { get; set; }
    /// <summary>Onde o usuário deixou a linha; nulo = alto do monitor principal.</summary>
    public int? RowX { get; set; }
    public int? RowY { get; set; }
    /// <summary>O botão só abre com clique, não ao passar o mouse.</summary>
    /// <summary>Estilo dos botões (ver ButtonStyle.All).</summary>
    public string IconStyle { get; set; } = "line";
    /// <summary>Cor dos estilos coloridos (ver ButtonStyle.Colours).</summary>
    public string IconColor { get; set; } = "auto";
    /// <summary>Opacidade dos botões e da Lixeira, de 0,2 a 1.</summary>
    public double IconOpacity { get; set; } = 1;
    public bool IconClick { get; set; }
    /// <summary>Procura versão nova no GitHub ao abrir.</summary>
    public bool CheckUpdates { get; set; } = true;
    /// <summary>Lixeira como botão próprio, fora das cercas.</summary>
    public bool TrashButton { get; set; }
    /// <summary>Itens deixados soltos na tela, fora das cercas.</summary>
    public List<Loose> Loose { get; set; } = [];
    /// <summary>Quantas vezes cada item foi aberto por aqui (para "mais usados"). Só fica neste computador.</summary>
    public Dictionary<string, int> Opens { get; set; } = [];
    /// <summary>Itens novos vão direto para Jogos, Lojas, Utilitários... (se a cerca existir).</summary>
    public bool SmartOrganize { get; set; } = true;
    /// <summary>Arrastar para outra cerca vira exceção permanente em categories.json.</summary>
    public bool LearnFromDrag { get; set; } = true;
    public string PaletteKey { get; set; } = "Ctrl+Alt+F8";
    public string PeekKey { get; set; } = "Ctrl+Alt+F9";
    public string PrivacyKey { get; set; } = "Ctrl+Alt+F10";
    /// <summary>Resolução do monitor principal para a qual o layout acima vale.</summary>
    public string Resolution { get; set; } = "";
    /// <summary>Aparência das cercas novas.</summary>
    public Fence Defaults { get; set; } = new();
}

sealed class Fence
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "Nova cerca";
    /// <summary>Grupo padrão para itens novos: apps, folders, files ou vazio.</summary>
    public string Kind { get; set; } = "";
    /// <summary>Portal: pasta espelhada. Nulo = cerca virtual da Área de Trabalho.</summary>
    public string? Folder { get; set; }
    /// <summary>Id da cerca em cuja janela esta aparece como aba.</summary>
    public string? TabOf { get; set; }
    public string? ActiveTab { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; } = 360;
    public int Height { get; set; } = 280;
    /// <summary>Caminhos (ou ::{CLSID}) dos itens do desktop, na ordem de exibição. Vazio em portais.</summary>
    public List<string> Items { get; set; } = [];
    /// <summary>#RRGGBB; nulo segue o tema claro/escuro do Windows.</summary>
    public string? Color { get; set; }
    public string? TitleColor { get; set; }
    public double Opacity { get; set; } = 0.6;
    public string Font { get; set; } = "Segoe UI Variable";
    public double FontSize { get; set; } = 14;
    public int Radius { get; set; } = 8;
    /// <summary>always, hover ou hidden.</summary>
    public string TitleMode { get; set; } = "always";
    public int IconSize { get; set; } = 48;
    public int Spacing { get; set; } = 8;
    public bool RolledUp { get; set; }
    /// <summary>Continua em forma de caixa mesmo com o modo ícone ligado.</summary>
    public bool AsBox { get; set; }
    public bool SingleClick { get; set; }
    public bool HideOverlays { get; set; } = true;
    /// <summary>Privacidade desta cerca mesmo com o modo global desligado.</summary>
    public bool AlwaysPrivate { get; set; }
    /// <summary>O que o modo privacidade esconde nesta cerca.</summary>
    public bool MaskTitle { get; set; } = true;
    public bool MaskNames { get; set; } = true;
    public bool MaskIcons { get; set; } = true;
    public bool ListMode { get; set; }
    /// <summary>Quando a privacidade revela: hover, desktop (Área de Trabalho ativa) ou never.</summary>
    public string Reveal { get; set; } = "hover";
    /// <summary>auto (segue o Windows), light ou dark; Color próprio tem prioridade.</summary>
    public string Theme { get; set; } = "auto";
    /// <summary>Desenho do botão (Segoe Fluent Icons); nulo = o do tipo da cerca.</summary>
    public string? Icon { get; set; }
    /// <summary>Colunas de ícones da cerca; 0 = a largura dela decide.</summary>
    public int Columns { get; set; }

    public void CopyStyle(Fence from) =>
        (Color, TitleColor, Opacity, Font, FontSize, Radius, TitleMode, IconSize, Spacing, SingleClick, HideOverlays, AlwaysPrivate, MaskTitle, MaskNames, MaskIcons, ListMode, Reveal, Theme) =
        (from.Color, from.TitleColor, from.Opacity, from.Font, from.FontSize, from.Radius, from.TitleMode, from.IconSize, from.Spacing, from.SingleClick, from.HideOverlays, from.AlwaysPrivate, from.MaskTitle, from.MaskNames, from.MaskIcons, from.ListMode, from.Reveal, from.Theme);
}

sealed record DesktopItem(string Key, string Name, string Kind);

sealed class Rule
{
    /// <summary>extension, prefix, name, older (dias) ou newer (dias).</summary>
    public string Type { get; set; } = "extension";
    public string Value { get; set; } = "";
    /// <summary>Id ou título da cerca de destino.</summary>
    public string Fence { get; set; } = "";
}

sealed record Placement(string Id, int X, int Y, int Width, int Height, string? TabOf, bool RolledUp);

sealed record Category(string Kind, string Title, string[] Keywords);

/// <summary>categories.json: o que o usuário ensinou e as listas de palavras. A ordem da lista decide o empate.</summary>
sealed class Categories
{
    Dictionary<string, string> learned = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Nome do arquivo na Área de Trabalho → Id da cerca.</summary>
    public Dictionary<string, string> Learned { get => learned; set { learned = new(StringComparer.OrdinalIgnoreCase); foreach (var (k, v) in value ?? []) learned[k] = v; } } // chaves repetidas não derrubam
    /// <summary>O arquivo está com defeito: não regravar por cima.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Broken { get; set; }

    public List<Category> List { get; set; } =
    [
        new("games", "Jogos", []),
        new("stores", "Lojas e Launchers", ["Steam", "Epic Games", "Riot Client", "Cliente Riot", "Ubisoft Connect", "EA app", "Battle.net", "GOG Galaxy", "Hydra", "Rockstar Games Launcher", "Amazon Games"]),
        new("utilities", "Utilitários e Hardware", ["3DMark", "GPU-Z", "CPU-Z", "DDU", "Display Driver Uninstaller", "Afterburner", "Ryzen Master", "NVIDIA", "NoPing", "WinUtil", "Revo", "WizTree", "Windhawk", "FrameView", "Heaven Benchmark", "UniGetUI"]),
        new("web", "Navegadores e Comunicação", ["Brave", "Chrome", "Firefox", "Edge", "Tor", "Discord", "TeamSpeak", "WhatsApp", "Telegram", "Stoat"]),
        new("media", "Mídia e Criação", ["VLC", "Stremio", "OBS", "Streamlabs", "HandBrake", "Inkscape", "Affinity", "Blender", "PDF24"]),
        new("apps", "Programas", []),
        new("folders", "Pastas", []),
        new("files", "Arquivos e documentos", []),
    ];

    /// <summary>Editado à mão: descarta nulos e categorias incompletas.</summary>
    public Categories Clean()
    {
        List = (List ?? new Categories().List).Where(c => c is { Kind: not null, Title: not null })
            .Select(c => c with { Keywords = c.Keywords?.OfType<string>().ToArray() ?? [] }).ToList();
        return this;
    }
}

sealed record Loose(string Key, int X, int Y);
