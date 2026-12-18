using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;

internal static class ToolInstaller
{
    private static readonly string ToolsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "slashkai-pideo-hownloader", "tools");

    internal static string Find(string executable)
    {
        if (executable == "yt-dlp.exe")
        {
            string configured = Environment.GetEnvironmentVariable("YT_DLP_EXE");
            if (File.Exists(configured)) return Path.GetFullPath(configured);
        }

        var directories = new[] { AppDomain.CurrentDomain.BaseDirectory, ToolsDirectory }
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
        foreach (string directory in directories)
        {
            string path = directory.Trim().Trim('"');
            if (path.Length == 0 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
            string candidate = Path.Combine(path, executable);
            if (File.Exists(candidate)) return Path.GetFullPath(candidate);
        }
        return null;
    }

    internal static bool YouTubeReady()
    {
        return Find("yt-dlp.exe") != null && Find("deno.exe") != null &&
            Find("ffmpeg.exe") != null && Find("ffprobe.exe") != null;
    }

    internal static void Install(bool forYouTube, Uri proxy, IProgress<string> progress, CancellationToken cancellation)
    {
        InstallAsset("yt-dlp/yt-dlp", "latest", "yt-dlp.exe", new[] { "yt-dlp.exe" }, "yt-dlp", proxy, progress, cancellation);
        if (!forYouTube) return;
        InstallAsset("denoland/deno", "latest", "deno-x86_64-pc-windows-msvc.zip", new[] { "deno.exe" }, "Deno", proxy, progress, cancellation);
        InstallAsset("yt-dlp/FFmpeg-Builds", "tags/latest", "ffmpeg-master-latest-win64-gpl.zip",
            new[] { "ffmpeg.exe", "ffprobe.exe" }, "FFmpeg (около 200 МБ)", proxy, progress, cancellation);
    }

    private static void InstallAsset(string repository, string release, string assetName, string[] executables,
        string displayName, Uri proxy, IProgress<string> progress, CancellationToken cancellation)
    {
        if (executables.All(name => Find(name) != null)) return;
        cancellation.ThrowIfCancellationRequested();
        progress.Report("Устанавливается " + displayName + "…");

        string stage = Path.Combine(ToolsDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        string manifest = Path.Combine(stage, "release.json");
        string payload = Path.Combine(stage, assetName);
        try
        {
            Download("https://api.github.com/repos/" + repository + "/releases/" + release, manifest, proxy, cancellation);
            var serializer = new JavaScriptSerializer { MaxJsonLength = 4000000 };
            var information = serializer.Deserialize<ReleaseInfo>(File.ReadAllText(manifest));
            Asset asset = information.assets.SingleOrDefault(item => item.name == assetName);
            string prefix = "https://github.com/" + repository + "/releases/download/";
            if (asset == null || string.IsNullOrEmpty(asset.digest) || !asset.digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                asset.digest.Length != 71 || string.IsNullOrEmpty(asset.browser_download_url) ||
                !asset.browser_download_url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new IOException("GitHub не предоставил файл и контрольную сумму для " + displayName + ".");

            Download(asset.browser_download_url, payload, proxy, cancellation);
            using (var file = File.OpenRead(payload))
            using (var sha256 = SHA256.Create())
            {
                string hash = BitConverter.ToString(sha256.ComputeHash(file)).Replace("-", "");
                if (!string.Equals(hash, asset.digest.Substring(7), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Контрольная сумма «" + displayName + "» не совпала. Повторите установку.");
            }

            if (assetName.EndsWith(".zip", StringComparison.Ordinal))
            {
                using (var archive = ZipFile.OpenRead(payload))
                {
                    foreach (string name in executables)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var entry = archive.Entries.SingleOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
                        if (entry == null) throw new IOException("В архиве отсутствует " + name + ".");
                        entry.ExtractToFile(Path.Combine(stage, name));
                    }
                }
            }

            cancellation.ThrowIfCancellationRequested();
            foreach (string name in executables)
            {
                string destination = Path.Combine(ToolsDirectory, name);
                if (File.Exists(destination)) continue;
                try { File.Move(Path.Combine(stage, name), destination); }
                catch (IOException) { if (!File.Exists(destination)) throw; }
            }
        }
        finally
        {
            try
            {
                foreach (string file in Directory.GetFiles(stage)) File.Delete(file);
                Directory.Delete(stage);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void Download(string url, string destination, Uri proxy, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        string curl = Path.Combine(Environment.SystemDirectory, "curl.exe");
        if (!File.Exists(curl)) throw new IOException("Не найден системный curl.exe. Установите зависимость по ссылке в README.");
        var args = new List<string> { "--disable", "--fail", "--silent", "--show-error", "--location", "--proto", "=https",
            "--proto-redir", "=https", "--connect-timeout", "12", "--retry", "2", "--max-time", "600",
            "--user-agent", "slashkai-pideo-hownloader/" + BuildInfo.Version };
        if (proxy != null)
        {
            string address = proxy.AbsoluteUri;
            if (proxy.Scheme == "socks5") address = "socks5h" + address.Substring("socks5".Length);
            args.AddRange(new[] { "--proxy", address });
        }
        args.AddRange(new[] { "--output", destination, "--", url });

        var startInfo = new ProcessStartInfo(curl, string.Join(" ", args.Select(Downloader.QuoteArgument))) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
        };
        using (var process = Process.Start(startInfo))
        using (cancellation.Register(() => {
            try { process.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }))
        {
            string diagnostics = process.StandardError.ReadToEnd();
            process.WaitForExit();
            cancellation.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                string message = "GitHub не ответил на запрос установки. Проверьте подключение или воспользуйтесь ссылками в README.";
                string safe = System.Text.RegularExpressions.Regex.Replace(diagnostics.Trim(), @"\b((?:https?|socks[45]h?)://)[^\s/@]+@", "$1…@");
                throw new IOException(string.IsNullOrWhiteSpace(safe) ? message : message + " " + safe);
            }
        }
    }

    public sealed class ReleaseInfo
    {
        public Asset[] assets { get; set; }
    }

    public sealed class Asset
    {
        public string name { get; set; }
        public string browser_download_url { get; set; }
        public string digest { get; set; }
    }
}
