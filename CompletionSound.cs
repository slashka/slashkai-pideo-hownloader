using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Media;

internal sealed class CompletionSound : IDisposable
{
    private readonly string disabledFile;
    private readonly Action<string> showError;
    private MediaPlayer player;
    private string audioFile;

    internal CompletionSound(string settingsDirectory, Action<string> showError)
    {
        disabledFile = Path.Combine(settingsDirectory, "sound-off");
        this.showError = showError;
        Enabled = !File.Exists(disabledFile);
    }

    internal bool Enabled { get; private set; }

    internal void SetEnabled(bool enabled)
    {
        Enabled = enabled;
        if (!enabled && player != null) player.Stop();
        try
        {
            if (enabled) File.Delete(disabledFile);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(disabledFile));
                File.WriteAllText(disabledFile, "");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal void Play()
    {
        if (!Enabled) return;
        try
        {
            if (player == null)
            {
                audioFile = AudioPath();
                player = new MediaPlayer { Volume = 0.65 };
                player.MediaFailed += delegate { if (Enabled) ShowPlaybackError(); };
            }
            player.Stop();
            player.Open(new Uri(audioFile));
            player.Play();
        }
        catch (IOException) { ShowPlaybackError(); }
        catch (UnauthorizedAccessException) { ShowPlaybackError(); }
        catch (InvalidOperationException) { ShowPlaybackError(); }
        catch (NotSupportedException) { ShowPlaybackError(); }
    }

    private string AudioPath()
    {
        byte[] content;
        using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("completion.mp3"))
        using (var buffer = new MemoryStream())
        {
            if (resource == null) throw new IOException("Отсутствует встроенный звуковой файл.");
            resource.CopyTo(buffer);
            content = buffer.ToArray();
        }

        string hash;
        using (var sha256 = SHA256.Create()) hash = BitConverter.ToString(sha256.ComputeHash(content)).Replace("-", "");
        string folder = Path.Combine(Path.GetDirectoryName(disabledFile), "media");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, hash + ".mp3");
        if (File.Exists(path)) return path;

        string temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temporary, content);
            try { File.Move(temporary, path); }
            catch (IOException) { if (!File.Exists(path)) throw; }
        }
        finally { File.Delete(temporary); }
        return path;
    }

    private void ShowPlaybackError()
    {
        showError("Видео сохранено. Windows не смогла воспроизвести сигнал MP3.");
    }

    public void Dispose()
    {
        if (player != null) player.Close();
    }
}
