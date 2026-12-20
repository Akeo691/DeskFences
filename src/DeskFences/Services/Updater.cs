using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DeskFences.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DeskFences.Services;

/// <summary>Atualização pelas Releases do GitHub: procura, baixa com barra, confere o SHA-256 e troca os arquivos.</summary>
static class Updater
{
    const string Latest = "https://api.github.com/repos/Akeo691/DeskFences/releases/latest";
    const string Asset = "DeskFences-win-x64.zip";

    public sealed record Release(Version Version, string Url, string Sha256, long Size);

    public static Action Exit { get; set; } = () => { };
    public static Version Current => typeof(Updater).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);
    static Window? window;

    static HttpClient Client()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DeskFences");
        return client;
    }

    /// <summary>A release mais nova que a instalada; nulo se não houver. Sem SHA-256 publicado, não serve.</summary>
    public static Release? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version) || version <= current) return null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != Asset) continue;
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            var url = asset.GetProperty("browser_download_url").GetString()!;
            if (digest?.StartsWith("sha256:") != true || !url.StartsWith("https://github.com/", StringComparison.Ordinal)) return null;
            return new(version, url, digest[7..], asset.GetProperty("size").GetInt64());
        }
        return null;
    }

    public static async Task<Release?> Check()
    {
        using var client = Client();
        client.Timeout = TimeSpan.FromSeconds(20);
        return Parse(await client.GetStringAsync(Latest), Current);
    }

    /// <summary>Verificação ao abrir o programa: sem internet ou sem release, não mostra nada.</summary>
    public static async void CheckQuietly()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15));
            if (await Check() is { } release) Prompt(release);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { }
    }

    public static void Prompt(Release release)
    {
        if (window is not null) { window.Activate(); return; }
        var text = new TextBlock { Text = $"Versão {release.Version} disponível. Você está na {Current}.", TextWrapping = TextWrapping.Wrap };
        var bar = new ProgressBar { Maximum = 100, Visibility = Visibility.Collapsed };
        var update = new Button { Content = "Atualizar agora" };
        var later = new Button { Content = "Depois" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { update, later } };
        window = Dialogs.Show("Atualização do DeskFences", new StackPanel { Padding = new(20), Spacing = 16, Children = { text, bar, buttons } }, 440, 220);
        var cancel = new CancellationTokenSource();
        window.Closed += (_, _) => { cancel.Cancel(); window = null; };
        later.Click += (_, _) => window?.Close();
        update.Click += async (_, _) =>
        {
            update.IsEnabled = false;
            bar.Visibility = Visibility.Visible;
            var progress = new Progress<int>(p => { bar.Value = p; text.Text = $"Baixando... {p}%"; });
            try
            {
                var folder = await Download(release, progress, cancel.Token);
                text.Text = "Instalando. O programa vai fechar e abrir de novo.";
                Install(folder);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                text.Text = "Não deu para atualizar: " + e.Message;
                update.IsEnabled = true;
            }
        };
    }

    static async Task<string> Download(Release release, IProgress<int> progress, CancellationToken cancel)
    {
        var folder = Directory.CreateTempSubdirectory("DeskFences_update_").FullName;
        var zip = Path.Combine(folder, Asset);
        using var client = Client();
        client.Timeout = Timeout.InfiniteTimeSpan;
        using (var response = await client.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, cancel))
        {
            response.EnsureSuccessStatusCode();
            await using var from = await response.Content.ReadAsStreamAsync(cancel);
            await using var to = File.Create(zip);
            var buffer = new byte[81920];
            long done = 0;
            var last = -1;
            for (int read; (read = await from.ReadAsync(buffer, cancel)) > 0;)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                var percent = (int)Math.Min(100, (done += read) * 100 / Math.Max(1, release.Size));
                if (percent != last) progress.Report(last = percent);
            }
        }
        await using (var check = File.OpenRead(zip))
            if (!Convert.ToHexString(await SHA256.HashDataAsync(check, cancel)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("o arquivo baixado não confere com o publicado.");
        var files = Path.Combine(folder, "arquivos");
        await Task.Run(() => System.IO.Compression.ZipFile.ExtractToDirectory(zip, files), cancel);
        return files;
    }

    // O .exe em uso não pode ser trocado: o instalador da versão nova espera este processo sair.
    static void Install(string folder)
    {
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(folder, "instalar.ps1"),
                     "-Destino", AppContext.BaseDirectory.TrimEnd('\\'), "-Esperar", Environment.ProcessId.ToString() })
            start.ArgumentList.Add(arg);
        Process.Start(start)?.Dispose();
        Exit();
    }
}
