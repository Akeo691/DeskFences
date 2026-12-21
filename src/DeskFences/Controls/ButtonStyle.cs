using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.UI;

namespace DeskFences.Controls;

/// <summary>Estilos dos botões: só pincéis e cantos, sem imagem nem desfoque, para não pesar.</summary>
static class ButtonStyle
{
    public static readonly (string Name, string Value)[] All =
    [
        ("Linha", "line"), ("Claro", "light"), ("Fundo colorido", "color"),
        ("Vidro (liquid glass)", "glass"), ("Círculo", "circle"), ("Desenho colorido", "accent"),
    ];

    /// <summary>Cores dos estilos coloridos: "auto" = a de cada estilo.</summary>
    public static readonly (string Name, string Value)[] Colours =
    [
        ("Automática", "auto"), ("Do papel de parede", "wallpaper"), ("Azul", "185FA5"), ("Verde", "0F6E56"), ("Vermelho", "A32D2D"),
        ("Laranja", "B4561B"), ("Amarelo", "8A6A0E"), ("Roxo", "534AB7"), ("Rosa", "993556"), ("Cinza", "5E5E5E"),
    ];

    static uint? wallpaper;

    /// <summary>Lê o papel de parede de novo na próxima pintura.</summary>
    public static void Forget() => wallpaper = null;

    static uint? Chosen(string colour) =>
        colour == "wallpaper" ? wallpaper ??= FromWallpaper()
        : uint.TryParse(colour, System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : null;

    // shortcut: usa o papel de parede principal do Windows, lido ao abrir o app ou ao trocar a opção;
    // um por monitor e troca automática ficam para se fizerem falta.
    static uint? FromWallpaper()
    {
        var path = new StringBuilder(520);
        if (!SystemParametersInfo(0x73, path.Capacity, path, 0) || !File.Exists(path.ToString())) return null; // SPI_GETDESKWALLPAPER
        try
        {
            // Noutra thread: esperar aqui, na de UI, uma operação do WinRT travaria.
            var pixels = Task.Run(async () =>
            {
                using var file = File.OpenRead(path.ToString());
                var decoder = await BitmapDecoder.CreateAsync(file.AsRandomAccessStream());
                var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                    new BitmapTransform { ScaledWidth = 32, ScaledHeight = 32 }, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
                return data.DetachPixelData();
            }).GetAwaiter().GetResult();
            double r = 0, g = 0, blue = 0, total = 0;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                // Os pontos mais vivos pesam mais; senão quase todo papel de parede daria cinza.
                double spread = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) - Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2])), weight = spread * spread + 1;
                (blue, g, r, total) = (blue + pixels[i] * weight, g + pixels[i + 1] * weight, r + pixels[i + 2] * weight, total + weight);
            }
            // Brilho médio fixo: o desenho branco continua legível em papel muito claro ou muito escuro.
            var scale = 150 / Math.Max(1, Math.Max(r, Math.Max(g, blue)) / total);
            byte Channel(double sum) => (byte)Math.Min(255, sum / total * scale);
            return (uint)(Channel(r) << 16 | Channel(g) << 8 | Channel(blue));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException) { return null; }
    }

    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")]
    static extern bool SystemParametersInfo(int action, int size, StringBuilder value, int flags);

    static readonly uint[] colours = [0x185FA5, 0x0F6E56, 0x993C1D, 0x534AB7, 0x993556, 0x854F0B, 0x3B6D11, 0xA32D2D];

    static Color Argb(byte a, uint rgb) => Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>Aplica por cima da aparência normal do botão; "line" não mexe em nada.</summary>
    public static void Apply(Grid root, FontIcon icon, string style, string colour, int index)
    {
        var chosen = style is "color" or "accent" ? Chosen(colour) : null;
        icon.ClearValue(IconElement.ForegroundProperty);
        switch (style)
        {
            case "light":
                root.Background = new SolidColorBrush(Argb(0xF2, 0xF7F7F7));
                icon.Foreground = new SolidColorBrush(Argb(0xFF, 0x1C1C1C));
                break;
            case "color":
                root.Background = new SolidColorBrush(Argb(0xFF, chosen ?? colours[Math.Max(0, index) % colours.Length]));
                icon.Foreground = new SolidColorBrush(Colors.White);
                break;
            case "glass":
                root.CornerRadius = new CornerRadius(18);
                root.Background = Gradient((0x70, 0), (0x22, 0.5), (0x40, 1));
                root.BorderThickness = new Thickness(1.5);
                root.BorderBrush = Gradient((0xE0, 0), (0x30, 0.5), (0x90, 1));
                icon.Foreground = new SolidColorBrush(Colors.White);
                break;
            case "circle":
                root.CornerRadius = new CornerRadius(32);
                break;
            case "accent":
                // Sobre o botão escuro, a cor escolhida é clareada.
                icon.Foreground = new SolidColorBrush(chosen is { } c ? Lighten(Argb(0xFF, c)) : (Color)Application.Current.Resources["SystemAccentColorLight2"]);
                break;
        }
    }

    /// <summary>Tema do texto da caixa aberta; nulo = o da própria cerca.</summary>
    public static ElementTheme? PanelTheme(string style) => style switch
    {
        "light" => ElementTheme.Light,
        "color" or "glass" => ElementTheme.Dark,
        _ => null,
    };

    /// <summary>A caixa que abre a partir do botão segue o estilo dele. Cor própria da cerca vale mais que a do estilo.</summary>
    public static void ApplyPanel(Border panel, string style, string colour, int index, byte alpha, bool ownColour)
    {
        var chosen = style is "color" or "accent" ? Chosen(colour) : null;
        switch (style)
        {
            case "light":
                // Translúcida demais, o papel de parede apagava os nomes: a opacidade escolhida vale só no terço de cima.
                if (!ownColour) panel.Background = new SolidColorBrush(Argb((byte)(170 + alpha / 3), 0xF3F3F3));
                break;
            case "color":
                var c = Argb(0xFF, chosen ?? colours[Math.Max(0, index) % colours.Length]);
                // Mais escura que o botão, para os nomes continuarem legíveis.
                if (!ownColour) panel.Background = new SolidColorBrush(Color.FromArgb(alpha, (byte)(c.R / 2), (byte)(c.G / 2), (byte)(c.B / 2)));
                (panel.BorderBrush, panel.BorderThickness) = (new SolidColorBrush(c), new Thickness(1.5));
                break;
            case "glass":
                panel.CornerRadius = new CornerRadius(20);
                if (!ownColour)
                {
                    var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                    foreach (var (rgb, at) in new[] { (0x5A5A5Au, 0.0), (0x1E1E1Eu, 0.45), (0x3A3A3Au, 1.0) })
                        fill.GradientStops.Add(new GradientStop { Color = Argb(alpha, rgb), Offset = at });
                    panel.Background = fill;
                }
                (panel.BorderBrush, panel.BorderThickness) = (Gradient((0xE0, 0), (0x30, 0.5), (0x90, 1)), new Thickness(1.5));
                break;
            case "circle":
                panel.CornerRadius = new CornerRadius(28);
                break;
            case "accent":
                var tint = chosen is { } a ? Lighten(Argb(0xFF, a)) : (Color)Application.Current.Resources["SystemAccentColorLight2"];
                (panel.BorderBrush, panel.BorderThickness) = (new SolidColorBrush(tint), new Thickness(1.5));
                break;
        }
    }

    static Color Lighten(Color c) => Color.FromArgb(255, (byte)(c.R + (255 - c.R) / 2), (byte)(c.G + (255 - c.G) / 2), (byte)(c.B + (255 - c.B) / 2));

    static LinearGradientBrush Gradient(params (byte Alpha, double At)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        foreach (var (alpha, at) in stops) brush.GradientStops.Add(new GradientStop { Color = Argb(alpha, 0xFFFFFF), Offset = at });
        return brush;
    }
}
