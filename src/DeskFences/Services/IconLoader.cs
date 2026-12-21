using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using DeskFences.Interop;

namespace DeskFences.Services;

sealed record IconPixels(int Width, int Height, byte[] Pixels); // BGRA pré-multiplicado

/// <summary>Extrai ícones/miniaturas numa thread STA própria (extensões do Shell exigem STA).</summary>
static class IconLoader
{
    static readonly BlockingCollection<Action> queue = [];
    const int Limit = 400;
    static readonly Dictionary<(string, int, bool), (Task<IconPixels?> Task, long Used)> cache = [];
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IconPixels, IconPixels> blurred = [];
    static long clock;

    static IconLoader()
    {
        var thread = new Thread(() => { foreach (var work in queue.GetConsumingEnumerable()) work(); }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Chamar só na thread de UI.</summary>
    public static Task<IconPixels?> Get(string key, int size, bool overlays)
    {
        var id = (key, size, overlays);
        if (cache.TryGetValue(id, out var hit))
        {
            cache[id] = (hit.Task, ++clock);
            return hit.Task;
        }
        if (cache.Count >= Limit) cache.Remove(cache.MinBy(e => e.Value.Used).Key); // o usado há mais tempo
        var done = new TaskCompletionSource<IconPixels?>(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Add(() =>
        {
            try { done.SetResult(Extract(key, size, overlays)); }
            catch (Exception e) when (e is COMException or IOException or ArgumentException or UnauthorizedAccessException) { done.SetResult(null); }
        });
        cache[id] = (done.Task, ++clock);
        return done.Task;
    }

    /// <summary>Descarta o cache de itens que saíram do desktop.</summary>
    public static void Keep(IEnumerable<string> keys)
    {
        var present = keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in cache.Keys.Where(k => !present.Contains(k.Item1)).ToList()) cache.Remove(entry);
    }

    /// <summary>Desfoque do modo privacidade, calculado uma vez por ícone (o hover só troca a imagem).</summary>
    public static IconPixels Blur(IconPixels image) => blurred.GetValue(image, BoxBlur);

    /// <summary>Desfoque em caixa (duas passadas), sem dependência gráfica.</summary>
    static IconPixels BoxBlur(IconPixels image)
    {
        int w = image.Width, h = image.Height, radius = Math.Max(3, w / 5);
        var source = (byte[])image.Pixels.Clone();
        var target = new byte[source.Length];
        for (var pass = 0; pass < 4; pass++)
        {
            var horizontal = pass % 2 == 0;
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    for (var c = 0; c < 4; c++)
                    {
                        int sum = 0, count = 0;
                        for (var k = -radius; k <= radius; k++)
                        {
                            var xx = horizontal ? x + k : x;
                            var yy = horizontal ? y : y + k;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                            sum += source[(yy * w + xx) * 4 + c];
                            count++;
                        }
                        target[(y * w + x) * 4 + c] = (byte)(sum / count);
                    }
            (source, target) = (target, source);
        }
        // Some suavemente nas bordas: sem isto o borrão vira um quadrado. Alfa pré-multiplicado: os 4 canais juntos.
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                double dx = (x + 0.5) / w - 0.5, dy = (y + 0.5) / h - 0.5;
                var t = Math.Clamp((0.5 - Math.Sqrt(dx * dx + dy * dy)) / 0.25, 0, 1);
                var fade = t * t * (3 - 2 * t);
                for (var c = 0; c < 4; c++) source[(y * w + x) * 4 + c] = (byte)(source[(y * w + x) * 4 + c] * fade);
            }
        return new(w, h, source);
    }

    // Tamanhos que os ícones costumam trazer prontos; nos outros (20 da lista, 60/72 em escala alta) o Shell reamostra mal.
    static readonly int[] native = [16, 24, 32, 48, 256];

    public static IconPixels? Extract(string key, int size, bool overlays)
    {
        // SIIGBF_ICONONLY em pastas de 49 a 255 px: nesses tamanhos a miniatura vem minúscula dentro do quadro.
        var flags = size is > 48 and < 256 && Directory.Exists(key) ? 4u : 0u;
        var request = native.FirstOrDefault(n => n >= size, size);
        var image = Load(key, request, flags);
        // Programa sem ícone grande: o de 48 px no meio da tela de 256. Reduzido viraria um ponto; vale o pedido no tamanho exato.
        if (image is not null && request > 48 && request != size && HasAlpha(image) && SmallInCenter(image) && Load(key, size, flags) is { } exact) (image, request) = (exact, size);
        if (image is null) return null;
        if (!HasAlpha(image)) // miniaturas opacas vêm com alfa zero
            for (var i = 3; i < image.Pixels.Length; i += 4) image.Pixels[i] = 255;
        if (request == size && size > 48) RemoveFrame(image);
        Premultiply(image);
        if (Math.Max(image.Width, image.Height) > size) // reduz sem nunca ampliar, mantendo a proporção da miniatura
        {
            var scale = (double)size / Math.Max(image.Width, image.Height);
            image = Resize(image, Math.Max(1, (int)Math.Round(image.Width * scale)), Math.Max(1, (int)Math.Round(image.Height * scale)));
        }
        if (overlays) DrawOverlay(key, image);
        return image;
    }

    static IconPixels? Load(string key, int size, uint flags)
    {
        var factory = Shell.Item<IShellItemImageFactory>(key);
        nint bitmap;
        try
        {
            if (factory.GetImage(new SIZE { Cx = size, Cy = size }, flags, out bitmap) != 0) return null;
        }
        finally { Marshal.ReleaseComObject(factory); }
        try { return Read(bitmap); }
        finally { DeleteObject(bitmap); }
    }

    static bool HasAlpha(IconPixels image)
    {
        for (var i = 3; i < image.Pixels.Length; i += 4)
            if (image.Pixels[i] != 0) return true;
        return false;
    }

    /// <summary>Tudo que é visível (alfa acima do da moldura do Shell) cabe no quadrado central de 48 px.</summary>
    static bool SmallInCenter(IconPixels image)
    {
        int w = image.Width, h = image.Height, x0 = (w - 48) / 2, y0 = (h - 48) / 2;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (image.Pixels[(y * w + x) * 4 + 3] > 64 && (x < x0 || x >= x0 + 48 || y < y0 || y >= y0 + 48)) return false;
        return true;
    }

    /// <summary>Redução por média de área com pesos fracionários, em duas passadas: sem serrilhado nem colunas desiguais (ex.: 24 -> 20).</summary>
    internal static IconPixels Resize(IconPixels image, int width, int height)
    {
        var row = Pass(image.Pixels, image.Width, image.Height, width, true);
        return new(width, height, Pass(row, width, image.Height, height, false));
    }

    static byte[] Pass(byte[] source, int sw, int sh, int target, bool horizontal)
    {
        int from = horizontal ? sw : sh, lines = horizontal ? sh : sw, ow = horizontal ? target : sw;
        var output = new byte[(horizontal ? target * sh : sw * target) * 4];
        var scale = (double)from / target;
        var sum = new double[4];
        for (var line = 0; line < lines; line++)
            for (var t = 0; t < target; t++)
            {
                double start = t * scale, end = start + scale;
                Array.Clear(sum);
                for (var s = (int)start; s < end && s < from; s++)
                {
                    var weight = Math.Min(end, s + 1) - Math.Max(start, s);
                    var i = (horizontal ? line * sw + s : s * sw + line) * 4;
                    for (var c = 0; c < 4; c++) sum[c] += source[i + c] * weight;
                }
                var d = (horizontal ? line * ow + t : t * ow + line) * 4;
                for (var c = 0; c < 4; c++) output[d + c] = (byte)Math.Min(255, Math.Round(sum[c] / scale));
            }
        return output;
    }

    /// <summary>
    /// Programa sem ícone grande vem do Shell como o de 48 px no meio de uma moldura: dois anéis de 1 px
    /// quase transparentes e um terceiro vazio. Apaga a moldura; ícone de verdade não tem essa assinatura.
    /// </summary>
    internal static void RemoveFrame(IconPixels image)
    {
        int w = image.Width, h = image.Height;
        if (w < 8 || h < 8) return;
        bool Ring(int d, int min, int max)
        {
            for (var y = d; y < h - d; y++)
                for (var x = d; x < w - d; x += y == d || y == h - 1 - d ? 1 : w - 1 - 2 * d)
                    if (image.Pixels[(y * w + x) * 4 + 3] is var a && (a < min || a > max)) return false;
            return true;
        }
        if (!Ring(0, 1, 64) || !Ring(1, 1, 64) || !Ring(2, 0, 0)) return;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (x < 2 || y < 2 || x >= w - 2 || y >= h - 2) Array.Clear(image.Pixels, (y * w + x) * 4, 4);
    }

    /// <summary>
    /// O WriteableBitmap espera alfa pré-multiplicado. A maioria dos ícones vem com alfa reto, alguns (miniaturas)
    /// já pré-multiplicados: um canal acima do alfa só existe no reto.
    /// </summary>
    static void Premultiply(IconPixels image)
    {
        var p = image.Pixels;
        var straight = false;
        for (var i = 0; i < p.Length && !straight; i += 4) straight = Math.Max(p[i], Math.Max(p[i + 1], p[i + 2])) > p[i + 3];
        if (!straight) return;
        for (var i = 0; i < p.Length; i += 4)
            for (var c = 0; c < 3; c++) p[i + c] = (byte)((p[i + c] * p[i + 3] + 127) / 255);
    }

    static IconPixels? Read(nint bitmap)
    {
        if (GetObject(bitmap, Marshal.SizeOf<BITMAP>(), out var info) == 0) return null;
        var header = new BITMAPINFOHEADER { Size = 40, Width = info.Width, Height = -info.Height, Planes = 1, BitCount = 32 };
        var pixels = new byte[info.Width * info.Height * 4];
        var dc = GetDC(0);
        try { return GetDIBits(dc, bitmap, 0, (uint)info.Height, pixels, ref header, 0) == 0 ? null : new(info.Width, info.Height, pixels); }
        finally { ReleaseDC(0, dc); }
    }

    /// <summary>Seta de atalho e selos (OneDrive etc.), tirados da lista de imagens do sistema.</summary>
    static void DrawOverlay(string path, IconPixels image)
    {
        var info = new SHFILEINFO();
        // SHGFI_ICON | SHGFI_OVERLAYINDEX
        if (path.StartsWith("::", StringComparison.Ordinal) || SHGetFileInfo(path, 0, ref info, Marshal.SizeOf<SHFILEINFO>(), 0x140) == 0) return;
        DestroyIcon(info.Icon);
        var overlay = info.Index >> 24;
        if (overlay == 0) return;
        if (Shell.SHGetImageList(image.Width > 48 ? 4 : 2, typeof(IImageList).GUID, out var list) != 0) return;
        nint icon;
        try
        {
            if (list.GetOverlayImage(overlay, out var index) != 0 || list.GetIcon(index, 1, out icon) != 0) return;
        }
        finally { Marshal.ReleaseComObject(list); }
        try
        {
            if (!GetIconInfo(icon, out var parts)) return;
            var top = Read(parts.Color);
            // Selo antigo sem alfa: a máscara AND diz o que é transparente (branco).
            var mask = top is not null && !HasAlpha(top) ? Read(parts.Mask) : null;
            DeleteObject(parts.Color);
            DeleteObject(parts.Mask);
            if (top is null) return;
            if (mask is { } m && m.Pixels.Length == top.Pixels.Length)
                for (var i = 0; i < top.Pixels.Length; i += 4) top.Pixels[i + 3] = (byte)(255 - m.Pixels[i]);
            Premultiply(top);
            // A lista tem 48 ou 256 px: redução por média da área, sem serrilhado.
            var scaled = top.Width == image.Width && top.Height == image.Height ? top : Resize(top, image.Width, image.Height);
            for (var d = 0; d < image.Pixels.Length; d += 4)
            {
                var a = scaled.Pixels[d + 3];
                for (var c = 0; c < 4; c++) // "sobre" com os dois lados pré-multiplicados
                    image.Pixels[d + c] = (byte)(scaled.Pixels[d + c] + image.Pixels[d + c] * (255 - a) / 255);
            }
        }
        finally { DestroyIcon(icon); }
    }

    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public nint Bits; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int Size, Width, Height; public ushort Planes, BitCount; public int Compression, SizeImage, Xppm, Yppm, Used, Important; public int Color; }
    [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public int Icon, XHot, YHot; public nint Mask, Color; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public nint Icon; public int Index; public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }

    [DllImport("gdi32", EntryPoint = "GetObjectW")] static extern int GetObject(nint o, int size, out BITMAP info);
    [DllImport("gdi32")] static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("user32")] static extern nint GetDC(nint hwnd);
    [DllImport("user32")] static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("user32")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32")] static extern bool GetIconInfo(nint icon, out ICONINFO info);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern nint SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, int size, uint flags);
}

