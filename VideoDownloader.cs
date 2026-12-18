using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "slashkai-pideo-hownloader", "folder.txt");
        Application.Run(new DownloadWindow(settings));
    }
}

internal sealed class DownloadWindow : Form
{
    private const string DefaultProxy = "socks5://127.0.0.1:10808";
    private const string ProxyHelp = "Адрес по умолчанию проверен с Happ." +
        "\nHapp: в расширенных настройках ищите SOCKS5 Port." +
        "\nДругие клиенты: ищите «Локальный прокси» или SOCKS5." +
        "\nПодставьте свой порт. Для системного VPN можно очистить поле.";

    private static readonly Color Canvas = Color.FromArgb(21, 20, 19);
    private static readonly Color Surface = Color.FromArgb(32, 30, 28);
    private static readonly Color Border = Color.FromArgb(66, 59, 52);
    private static readonly Color Ink = Color.FromArgb(244, 240, 233);
    private static readonly Color Muted = Color.FromArgb(191, 181, 168);
    private static readonly Color Accent = Color.FromArgb(235, 174, 76);
    private static readonly Color YouTubeAccent = Color.FromArgb(244, 83, 91);
    private static readonly Color ErrorInk = Color.FromArgb(255, 171, 163);

    private readonly TextBox folderInput = new TextBox { Name = "folder", AccessibleName = "Папка загрузок" };
    private readonly TextBox linkInput = new TextBox { Name = "link", AccessibleName = "Ссылка на видео" };
    private readonly TextBox proxyInput = new TextBox { Name = "proxy", AccessibleName = "Прокси VPN" };
    private readonly Label notice = new Label { Name = "notice", Dock = DockStyle.Fill, AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft, ForeColor = ErrorInk };
    private readonly DataGridView downloads = new DataGridView { Name = "downloads", AccessibleName = "Загрузки" };
    private readonly ProgressTrack progressTrack = new ProgressTrack();
    private readonly Button reveal = MakeButton("reveal", "Показать в папке");
    private readonly Button installYtDlp = MakeButton("install-ytdlp", "Установить yt-dlp");
    private readonly Button installYouTube = MakeButton("install-youtube", "Подготовить YouTube");
    private readonly ToolTip help = new ToolTip();
    private readonly Queue<Job> waiting = new Queue<Job>();
    private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
    private readonly string settings;
    private readonly CompletionSound completionSound;
    private readonly string proxySettings = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "proxy.txt");
    private Job active;
    private bool installing;

    internal DownloadWindow(string settingsFile)
    {
        settings = settingsFile;
        completionSound = new CompletionSound(Path.GetDirectoryName(settings), message => {
            if (IsDisposed) return;
            notice.ForeColor = Muted;
            notice.Text = message;
        });
        Text = "slashkai-pideo-hownloader";
        using (var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
        using (var loaded = new Icon(icon))
            Icon = (Icon)loaded.Clone();
        Font = new Font("Segoe UI", 10);
        BackColor = Canvas;
        ForeColor = Ink;
        ClientSize = new Size(632, 356);
        MinimumSize = new Size(505, 330);
        StartPosition = FormStartPosition.CenterScreen;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 8, Padding = new Padding(14, 12, 14, 10) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 101));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106));
        foreach (int height in new[] { 35, 35, 35, 33, 25, 10 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));

        folderInput.Text = ReadFolder();
        linkInput.MaxLength = 2048;
        proxyInput.Text = ReadProxy();
        foreach (var input in new[] { folderInput, linkInput, proxyInput })
        {
            input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            input.BackColor = Surface;
            input.ForeColor = Ink;
            input.BorderStyle = BorderStyle.FixedSingle;
        }
        var browse = MakeButton("browse", "Выбрать…");
        var submit = MakeButton("submit", "Скачать", true);
        var proxyGuide = MakeButton("proxy-guide", "Где найти?");
        proxyGuide.AccessibleDescription = ProxyHelp;
        browse.Click += delegate { ChooseFolder(); };
        submit.Click += async delegate { await Enqueue(); };
        proxyGuide.Click += delegate { help.Show(ProxyHelp, proxyGuide, 0, proxyGuide.Height, 12000); };
        AcceptButton = submit;

        layout.Controls.Add(FieldLabel("Ссылка"), 0, 0);
        layout.Controls.Add(linkInput, 1, 0);
        layout.Controls.Add(submit, 2, 0);
        layout.Controls.Add(FieldLabel("Папка"), 0, 1);
        layout.Controls.Add(folderInput, 1, 1);
        layout.Controls.Add(browse, 2, 1);
        layout.Controls.Add(FieldLabel("Прокси VPN"), 0, 2);
        layout.Controls.Add(proxyInput, 1, 2);
        layout.Controls.Add(proxyGuide, 2, 2);
        var setup = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
        installYtDlp.Width = 151;
        installYouTube.Width = 177;
        installYtDlp.Dock = installYouTube.Dock = DockStyle.None;
        installYtDlp.Height = installYouTube.Height = 27;
        installYtDlp.Click += async delegate { await InstallTools(false); };
        installYouTube.Click += async delegate { await InstallTools(true); };
        help.SetToolTip(installYtDlp, "Скачать официальный yt-dlp и проверить контрольную сумму.");
        help.SetToolTip(installYouTube, "Установить недостающие Deno и FFmpeg. Загрузка FFmpeg займёт около 200 МБ.");
        help.SetToolTip(proxyInput, ProxyHelp);
        setup.Controls.Add(installYtDlp);
        setup.Controls.Add(installYouTube);
        layout.Controls.Add(setup, 0, 3);
        layout.SetColumnSpan(setup, 3);
        layout.Controls.Add(notice, 0, 4);
        layout.SetColumnSpan(notice, 3);
        layout.Controls.Add(progressTrack, 0, 5);
        layout.SetColumnSpan(progressTrack, 3);
        ConfigureDownloads();
        layout.Controls.Add(downloads, 0, 6);
        layout.SetColumnSpan(downloads, 3);

        var footer = new Panel { Dock = DockStyle.Fill, Margin = new Padding(3, 5, 3, 0) };
        var signature = new LinkLabel { Name = "signature", Text = "slashkAI", Width = 68, Dock = DockStyle.Left,
            AccessibleName = "Открыть сайт slashkAI", LinkColor = Muted, ActiveLinkColor = Accent, VisitedLinkColor = Muted,
            LinkBehavior = LinkBehavior.HoverUnderline, Font = new Font(Font.FontFamily, 9), TextAlign = ContentAlignment.MiddleLeft };
        signature.Links.Clear();
        signature.Links.Add(0, signature.Text.Length, "https://slashkai.ru");
        signature.LinkClicked += delegate(object sender, LinkLabelLinkClickedEventArgs e) {
            try
            {
                using (Process.Start(new ProcessStartInfo((string)e.Link.LinkData) { UseShellExecute = true })) { }
            }
            catch (Win32Exception error)
            {
                notice.Text = "Не удалось открыть сайт. " + error.Message;
            }
        };
        reveal.Width = 154;
        reveal.Dock = DockStyle.Right;
        reveal.Visible = false;
        reveal.Click += delegate { RevealSelectedFile(); };
        var stamp = new Label { Name = "build", Text = "v" + BuildInfo.Version + " · " + BuildInfo.Timestamp,
            Dock = DockStyle.Fill, ForeColor = Muted, Font = new Font(Font.FontFamily, 8), TextAlign = ContentAlignment.MiddleLeft };
        var sound = new CheckBox { Name = "sound", Text = "Звук", Checked = completionSound.Enabled, Width = 70,
            Dock = DockStyle.Right, ForeColor = Muted, BackColor = Canvas, FlatStyle = FlatStyle.Flat };
        sound.CheckedChanged += delegate { completionSound.SetEnabled(sound.Checked); };
        help.SetToolTip(sound, "Звуковой сигнал после успешного скачивания.");
        footer.Controls.Add(stamp);
        footer.Controls.Add(reveal);
        footer.Controls.Add(sound);
        footer.Controls.Add(signature);
        layout.Controls.Add(footer, 0, 7);
        layout.SetColumnSpan(footer, 3);

        Controls.Add(layout);
        Shown += delegate { linkInput.Focus(); };
        FormClosed += delegate { cancellation.Cancel(); completionSound.Dispose(); help.Dispose(); };
        UpdateTools();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        if (DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
        int caption = ColorTranslator.ToWin32(Canvas);
        int text = ColorTranslator.ToWin32(Ink);
        DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
        DwmSetWindowAttribute(Handle, 36, ref text, sizeof(int));
    }

    private static Label FieldLabel(string text)
    {
        return new Label { Text = text, Dock = DockStyle.Fill, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft };
    }

    private static Button MakeButton(string name, string text, bool primary = false)
    {
        var button = new Button { Name = name, Text = text, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Surface, ForeColor = primary ? Canvas : Ink, UseVisualStyleBackColor = false };
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(255, 201, 111) : Border;
        return button;
    }

    private void ConfigureDownloads()
    {
        downloads.Dock = DockStyle.Fill;
        downloads.ReadOnly = true;
        downloads.AllowUserToAddRows = false;
        downloads.AllowUserToDeleteRows = false;
        downloads.AllowUserToResizeRows = false;
        downloads.AllowUserToResizeColumns = false;
        downloads.AutoGenerateColumns = false;
        downloads.RowHeadersVisible = false;
        downloads.ColumnHeadersVisible = false;
        downloads.MultiSelect = false;
        downloads.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        downloads.BackgroundColor = Surface;
        downloads.BorderStyle = BorderStyle.None;
        downloads.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        downloads.GridColor = Border;
        downloads.RowTemplate.Height = 30;
        downloads.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Surface, ForeColor = Ink,
            SelectionBackColor = Color.FromArgb(59, 48, 34), SelectionForeColor = Ink, Padding = new Padding(7, 0, 5, 0) };
        downloads.Columns.Add(new DataGridViewTextBoxColumn { Name = "file", HeaderText = "Файл или ссылка",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, SortMode = DataGridViewColumnSortMode.NotSortable });
        downloads.Columns.Add(new DataGridViewTextBoxColumn { Name = "status", HeaderText = "Статус", Width = 145,
            SortMode = DataGridViewColumnSortMode.NotSortable });
        downloads.SelectionChanged += delegate { UpdateRevealButton(); };
    }

    private Job SelectedJob()
    {
        return downloads.SelectedRows.Count == 0 ? null : downloads.SelectedRows[0].Tag as Job;
    }

    private void UpdateRevealButton()
    {
        Job job = SelectedJob();
        reveal.Visible = job != null && job.SavedFile != null;
    }

    private void RevealSelectedFile()
    {
        Job job = SelectedJob();
        if (job == null || job.SavedFile == null) return;
        if (!File.Exists(job.SavedFile))
        {
            notice.Text = "Файл перемещён или удалён.";
            return;
        }

        try
        {
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using (Process.Start(explorer, "/select," + Downloader.QuoteArgument(job.SavedFile))) { }
        }
        catch (Win32Exception error)
        {
            notice.Text = "Не удалось открыть папку. " + error.Message;
        }
    }

    private string ReadFolder()
    {
        try
        {
            string previous = File.ReadAllText(settings);
            if (Directory.Exists(previous)) return previous;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return Environment.GetFolderPath(Environment.SpecialFolder.MyVideos, Environment.SpecialFolderOption.DoNotVerify);
    }

    private void SaveFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            File.WriteAllText(settings, folder);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string ReadProxy()
    {
        string environmentProxy = Environment.GetEnvironmentVariable("VIDEO_PROXY");
        if (environmentProxy != null) return environmentProxy;
        try { return File.ReadAllText(proxySettings).Trim(); }
        catch (IOException) { return DefaultProxy; }
        catch (UnauthorizedAccessException) { return DefaultProxy; }
    }

    private void SaveProxy(Uri proxy)
    {
        if (proxy != null && proxy.UserInfo.Length != 0) return;
        try { File.WriteAllText(proxySettings, proxy == null ? "" : proxy.AbsoluteUri); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void ChooseFolder()
    {
        using (var dialog = new FolderBrowserDialog { Description = "Выберите папку для видео" })
        {
            if (Directory.Exists(folderInput.Text)) dialog.SelectedPath = folderInput.Text;
            if (dialog.ShowDialog(this) == DialogResult.OK) folderInput.Text = dialog.SelectedPath;
        }
    }

    private bool ReadProxyAddress(out Uri proxy)
    {
        string address = proxyInput.Text.Trim();
        proxy = null;
        if (address.Length == 0) return true;
        if (Uri.TryCreate(address, UriKind.Absolute, out proxy) && proxy.Host.Length != 0 && proxy.Port > 0 &&
            new[] { "http", "https", "socks4", "socks4a", "socks5", "socks5h" }.Contains(proxy.Scheme)) return true;
        notice.Text = "Введите адрес прокси VPN, например socks5://127.0.0.1:10808.";
        return false;
    }

    private void UpdateTools()
    {
        installYtDlp.Enabled = installYouTube.Enabled = !installing;
        installYtDlp.Visible = ToolInstaller.Find("yt-dlp.exe") == null || installing;
        installYouTube.Visible = !ToolInstaller.YouTubeReady() || installing;
    }

    private async Task InstallTools(bool forYouTube)
    {
        Uri proxy;
        if (installing || !ReadProxyAddress(out proxy)) return;
        installing = true;
        UpdateTools();
        notice.ForeColor = Muted;
        notice.Text = "Проверяем зависимости…";
        var progress = new Progress<string>(message => { if (installing && !IsDisposed) notice.Text = message; });
        try
        {
            await Task.Run(() => ToolInstaller.Install(forYouTube, proxy, progress, cancellation.Token));
            if (!IsDisposed) notice.Text = forYouTube ? "YouTube готов к работе." : "yt-dlp установлен.";
        }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested)
            {
                notice.ForeColor = ErrorInk;
                notice.Text = error.Message;
                help.SetToolTip(notice, error.Message);
            }
        }
        finally
        {
            installing = false;
            if (!IsDisposed) UpdateTools();
        }
    }

    private async Task Enqueue()
    {
        notice.ForeColor = ErrorInk;
        help.SetToolTip(notice, "");
        string url = Downloader.VideoUrl(linkInput.Text.Trim());
        if (url == null)
        {
            notice.Text = "Вставьте прямую ссылку на отдельное видео.";
            return;
        }

        if (ToolInstaller.Find("yt-dlp.exe") == null)
        {
            notice.Text = "Нажмите «Установить yt-dlp», чтобы начать загрузку.";
            UpdateTools();
            return;
        }
        if (Downloader.IsYouTube(url) && !ToolInstaller.YouTubeReady())
        {
            notice.Text = "Нажмите «Подготовить YouTube», чтобы установить нужные компоненты.";
            UpdateTools();
            return;
        }

        string folder;
        try
        {
            string input = folderInput.Text.Trim().Trim('"');
            if (!Path.IsPathRooted(input)) throw new ArgumentException();
            folder = Path.GetFullPath(input);
        }
        catch (Exception error)
        {
            if (!(error is ArgumentException || error is NotSupportedException || error is IOException)) throw;
            notice.Text = "Выберите папку или введите полный путь к ней.";
            return;
        }

        Uri proxy;
        if (!ReadProxyAddress(out proxy)) return;

        if ((active != null && active.Matches(url, folder)) || waiting.Any(job => job.Matches(url, folder)))
        {
            notice.Text = "Эта ссылка уже в очереди для выбранной папки.";
            return;
        }

        notice.Text = "";
        linkInput.Clear();
        linkInput.Focus();
        var row = new DataGridViewRow();
        row.CreateCells(downloads, url, "В очереди");
        row.Cells[0].ToolTipText = url;
        var queued = new Job(url, folder, proxy, row);
        row.Tag = queued;
        downloads.Rows.Insert(0, row);
        SaveProxy(proxy);
        waiting.Enqueue(queued);
        if (active != null) return;

        while (waiting.Count > 0 && !cancellation.IsCancellationRequested)
        {
            active = waiting.Dequeue();
            Job job = active;
            progressTrack.Begin(Downloader.IsYouTube(job.Url) ? YouTubeAccent : Accent);
            job.Row.Cells[1].Value = "Соединение…";
            var progress = new Progress<int>(percent => {
                if (active != job || IsDisposed) return;
                progressTrack.Value = percent;
                job.Row.Cells[1].Value = percent == 100 ? "Завершение…" : "Скачивается " + percent + "%";
            });
            try
            {
                string file = await Task.Run(() => Downloader.Save(job.Url, job.Folder, job.Proxy, progress, cancellation.Token));
                SaveFolder(job.Folder);
                progressTrack.Value = 100;
                job.SavedFile = file;
                job.Row.Cells[0].Value = Path.GetFileName(file);
                job.Row.Cells[0].ToolTipText = file;
                job.Row.Cells[1].Value = "Готово";
                job.Row.Cells[1].Style.ForeColor = Accent;
                job.Row.Cells[1].Style.SelectionForeColor = Accent;
                downloads.CurrentCell = job.Row.Cells[0];
                job.Row.Selected = true;
                UpdateRevealButton();
                completionSound.Play();
            }
            catch (Exception error)
            {
                if (cancellation.IsCancellationRequested) return;
                progressTrack.Value = 0;
                job.Row.Cells[0].Value = Downloader.DescribeError(error.Message, job.Proxy);
                job.Row.Cells[0].ToolTipText = job.Url + Environment.NewLine + error.Message;
                if (Downloader.IsTimeout(error.Message))
                {
                    notice.ForeColor = Muted;
                    notice.Text = "Если видео недоступно, проверьте маршрут подключения.";
                    help.SetToolTip(notice, "Проверьте VPN и адрес локального прокси, если ваш VPN-клиент его использует.");
                }
                job.Row.Cells[1].Value = "Ошибка";
                job.Row.Cells[1].Style.ForeColor = ErrorInk;
                job.Row.Cells[1].Style.SelectionForeColor = ErrorInk;
            }
            finally
            {
                active = null;
            }
        }
    }

    private sealed class Job
    {
        internal readonly string Url;
        internal readonly string Folder;
        internal readonly Uri Proxy;
        internal readonly DataGridViewRow Row;
        internal string SavedFile;

        internal Job(string url, string folder, Uri proxy, DataGridViewRow row)
        {
            Url = url;
            Folder = folder;
            Proxy = proxy;
            Row = row;
        }

        internal bool Matches(string url, string folder)
        {
            return Url == url && string.Equals(Folder, folder, StringComparison.OrdinalIgnoreCase);
        }
    }

    private sealed class ProgressTrack : Control
    {
        private readonly System.Windows.Forms.Timer animation = new System.Windows.Forms.Timer { Interval = 30 };
        private int value;
        private double shown;
        private int phase;
        private bool waitingForProgress;
        private Color color = Accent;

        internal ProgressTrack()
        {
            Name = "progress";
            AccessibleName = "Прогресс скачивания";
            AccessibleRole = AccessibleRole.ProgressBar;
            Dock = DockStyle.Fill;
            Margin = new Padding(3, 0, 3, 4);
            DoubleBuffered = true;
            animation.Tick += delegate {
                if (waitingForProgress) phase = (phase + 2) % 126;
                else
                {
                    shown += (value - shown) * 0.24;
                    if (Math.Abs(value - shown) < 0.5) { shown = value; animation.Stop(); }
                }
                Invalidate();
            };
        }

        internal void Begin(Color siteColor)
        {
            color = siteColor;
            value = 0;
            shown = 0;
            phase = 0;
            waitingForProgress = true;
            AccessibleDescription = "Соединение";
            animation.Start();
        }

        internal int Value
        {
            get { return value; }
            set
            {
                waitingForProgress = false;
                this.value = value;
                AccessibleDescription = value + "%";
                animation.Start();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var track = new SolidBrush(Border)) e.Graphics.FillRectangle(track, ClientRectangle);
            using (var fill = new SolidBrush(color))
            {
                int left = waitingForProgress ? ClientSize.Width * (phase - 26) / 100 : 0;
                int width = (int)(ClientSize.Width * (waitingForProgress ? 26 : shown) / 100);
                e.Graphics.FillRectangle(fill, left, 0, width, ClientSize.Height);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) animation.Dispose();
            base.Dispose(disposing);
        }
    }
}

internal static class Downloader
{
    private const string ProgressPrefix = "VIDEO_PROGRESS:";
    private const string FilePrefix = "VIDEO_FILE:";

    internal static string VideoUrl(string input)
    {
        Uri url;
        if (!Uri.TryCreate(input, UriKind.Absolute, out url) ||
            (url.Scheme != "https" && url.Scheme != "http") || url.UserInfo.Length != 0 || !url.IsDefaultPort ||
            url.HostNameType != UriHostNameType.Dns || url.IsLoopback || !url.Host.Contains(".")) return null;

        if (Regex.IsMatch(url.Host, @"^(?:(?:www|m)\.)?youtu\.be$|^(?:(?:www|m|music)\.)?youtube\.com$|^(?:www\.)?youtube-nocookie\.com$"))
        {
            string id = url.Host.EndsWith("youtu.be", StringComparison.Ordinal) ? url.AbsolutePath.Trim('/') :
                url.AbsolutePath == "/watch" ? HttpUtility.ParseQueryString(url.Query)["v"] :
                Regex.Match(url.AbsolutePath, @"^/(?:shorts|embed|live)/([\w-]+)/?$").Groups[1].Value;
            return id != null && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z")
                ? "https://www.youtube.com/watch?v=" + id : null;
        }

        if (!Regex.IsMatch(url.Host, @"^(?:[a-z]{2}\.|www\.|m\.)?pornhub\.(?:com|org|net)$"))
            return new UriBuilder(url) { Fragment = "" }.Uri.AbsoluteUri;

        string key = url.AbsolutePath == "/view_video.php" || url.AbsolutePath == "/video/show"
            ? HttpUtility.ParseQueryString(url.Query)["viewkey"]
            : Regex.Match(url.AbsolutePath, @"^/embed/([a-zA-Z0-9]+)/?$").Groups[1].Value;
        if (key == null || !Regex.IsMatch(key, @"\A[a-zA-Z0-9]{1,80}\z")) return null;
        string tld = url.Host.Substring(url.Host.LastIndexOf('.') + 1);
        return "https://www.pornhub." + tld + "/view_video.php?viewkey=" + key;
    }

    internal static bool IsYouTube(string url)
    {
        return url.StartsWith("https://www.youtube.com/watch?v=", StringComparison.Ordinal);
    }

    internal static string Save(string url, string folder, Uri proxy, IProgress<int> progress, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        string executable = ToolInstaller.Find("yt-dlp.exe");
        if (executable == null) throw new IOException("Нажмите «Установить yt-dlp» в окне приложения.");
        string ffmpeg = ToolInstaller.Find("ffmpeg.exe");
        bool youtube = IsYouTube(url);
        var args = new List<string> {
            "--ignore-config", "--no-playlist", "--playlist-items", "1", "--use-extractors", "default,-generic",
            "--windows-filenames", "--no-overwrites", "--no-simulate", "--continue", "--part",
            "--socket-timeout", "30", "--retries", "5", "--fragment-retries", "5", "--extractor-retries", "3",
            "--retry-sleep", "http:exp=1:20", "--retry-sleep", "fragment:exp=1:20",
            "--retry-sleep", "extractor:exp=1:20", "--abort-on-unavailable-fragments",
            "--format", youtube && ffmpeg != null ? "bv*[ext=mp4]+ba[ext=m4a]/b[ext=mp4]/b" : "b[ext=mp4]/b",
            "--paths", "home:" + folder,
            "--output", "%(title).100s [%(id)s].%(ext)s", "--print", "after_move:" + FilePrefix + "%(filepath)j",
            "--newline", "--progress", "--no-colors", "--progress-delta", "0.25",
            "--progress-template", "download:" + ProgressPrefix + "%(progress._percent_str)s"
        };
        if (proxy != null) args.AddRange(new[] { "--proxy", proxy.AbsoluteUri });
        if (ffmpeg != null) args.AddRange(new[] { "--ffmpeg-location", Path.GetDirectoryName(ffmpeg) });
        if (youtube)
        {
            string deno = ToolInstaller.Find("deno.exe");
            if (deno == null) throw new IOException("Нажмите «Подготовить YouTube», чтобы установить Deno.");
            args.AddRange(new[] { "--js-runtimes", "deno:" + deno, "--merge-output-format", "mp4" });
        }
        args.AddRange(new[] { "--", url });

        Directory.CreateDirectory(folder);
        var start = new ProcessStartInfo(executable, string.Join(" ", args.Select(QuoteArgument))) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
        string reported = null;
        using (var process = new Process { StartInfo = start })
        {
            try { process.Start(); }
            catch (Win32Exception error)
            {
                if (error.NativeErrorCode != 2) throw;
                throw new IOException("Положите yt-dlp.exe рядом с slashkai-pideo-hownloader.exe.");
            }

            using (cancellation.Register(() => {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            }))
            {
                Task<string> errors = process.StandardError.ReadToEndAsync();
                string line;
                while ((line = process.StandardOutput.ReadLine()) != null)
                {
                    int percent;
                    if (TryProgress(line, out percent)) progress.Report(percent);
                    else if (line.StartsWith(FilePrefix, StringComparison.Ordinal)) reported = line.Substring(FilePrefix.Length);
                }
                string diagnostics = errors.GetAwaiter().GetResult();
                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    string message = Lines(diagnostics).LastOrDefault(detail => detail.StartsWith("ERROR:", StringComparison.Ordinal));
                    message = message ?? "Не удалось скачать видео. Проверьте ссылку и подключение VPN.";
                    throw new IOException(Regex.Replace(message, @"\b((?:https?|socks[45]h?)://)[^\s/@]+@", "$1…@"));
                }
            }
        }

        string saved = reported == null ? null : new JavaScriptSerializer().Deserialize<string>(reported);
        if (saved == null || !File.Exists(saved) || !string.Equals(
            Path.GetDirectoryName(Path.GetFullPath(saved)).TrimEnd(Path.DirectorySeparatorChar),
            folder.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            throw new IOException("В выбранной папке нет готового файла.");
        return saved;
    }

    private static bool TryProgress(string line, out int percent)
    {
        percent = 0;
        if (!line.StartsWith(ProgressPrefix, StringComparison.Ordinal)) return false;
        string raw = line.Substring(ProgressPrefix.Length).Trim().TrimEnd('%');
        double parsed;
        if (!double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out parsed) ||
            double.IsNaN(parsed) || parsed < 0 || parsed > 100) return false;
        percent = (int)parsed;
        return true;
    }

    internal static string DescribeError(string message, Uri proxy)
    {
        if (IsTimeout(message))
            return proxy == null
                ? "Истекло время ожидания. Проверьте VPN или укажите его локальный прокси."
                : "Истекло время ожидания через прокси. Проверьте подключение VPN и повторите загрузку.";
        if (proxy != null && (message.Contains("curl: (7)") || message.Contains("curl: (97)") || message.Contains("ProxyError")))
            return "Не удалось подключиться к прокси. Проверьте адрес и включён ли VPN.";
        return message;
    }

    internal static bool IsTimeout(string message)
    {
        return message.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 || message.Contains("curl: (28)");
    }

    private static string[] Lines(string text)
    {
        return text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
    }

    internal static string QuoteArgument(string value)
    {
        string escaped = Regex.Replace(value, @"(\\*)""", "$1$1\\\"");
        return "\"" + Regex.Replace(escaped, @"\\+$", "$0$0") + "\"";
    }
}
