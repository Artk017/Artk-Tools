using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace ArtkTools.Services;

/// <summary>
/// 通过 GitHub Release 检查并安装更新（方案 A：整包更新，保留现有 Inno 安装包）。
/// <para>
/// 发布时把 <c>ArtkTools-win-Setup.exe</c> 和 <c>latest.json</c> 一起传到同一 Release，
/// 客户端读 <c>releases/latest/download/latest.json</c> 比对版本，下载后校验 SHA256 再静默安装。
/// </para>
/// </summary>
public static class AppUpdater
{
    private const string Repo = "Artk017/Artk-Tools";

    /// <summary>版本清单地址，按顺序尝试；第一项是 Release 直链（不走 API，没有 60 次/小时限流）。</summary>
    private static readonly string[] ManifestUrls =
    {
        $"https://github.com/{Repo}/releases/latest/download/latest.json",
        $"https://raw.githubusercontent.com/{Repo}/main/website/latest.json",
    };

    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static DateTimeOffset _checkedAt;
    private static UpdateInfo? _cached;

    /// <summary>更新包目录：卸载时整个 %LOCALAPPDATA%\Nova 会一起清理。</summary>
    private static string UpdateDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nova", "update");

    /// <summary>
    /// 检查是否有新版本；<paramref name="currentVersion"/> 传 MainWindow.CurrentVersion。
    /// 返回 null 表示已是最新（或清单不可用），结果缓存 10 分钟。
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync(
        string currentVersion, bool force = false, CancellationToken token = default)
    {
        if (!force && DateTimeOffset.Now - _checkedAt < CacheDuration)
        {
            return _cached;
        }

        await Gate.WaitAsync(token).ConfigureAwait(false);

        try
        {
            if (!force && DateTimeOffset.Now - _checkedAt < CacheDuration)
            {
                return _cached;
            }

            LatestManifest? manifest = await FetchManifestAsync(token).ConfigureAwait(false);
            _checkedAt = DateTimeOffset.Now;

            if (manifest?.Setup is null)
            {
                // 所有地址都拿不到清单：让调用方区分「网络失败」和「已是最新」
                throw new HttpRequestException("暂时获取不到版本清单（可能还没有发布新版本），请稍后重试");
            }

            if (!Version.TryParse(manifest.Version.Trim().TrimStart('v', 'V'), out Version? latest)
                || !Version.TryParse(currentVersion.Split('+')[0], out Version? current))
            {
                _cached = null;
                return null;
            }

            if (latest <= current)
            {
                _cached = null;
                return null;
            }

            _cached = new UpdateInfo
            {
                Version = latest.ToString(3),
                SetupFile = manifest.Setup.File,
                Size = manifest.Setup.Size,
                SizeText = manifest.Setup.SizeText,
                Sha256 = manifest.Setup.Sha256,
                Url = string.IsNullOrWhiteSpace(manifest.Setup.Url)
                    ? $"https://github.com/{Repo}/releases/latest/download/{Uri.EscapeDataString(manifest.Setup.File)}"
                    : manifest.Setup.Url,
            };

            return _cached;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>下载安装包到本地并校验 SHA256，返回可执行文件路径。</summary>
    public static async Task<string> DownloadAsync(
        UpdateInfo update, IProgress<double>? progress = null, CancellationToken token = default)
    {
        Directory.CreateDirectory(UpdateDirectory);

        string target = Path.Combine(UpdateDirectory, update.SetupFile);
        string partial = target + ".download";

        using var http = CreateClient(TimeSpan.FromMinutes(30));

        HttpResponseMessage response;
        try
        {
            response = await http
                .GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException("下载安装包失败，请检查网络后重试。");
        }

        using (response)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                throw new InvalidOperationException(
                    $"安装包还没有上传到发布页（{update.SetupFile}），请稍后再试或到官网手动下载。");
            }

            response.EnsureSuccessStatusCode();

            long total = response.Content.Headers.ContentLength ?? update.Size;

            await using (Stream input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                byte[] buffer = new byte[81920];
                long received = 0;
                int read;

                while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    received += read;

                    if (total > 0)
                    {
                        progress?.Report(received * 100d / total);
                    }
                }
            }
        }

        string hash = await ComputeSha256Async(partial, token).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(update.Sha256)
            && !hash.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(partial);
            throw new InvalidOperationException("安装包校验失败（SHA256 与版本清单不一致），请稍后重试。");
        }

        File.Move(partial, target, overwrite: true);

        // 复制自 Release 的文件带网络标记，去掉后运行不会弹安全警告
        TryUnblock(target);

        progress?.Report(100);
        return target;
    }

    /// <summary>启动安装包：静默安装，装完自动关闭正在运行的程序，不自动重启电脑。</summary>
    public static void Install(string setupPath)
    {
        Process.Start(new ProcessStartInfo(setupPath, "/SILENT /CLOSEAPPLICATIONS /NORESTART")
        {
            UseShellExecute = true,
        });
    }

    private static async Task<LatestManifest?> FetchManifestAsync(CancellationToken token)
    {
        using HttpClient http = CreateClient(TimeSpan.FromSeconds(6));

        foreach (string url in ManifestUrls)
        {
            try
            {
                string json = await http.GetStringAsync(url, token).ConfigureAwait(false);
                LatestManifest? manifest = JsonSerializer.Deserialize<LatestManifest>(json);
                if (manifest is not null && !string.IsNullOrWhiteSpace(manifest.Version))
                {
                    return manifest;
                }
            }
            catch (Exception)
            {
                // 换下一个地址
            }
        }

        return null;
    }

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ArtkTools", "1.0"));
        http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return http;
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        byte[] hash = await SHA256.HashDataAsync(stream, token).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void TryUnblock(string path)
    {
        try
        {
            File.Delete(path + ":Zone.Identifier");
        }
        catch (Exception)
        {
            // 没有标记或不允许删除都无所谓
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // 下次下载会覆盖
        }
    }

    private sealed class LatestManifest
    {
        [JsonPropertyName("version")]
        public string Version { get; set; } = string.Empty;

        [JsonPropertyName("setup")]
        public LatestAsset? Setup { get; set; }
    }

    private sealed class LatestAsset
    {
        [JsonPropertyName("file")]
        public string File { get; set; } = string.Empty;

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("sizeText")]
        public string SizeText { get; set; } = string.Empty;

        [JsonPropertyName("sha256")]
        public string Sha256 { get; set; } = string.Empty;

        [JsonPropertyName("url")]
        public string Url { get; set; } = string.Empty;
    }
}

/// <summary>一个可用的新版本。</summary>
public sealed class UpdateInfo
{
    public string Version { get; init; } = string.Empty;

    public string SetupFile { get; init; } = string.Empty;

    public long Size { get; init; }

    public string SizeText { get; init; } = string.Empty;

    public string Sha256 { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;
}
