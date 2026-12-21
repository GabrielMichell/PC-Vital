using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;

namespace PcVital;

/// <summary>
/// Atualização automática pelo GitHub: confere a última release do
/// repositório GabrielMichell/PC-Vital, avisa o usuário e, se ele aceitar,
/// baixa o zip, troca o executável e reabre já na versão nova.
/// </summary>
public static class Updater
{
    private const string LatestReleaseUrl =
        "https://api.github.com/repos/GabrielMichell/PC-Vital/releases/latest";
    public const string ReleasesPageUrl =
        "https://github.com/GabrielMichell/PC-Vital/releases";

    public sealed record UpdateInfo(
        Version Version, string Tag, string DownloadUrl, string PageUrl, string Notes);

    /// <summary>Versão atual do app (a do projeto, ex.: 3.4.3).</summary>
    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? new Version(0, 0, 0) : new Version(v.Major, v.Minor, v.Build);
        }
    }

    public static string CurrentVersionText => "v" + CurrentVersion.ToString(3);

    private static HttpClient MakeClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PC-Vital/" + CurrentVersionText);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>
    /// Procura atualização no GitHub. Retorna null se já estiver na última
    /// versão; lança exceção se não conseguir conferir (sem internet etc.).
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        using var client = MakeClient();
        using var resp = await client.GetAsync(LatestReleaseUrl);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        if (!Version.TryParse(tag.Trim().TrimStart('v', 'V'), out var latest)) return null;
        latest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
        if (latest <= CurrentVersion) return null;

        string pageUrl = root.TryGetProperty("html_url", out var h)
            ? h.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;
        string notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";

        // acha o zip da release (pc-vital-vX.Y.Z.zip)
        string? downloadUrl = null;
        if (root.TryGetProperty("assets", out var assets) &&
            assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                    asset.TryGetProperty("browser_download_url", out var u))
                {
                    downloadUrl = u.GetString();
                    if (name.Contains("pc-vital", StringComparison.OrdinalIgnoreCase)) break;
                }
            }
        }
        if (string.IsNullOrEmpty(downloadUrl)) return null;

        return new UpdateInfo(latest, tag, downloadUrl, pageUrl, notes);
    }

    /// <summary>
    /// Baixa a versão nova, prepara a troca do executável e deixa um script
    /// esperando o app fechar para copiar o novo por cima e reabrir.
    /// Retorna true quando está tudo pronto e o app deve fechar.
    /// </summary>
    public static async Task<bool> DownloadAndPrepareAsync(
        UpdateInfo info, IProgress<(int percent, string text)> progress)
    {
        string workDir = Path.Combine(Path.GetTempPath(), "PcVital-update");
        if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
        Directory.CreateDirectory(workDir);
        string zipPath = Path.Combine(workDir, "update.zip");

        progress.Report((0, $"Baixando o PC Vital {info.Tag}…"));
        using (var client = MakeClient())
        using (var resp = await client.GetAsync(info.DownloadUrl,
                   HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? 0;
            await using var src = await resp.Content.ReadAsStreamAsync();
            await using var dst = File.Create(zipPath);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await src.ReadAsync(buffer)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read));
                done += read;
                int pct = total > 0 ? (int)(done * 100 / total) : 0;
                progress.Report((pct,
                    $"Baixando o PC Vital {info.Tag}… {done / 1048576.0:0.0} MB" +
                    (total > 0 ? $" de {total / 1048576.0:0.0} MB" : "")));
            }
        }

        progress.Report((100, "Preparando a atualização…"));
        string extractDir = Path.Combine(workDir, "novo");
        ZipFile.ExtractToDirectory(zipPath, extractDir);
        string? newExe = Directory
            .EnumerateFiles(extractDir, "PcVital.exe", SearchOption.AllDirectories)
            .OrderBy(p => p.Length) // o da raiz do zip, não algum de subpasta
            .FirstOrDefault();
        if (newExe == null) throw new InvalidOperationException(
            "O arquivo baixado não tinha o PcVital.exe dentro.");

        string currentExe = Application.ExecutablePath;
        int pid = Environment.ProcessId;

        // script que espera este processo fechar, troca o exe e reabre o app
        string scriptPath = Path.Combine(workDir, "atualizar.ps1");
        string script = $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            try { Wait-Process -Id {{pid}} -Timeout 60 } catch {}
            Start-Sleep -Milliseconds 500
            for ($i = 0; $i -lt 30; $i++) {
                try {
                    Copy-Item -LiteralPath '{{EscapePs(newExe)}}' -Destination '{{EscapePs(currentExe)}}' -Force -ErrorAction Stop
                    break
                } catch { Start-Sleep -Milliseconds 500 }
            }
            Start-Process -FilePath '{{EscapePs(currentExe)}}'
            """;
        await File.WriteAllTextAsync(scriptPath, script);

        Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });
        return true;
    }

    private static string EscapePs(string path) => path.Replace("'", "''");
}
