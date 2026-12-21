using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Text;

namespace PcVital;

public sealed class MainForm : Form
{
    private static Color Bg = Color.FromArgb(24, 30, 40);
    private static Color PanelBg = Color.FromArgb(35, 43, 56);
    private static Color Border = Color.FromArgb(70, 82, 99);
    private static Color TextMain = Color.FromArgb(230, 237, 243);
    private static Color TextMuted = Color.FromArgb(172, 182, 196);
    private static Color Purple = Color.FromArgb(168, 85, 247);
    private static readonly Color Cyan = Color.FromArgb(34, 211, 238);
    private static readonly Color Pink = Color.FromArgb(244, 114, 182);
    private static readonly Color Green = Color.FromArgb(63, 185, 80);
    private static readonly Color Orange = Color.FromArgb(240, 136, 62);
    private static readonly Color Red = Color.FromArgb(248, 81, 73);
    private static readonly Color Yellow = Color.FromArgb(210, 153, 34);
    private static Color CardFill = Color.FromArgb(45, 54, 68);

    private readonly AppSettings _settings = AppSettings.Load();
    private bool _exiting;
    private static bool _updateCheckStarted;
    private Updater.UpdateInfo? _pendingUpdate;
    private readonly System.Windows.Forms.Timer _updateTimer =
        new() { Interval = 6 * 60 * 60 * 1000 }; // confere de novo a cada 6 horas

    private void ApplyPalette()
    {
        Purple = _settings.AccentColor;
        if (_settings.Theme == "Claro")
        {
            Bg = Color.FromArgb(243, 245, 248);
            PanelBg = Color.White;
            Border = Color.FromArgb(205, 212, 220);
            TextMain = Color.FromArgb(24, 30, 38);
            TextMuted = Color.FromArgb(92, 102, 114);
            CardFill = Color.FromArgb(232, 236, 242);
        }
        HardwareMonitor.Fahrenheit = _settings.Fahrenheit;
        DetailForm.ApplyTheme(Bg, PanelBg, Border, TextMain, TextMuted);
    }

    private readonly HardwareMonitor _monitor = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private bool _busy;
    private int _tick;
    private Snapshot? _last;
    private DateTime _lastAlert = DateTime.MinValue;

    private readonly Dictionary<string, Card> _cards = new();
    private readonly ListView _sensors = MakeList("Peça", "Sensor", "Tipo", "Agora", "Mínimo", "Máximo");
    private readonly Dictionary<string, ListViewItem> _sensorItems = new();
    private readonly TextBox _sensorSearch = new();
    private readonly ListView _processes = MakeList("Programa", "Processador", "Memória", "Threads");
    private readonly FlowLayoutPanel _disksNetPanel = MakeFlow();
    private readonly FlowLayoutPanel _diskHealthPanel = MakeFlow();
    private readonly FlowLayoutPanel _systemPanel = MakeFlow();
    private readonly Button _driverButton = MakeButton("🌡️ Ativar temperatura da CPU");
    private readonly FlowLayoutPanel _graphPanel = MakeFlow();
    private readonly List<GraphCard> _graphCards = new();
    private readonly ImageList _procIcons = new() { ImageSize = new Size(20, 20), ColorDepth = ColorDepth.Depth32Bit };
    private readonly Dictionary<string, int> _procIconIndex = new();
    private readonly Dictionary<string, InfoCard> _healthCards = new();
    private readonly Dictionary<string, InfoCard> _diskNetCards = new();
    private List<InfoCard> _systemCards = new();
    private readonly Label _status = new();
    private readonly NotifyIcon _tray = new();
    private readonly List<(DateTime t, double cpu, double gpu, double ram, double cpuT, double gpuT)> _history = new();
    private readonly List<string> _csv = new() { "hora;cpu_uso;cpu_temp;gpu_uso;gpu_temp;ram_uso;download_bps;upload_bps" };

    public MainForm()
    {
        ApplyPalette();
        _timer.Interval = Math.Clamp(_settings.IntervalMs, 500, 5000);
        TopMost = _settings.AlwaysOnTop;
        Text = "PC Vital — Monitor Completo do PC";
        Size = new Size(1180, 780);
        MinimumSize = new Size(920, 600);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Bg;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 10f);
        DoubleBuffered = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var header = BuildHeader();
        var tabs = BuildTabs();
        _status.Dock = DockStyle.Bottom;
        _status.Height = 26;
        _status.Padding = new Padding(12, 4, 0, 0);
        _status.ForeColor = TextMuted;
        _status.BackColor = PanelBg;
        _status.Text = "Lendo sensores…";

        Controls.Add(tabs);
        Controls.Add(header);
        Controls.Add(_status);

        SetupTray();
        _timer.Tick += async (_, _) => await RefreshAsync();
        FormClosing += (_, e) =>
        {
            if (_settings.CloseToTray && !_exiting)
            {
                e.Cancel = true;
                Hide();
                _tray.ShowBalloonTip(2500, "PC Vital",
                    "Continuo monitorando aqui na bandeja. Clique duas vezes para abrir.",
                    ToolTipIcon.Info);
            }
        };
        Shown += async (_, _) =>
        {
            if (_settings.StartMinimized) Hide();
            _timer.Start();
            await RefreshAsync();
            _ = Task.Run(() =>
            {
                var cards = HardwareMonitor.SystemCards();
                BeginInvoke(() => FillSystemCards(cards));
            });
            if (_settings.CheckUpdates && !_updateCheckStarted)
            {
                _updateCheckStarted = true;
                _ = CheckForUpdatesAsync(manual: false);
            }
            _updateTimer.Tick += (_, _) =>
            {
                if (_settings.CheckUpdates) _ = CheckForUpdatesAsync(manual: false);
            };
            _updateTimer.Start();
        };
        FormClosed += (_, _) =>
        {
            _timer.Stop();
            _updateTimer.Stop();
            _tray.Visible = false;
            _tray.Dispose();
            _monitor.Dispose();
        };
    }

    // ---------------- layout ----------------
    private Control BuildHeader()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 86, BackColor = PanelBg, Padding = new Padding(18, 10, 18, 8) };
        header.Paint += (_, e) =>
        {
            var solid = Color.FromArgb(
                (Purple.R + PanelBg.R * 2) / 3,
                (Purple.G + PanelBg.G * 2) / 3,
                (Purple.B + PanelBg.B * 2) / 3);
            using var brush = new SolidBrush(solid);
            e.Graphics.FillRectangle(brush, header.ClientRectangle);
            using var stripe = new System.Drawing.Drawing2D.LinearGradientBrush(
                new Rectangle(0, header.Height - 3, Math.Max(1, header.Width), 3),
                Purple, Cyan, System.Drawing.Drawing2D.LinearGradientMode.Horizontal);
            e.Graphics.FillRectangle(stripe, 0, header.Height - 3, header.Width, 3);
        };
        var title = new Label
        {
            Text = "🩺 PC Vital",
            Font = new Font("Segoe UI", 22f, FontStyle.Bold),
            ForeColor = TextMain,
            AutoSize = true,
            Location = new Point(16, 6),
            BackColor = Color.Transparent
        };
        var sub = new Label
        {
            Text = IsAdmin()
                ? "Temperatura, uso, memória, discos, rede, ventoinhas e voltagens — tudo ao vivo  •  clique num cartão para ver os detalhes  •  por Gabriel Michel"
                : "⚠ Sem administrador: algumas temperaturas podem não aparecer  •  por Gabriel Michel",
            ForeColor = TextMuted,
            AutoSize = true,
            Location = new Point(20, 52),
            BackColor = Color.Transparent
        };
        header.Controls.Add(title);
        header.Controls.Add(sub);

        _driverButton.Visible = false;
        _driverButton.BackColor = Orange;
        _driverButton.ForeColor = Color.FromArgb(40, 26, 0);
        _driverButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _driverButton.Location = new Point(header.Width - 560, 24);
        _driverButton.Click += async (_, _) => await InstallSensorDriverAsync();
        header.Controls.Add(_driverButton);

        var github = MakeButton("🐙 GitHub  •  GabrielMichell");
        github.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        github.Location = new Point(header.Width - 300, 24);
        github.BackColor = Color.FromArgb(32, 32, 42);
        github.Tag = "fixed-colors";
        github.ForeColor = Color.White;
        github.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        github.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://github.com/GabrielMichell")
                { UseShellExecute = true });
            }
            catch { }
        };
        header.Controls.Add(github);
        header.Resize += (_, _) =>
        {
            github.Location = new Point(header.Width - github.Width - 18, 24);
            _driverButton.Location = new Point(github.Location.X - _driverButton.Width - 12, 24);
        };
        return header;
    }

    private Control BuildTabs()
    {
        var container = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        var strip = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = 48, BackColor = PanelBg,
            Padding = new Padding(8, 6, 8, 6), WrapContents = false
        };
        var content = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        var pages = new List<(Button btn, Panel page)>();
        void AddPage(string title, Panel page)
        {
            page.Dock = DockStyle.Fill;
            page.Visible = pages.Count == 0;
            var btn = new Button
            {
                Text = title,
                AutoSize = true,
                Height = 36,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                Margin = new Padding(3, 0, 3, 0),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            void Style()
            {
                bool sel = page.Visible;
                btn.BackColor = sel ? Purple : Bg;
                btn.ForeColor = sel ? Color.White : TextMain;
            }
            btn.Click += (_, _) =>
            {
                foreach (var (b, pg) in pages) pg.Visible = pg == page;
                foreach (var (b, pg) in pages)
                {
                    bool sel = pg.Visible;
                    b.BackColor = sel ? Purple : Bg;
                    b.ForeColor = sel ? Color.White : TextMain;
                }
            };
            pages.Add((btn, page));
            strip.Controls.Add(btn);
            content.Controls.Add(page);
            Style();
        }

        // Visão geral
        var overview = new Panel { BackColor = Bg }; string overviewTitle = "🏠 Início";
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(14),
            BackColor = Bg
        };
        AddCard(flow, "cpu", "🖥️", "Processador (CPU)", Purple);
        AddCard(flow, "cputemp", "🌡️", "Temperatura da CPU", Red);
        AddCard(flow, "gpu", "🎮", "Placa de vídeo (GPU)", Cyan);
        AddCard(flow, "gputemp", "🌡️", "Temperatura da GPU", Orange);
        AddCard(flow, "ram", "🧠", "Memória RAM", Pink);
        AddCard(flow, "vram", "💾", "Memória da GPU (VRAM)", Cyan);
        AddCard(flow, "net", "🌐", "Rede", Green);
        AddCard(flow, "disk", "💽", "Armazenamento", Yellow);
        AddCard(flow, "diskhealth", "❤️", "Saúde do SSD/HD", Green);
        AddCard(flow, "fan", "🌀", "Ventoinhas", Cyan);
        AddCard(flow, "power", "⚡", "Energia / Bateria", Orange);
        AddCard(flow, "uptime", "⏱️", "Tempo ligado", Purple);
        AddCard(flow, "procs", "🧩", "Processos", Pink);
        overview.Controls.Add(flow);

        // Sensores
        var sensorsPage = new Panel { BackColor = Bg }; string sensorsPageTitle = "🌡️ Sensores";
        var searchBar = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Bg, Padding = new Padding(14, 8, 14, 6) };
        _sensorSearch.Dock = DockStyle.Fill;
        _sensorSearch.BackColor = PanelBg;
        _sensorSearch.ForeColor = TextMain;
        _sensorSearch.BorderStyle = BorderStyle.FixedSingle;
        _sensorSearch.PlaceholderText = "🔎 Buscar sensor… (ex.: temperatura, ventoinha, voltagem, clock)";
        _sensorSearch.TextChanged += (_, _) => { if (_last != null) UpdateSensors(_last); };
        searchBar.Controls.Add(_sensorSearch);
        _sensors.Dock = DockStyle.Fill;
        sensorsPage.Controls.Add(_sensors);
        sensorsPage.Controls.Add(searchBar);
        _sensors.OwnerDraw = true;
        _sensors.DrawColumnHeader += (_, e) =>
        {
            using var bg = new SolidBrush(Border);
            e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "",
                new Font("Segoe UI", 10f, FontStyle.Bold), Rectangle.Inflate(e.Bounds, -8, 0),
                TextMain, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
        _sensors.DrawItem += (_, e) => e.DrawDefault = false;
        _sensors.DrawSubItem += (_, e) =>
        {
            using var bg = new SolidBrush(PanelBg);
            e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? "", _sensors.Font,
                Rectangle.Inflate(e.Bounds, -8, 0), TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using var grid = new Pen(Color.FromArgb(70, Border));
            e.Graphics.DrawLine(grid, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(grid, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
        };
        DoubleBuffer(_sensors);
        _sensors.Resize += (_, _) => FitColumns(_sensors, new[] { 260, 260, 150, 130, 130, 130 });

        // Processos
        var procPage = new Panel { BackColor = Bg }; string procPageTitle = "🧩 Programas";
        _processes.Dock = DockStyle.Fill;
        _processes.OwnerDraw = true;
        _processes.DrawColumnHeader += (_, e) =>
        {
            using var bg = new SolidBrush(Border);
            e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "",
                new Font("Segoe UI", 10f, FontStyle.Bold), Rectangle.Inflate(e.Bounds, -8, 0),
                TextMain, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
        _processes.DrawItem += (_, e) => e.DrawDefault = false;
        _processes.DrawSubItem += (_, e) =>
        {
            var proc = (ProcessRow)e.Item.Tag!;
            double heat = e.ColumnIndex switch
            {
                1 => proc.CpuPercent / 60,
                2 => proc.RamMb / 4096,
                _ => -1
            };
            using var bg = new SolidBrush(PanelBg);
            e.Graphics.FillRectangle(bg, e.Bounds);
            if (heat >= 0)
            {
                using var heatBrush = new SolidBrush(DetailForm.HeatColor(heat));
                e.Graphics.FillRectangle(heatBrush, e.Bounds);
            }
            var textBounds = Rectangle.Inflate(e.Bounds, -8, 0);
            if (e.ColumnIndex == 0 && e.Item.ImageIndex >= 0)
            {
                _procIcons.Draw(e.Graphics, e.Bounds.X + 6,
                    e.Bounds.Y + (e.Bounds.Height - 20) / 2, e.Item.ImageIndex);
                textBounds = new Rectangle(textBounds.X + 28, textBounds.Y,
                    textBounds.Width - 28, textBounds.Height);
            }
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? "", _processes.Font,
                textBounds,
                heat > 0.3 ? Color.FromArgb(40, 26, 0) : TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using var grid = new Pen(Color.FromArgb(70, Border));
            e.Graphics.DrawLine(grid, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(grid, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
        };
        _processes.SmallImageList = _procIcons;
        procPage.Controls.Add(_processes);
        procPage.Controls.Add(MakeLegendPanel());
        DoubleBuffer(_processes);
        _processes.Resize += (_, _) => FitColumns(_processes, new[] { 340, 170, 170, 130 });

        // Discos e rede
        var dnPage = new Panel { BackColor = Bg }; string dnPageTitle = "💽 Discos e internet";
        dnPage.Controls.Add(_disksNetPanel);

        // Saúde dos discos
        var healthPage = new Panel { BackColor = Bg }; string healthPageTitle = "❤️ Saúde dos discos";
        healthPage.Controls.Add(_diskHealthPanel);

        // Gráficos
        var graphPage = new Panel { BackColor = Bg }; string graphPageTitle = "📈 Gráficos";
        foreach (var (icon, title, accent, unit) in new[]
        {
            ("🖥️", "Processador", Purple, "%"),
            ("🎮", "Placa de vídeo", Cyan, "%"),
            ("🧠", "Memória RAM", Pink, "%"),
            ("🌡️", "Temperatura do processador", Red, "°C"),
            ("🌡️", "Temperatura da placa de vídeo", Orange, "°C")
        })
        {
            var card = new GraphCard(icon, title, accent, unit);
            _graphCards.Add(card);
            _graphPanel.Controls.Add(card);
        }
        graphPage.Controls.Add(_graphPanel);

        // Sistema
        var sysPage = new Panel { BackColor = Bg }; string sysPageTitle = "ℹ️ Meu PC";
        var copyBar = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Bg, Padding = new Padding(14, 8, 14, 6) };
        var copyBtn = MakeButton("📋 Copiar resumo do PC");
        copyBtn.Dock = DockStyle.Left;
        copyBtn.Click += (_, _) => CopyPcSummary();
        copyBar.Controls.Add(copyBtn);
        sysPage.Controls.Add(_systemPanel);
        sysPage.Controls.Add(copyBar);

        var historyPage = BuildHistoryPage();
        var settingsPage = BuildSettingsPage();
        AddPage(overviewTitle, overview);
        AddPage(sensorsPageTitle, sensorsPage);
        AddPage(procPageTitle, procPage);
        AddPage(dnPageTitle, dnPage);
        AddPage(healthPageTitle, healthPage);
        AddPage(graphPageTitle, graphPage);
        AddPage(sysPageTitle, sysPage);
        AddPage("📜 Histórico", historyPage);
        AddPage("⚙️ Configurações", settingsPage);
        container.Controls.Add(content);
        container.Controls.Add(strip);
        return container;
    }

    private void AddCard(Control parent, string key, string icon, string title, Color accent)
    {
        var card = new Card(icon, title, accent);
        card.Clicked += () => OpenDetail(key, icon, title, accent);
        _cards[key] = card;
        parent.Controls.Add(card);
    }

    private static Button MakeButton(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Height = 34,
        BackColor = Bg,
        ForeColor = TextMain,
        FlatStyle = FlatStyle.Flat,
        FlatAppearance = { BorderColor = Border },
        Margin = new Padding(6, 0, 0, 0),
        Cursor = Cursors.Hand
    };

    private static ListView MakeList(params string[] columns)
    {
        var lv = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            GridLines = false,
            BackColor = PanelBg,
            ForeColor = TextMain,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 10f)
        };
        foreach (var c in columns)
            lv.Columns.Add(c, c is "Hardware" or "Sensor" or "Processo" ? 300 : 140);
        return lv;
    }

    private static FlowLayoutPanel MakeFlow() => new()
    {
        Dock = DockStyle.Fill,
        AutoScroll = true,
        Padding = new Padding(14),
        BackColor = Bg
    };

    private void SetupTray()
    {
        _tray.Text = "PC Vital";
        try { _tray.Icon = Icon; } catch { }
        _tray.Visible = true;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir PC Vital", null, (_, _) => { Show(); WindowState = FormWindowState.Normal; Activate(); });
        menu.Items.Add("Sair", null, (_, _) => { _exiting = true; Close(); });
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => { Show(); WindowState = FormWindowState.Normal; Activate(); };
        _tray.BalloonTipClicked += (_, _) =>
        {
            Show(); WindowState = FormWindowState.Normal; Activate();
            if (_pendingUpdate != null)
            {
                var info = _pendingUpdate;
                _pendingUpdate = null;
                PromptUpdate(info);
            }
        };
    }

    // ---------------- atualização automática (GitHub) ----------------
    private async Task CheckForUpdatesAsync(bool manual)
    {
        try
        {
            var info = await Updater.CheckAsync();
            if (IsDisposed) return;
            if (info == null)
            {
                if (manual)
                    MessageBox.Show(
                        $"Você já está na versão mais nova do PC Vital ({Updater.CurrentVersionText}). ✅",
                        "PC Vital", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!Visible)
            {
                // minimizado na bandeja: avisa pelo balãozinho, sem abrir janela do nada
                _pendingUpdate = info;
                _tray.ShowBalloonTip(8000, "🔄 PC Vital tem atualização!",
                    $"Saiu a versão {info.Tag} (você está na {Updater.CurrentVersionText}). " +
                    "Clique aqui para atualizar.",
                    ToolTipIcon.Info);
                return;
            }
            PromptUpdate(info);
        }
        catch
        {
            if (manual && !IsDisposed)
                MessageBox.Show(
                    "Não consegui conferir atualizações agora. 😕\n" +
                    "Verifique sua internet e tente de novo daqui a pouco.",
                    "PC Vital", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void PromptUpdate(Updater.UpdateInfo info)
    {
        string notes = info.Notes.Trim();
        if (notes.Length > 500) notes = notes[..500].TrimEnd() + "…";
        string msg =
            $"🔄 Tem atualização do PC Vital!\n\n" +
            $"Você está na {Updater.CurrentVersionText} e saiu a {info.Tag}." +
            (notes.Length > 0 ? $"\n\n{notes}" : "") +
            "\n\nQuer atualizar agora? Eu baixo a versão nova, troco o programa " +
            "e reabro já atualizado — suas configurações ficam como estão.";
        var r = MessageBox.Show(msg, "Atualização do PC Vital",
            MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (r == DialogResult.Yes) _ = InstallUpdateAsync(info);
    }

    private async Task InstallUpdateAsync(Updater.UpdateInfo info)
    {
        var form = new Form
        {
            Text = "Atualizando o PC Vital…",
            Size = new Size(460, 170),
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ControlBox = false,
            BackColor = Bg,
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 10.5f),
            TopMost = true
        };
        var label = new Label
        {
            Text = $"Baixando o PC Vital {info.Tag}…",
            Dock = DockStyle.Top,
            Height = 60,
            Padding = new Padding(18, 16, 18, 0)
        };
        var bar = new ProgressBar
        {
            Dock = DockStyle.Top,
            Height = 26,
            Margin = new Padding(18, 0, 18, 0),
            Style = ProgressBarStyle.Continuous
        };
        var barWrap = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(18, 4, 18, 0) };
        bar.Dock = DockStyle.Fill;
        barWrap.Controls.Add(bar);
        form.Controls.Add(barWrap);
        form.Controls.Add(label);
        form.Show(this);
        try
        {
            var progress = new Progress<(int percent, string text)>(p =>
            {
                bar.Value = Math.Clamp(p.percent, 0, 100);
                label.Text = p.text;
            });
            await Updater.DownloadAndPrepareAsync(info, progress);
            label.Text = "Pronto! Reabrindo já na versão nova… 🚀";
            bar.Value = 100;
            await Task.Delay(700);
            _exiting = true;
            form.Close();
            Close(); // o script troca o exe e reabre o app atualizado
        }
        catch (Exception ex)
        {
            form.Close();
            var r = MessageBox.Show(
                "Não consegui baixar a atualização. 😕\n" + ex.Message +
                "\n\nQuer abrir a página de downloads no GitHub para baixar manualmente?",
                "PC Vital", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r == DialogResult.Yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(info.PageUrl) { UseShellExecute = true });
                }
                catch { }
            }
        }
    }

    private static bool IsAdmin()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    // ---------------- atualização ----------------
    private async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            _tick++;
            var snap = await Task.Run(() => _monitor.Collect(true));
            if (IsDisposed) return;
            _last = snap;
            UpdateUi(snap);
        }
        catch (Exception ex)
        {
            _status.Text = "Erro ao ler sensores: " + ex.Message;
        }
        finally { _busy = false; }
    }

    private void UpdateUi(Snapshot s)
    {
        string F(double? v, string fmt, string suf = "") => HardwareMonitor.Fmt(v, fmt, suf);

        _cards["cpu"].Set(F(s.CpuLoad, "0", " %"),
            $"{s.CpuName}\nClock: {(s.CpuClockMhz.HasValue ? $"{s.CpuClockMhz / 1000:0.00} GHz" : "—")}  •  {F(s.CpuPowerW, "0.0", " W")}",
            s.CpuLoad, TempColor(s.CpuLoad, 70, 90));
        _cards["cputemp"].Set(HardwareMonitor.TempText(s.CpuTemp),
            s.CpuTemp.HasValue ? TempVerdict(s.CpuTemp.Value) : "Sensor não encontrado\n(rode como administrador)",
            s.CpuTemp, TempColor(s.CpuTemp, 75, 90));
        _cards["gpu"].Set(F(s.GpuLoad, "0", " %"),
            $"{s.GpuName}\nClock: {(s.GpuClockMhz.HasValue ? $"{s.GpuClockMhz:0} MHz" : "—")}  •  {F(s.GpuPowerW, "0.0", " W")}",
            s.GpuLoad, TempColor(s.GpuLoad, 85, 98));
        _cards["gputemp"].Set(HardwareMonitor.TempText(s.GpuTemp),
            s.GpuTemp.HasValue ? TempVerdict(s.GpuTemp.Value) : "Sensor não encontrado",
            s.GpuTemp, TempColor(s.GpuTemp, 75, 88));
        _cards["ram"].Set(F(s.RamPercent, "0", " %"),
            $"{F(s.RamUsedGb, "0.0")} de {F(s.RamTotalGb, "0.0", " GB")} em uso",
            s.RamPercent, TempColor(s.RamPercent, 75, 92));
        double? vramPct = s.VramUsedMb.HasValue && s.VramTotalMb is > 0
            ? s.VramUsedMb / s.VramTotalMb * 100 : null;
        _cards["vram"].Set(vramPct.HasValue ? $"{vramPct:0} %" : "—",
            $"{F(s.VramUsedMb.HasValue ? s.VramUsedMb / 1024 : null, "0.0")} de {F(s.VramTotalMb.HasValue ? s.VramTotalMb / 1024 : null, "0.0", " GB")}",
            vramPct, TempColor(vramPct, 80, 95));
        _cards["net"].Set($"⬇ {HardwareMonitor.FormatRate(s.NetDownBps)}",
            $"⬆ Enviando: {HardwareMonitor.FormatRate(s.NetUpBps)}",
            null, Green);

        var (diskText, diskDetail, diskPct) = MainDisk();
        _cards["disk"].Set(diskText,
            diskDetail + (s.StorageTemp.HasValue ? $"\n🌡️ {s.StorageName}: {s.StorageTemp:0.0} °C" : ""),
            diskPct, TempColor(diskPct, 80, 93));
        if (s.Disks.Count == 0)
        {
            _cards["diskhealth"].Set("—", "Nenhum disco detectado\npara leitura de saúde", null, TextMuted);
        }
        else
        {
            var worstDisk = s.Disks
                .OrderBy(d => d.AtRisk ? 0 : d.Warning ? 1 : 2)
                .ThenBy(d => d.HealthPercent ?? 101)
                .First();
            string big = worstDisk.AtRisk ? "Crítica"
                : worstDisk.HealthPercent.HasValue ? $"{worstDisk.HealthPercent:0} %"
                : worstDisk.HealthStatus == "Saudável" ? "🟢 OK" : worstDisk.HealthStatus;
            string detail = $"{worstDisk.Name}\n{worstDisk.PlainStatus}" +
                (s.Disks.Count > 1 ? $"  •  +{s.Disks.Count - 1} disco(s)" : "");
            _cards["diskhealth"].SetAlert(worstDisk.AtRisk);
            _cards["diskhealth"].Set(big, detail, worstDisk.HealthPercent,
                worstDisk.AtRisk ? Red
                : worstDisk.HealthPercent.HasValue
                    ? worstDisk.HealthPercent >= 50 ? Green : worstDisk.HealthPercent >= 20 ? Orange : Red
                    : worstDisk.Warning ? Orange : Green);
        }
        _cards["fan"].Set(F(s.MaxFanRpm, "0", " RPM"),
            s.GpuFanRpm.HasValue ? $"Ventoinha da GPU: {s.GpuFanRpm:0} RPM" : "Maior rotação detectada",
            s.MaxFanRpm.HasValue ? Math.Min(100, s.MaxFanRpm.Value / 30) : null, Cyan);
        _cards["power"].Set(
            s.BatteryPercent.HasValue ? $"{s.BatteryPercent:0} %" : F(s.CpuPowerW, "0", " W"),
            s.BatteryPercent.HasValue
                ? $"Bateria{(s.BatteryPowerW.HasValue ? $"  •  {s.BatteryPowerW:0.0} W" : "")}"
                : $"CPU {F(s.CpuPowerW, "0.0", " W")}  •  GPU {F(s.GpuPowerW, "0.0", " W")}",
            s.BatteryPercent, Orange);
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        _cards["uptime"].Set($"{(int)up.TotalHours}h {up.Minutes:00}min",
            $"{Environment.MachineName}  •  {Environment.ProcessorCount} threads",
            null, Purple);
        var top = s.Processes.FirstOrDefault();
        _cards["procs"].Set($"{Process.GetProcesses().Length}",
            top != null ? $"Maior uso: {top.Name} ({top.CpuPercent:0.0} % CPU)" : "processos abertos",
            null, Pink);

        UpdateSensors(s);
        UpdateProcesses(s);
        FillDisksNetCards(s);
        FillHealthCards(s);
        UpdateSystemUptime();
        UpdateSystemDynamic(s);
        UpdateGraphCards(s);
        _driverButton.Visible = !s.CpuTemp.HasValue;

        _history.Add((s.Time, s.CpuLoad ?? 0, s.GpuLoad ?? 0, s.RamPercent ?? 0,
            s.CpuTemp ?? double.NaN, s.GpuTemp ?? double.NaN));
        if (_history.Count > 600) _history.RemoveAt(0);
        _csv.Add($"{s.Time:HH:mm:ss};{s.CpuLoad:0.0};{s.CpuTemp:0.0};{s.GpuLoad:0.0};{s.GpuTemp:0.0};{s.RamPercent:0.0};{s.NetDownBps:0};{s.NetUpBps:0}");
        if (_csv.Count > 20000) _csv.RemoveAt(1);

        double worst = Math.Max(s.CpuTemp ?? 0, s.GpuTemp ?? 0);
        var diskAtRisk = s.Disks.FirstOrDefault(d => d.AtRisk);
        string statusText = diskAtRisk != null
            ? $"🔴 ATENÇÃO: o disco {diskAtRisk.Name} apresenta risco — abra a aba Saúde dos discos e faça backup!"
            : worst >= 90
            ? $"🔴 ATENÇÃO: temperatura em {HardwareMonitor.TempText(worst)} — verifique a refrigeração!"
            : worst >= 80
                ? $"🟠 Temperatura alta: {HardwareMonitor.TempText(worst)}"
                : "🟢 Tudo normal — clique num cartão para ver os detalhes";
        Color statusColor = diskAtRisk != null || worst >= 90 ? Red : worst >= 80 ? Orange : TextMuted;
        if (_status.Text != statusText) _status.Text = statusText;
        if (_status.ForeColor != statusColor) _status.ForeColor = statusColor;

        try
        {
            var tip = $"PC Vital — CPU {s.CpuLoad:0}% {s.CpuTemp:0}°C • GPU {s.GpuLoad:0}% {s.GpuTemp:0}°C • RAM {s.RamPercent:0}%";
            _tray.Text = tip.Length > 63 ? tip[..63] : tip;
        }
        catch { }

        if (_settings.AlertsEnabled && worst >= _settings.AlertTempC &&
            DateTime.Now - _lastAlert > TimeSpan.FromMinutes(5))
        {
            _lastAlert = DateTime.Now;
            if (_settings.AlertSound) System.Media.SystemSounds.Exclamation.Play();
            _tray.ShowBalloonTip(6000, "🔴 PC Vital — temperatura crítica",
                $"Um componente chegou a {HardwareMonitor.TempText(worst)}. Verifique ventoinhas e pasta térmica.", ToolTipIcon.Warning);
        }
    }

    private static Color TempColor(double? v, double warn, double danger)
        => !v.HasValue ? TextMuted : v >= danger ? Red : v >= warn ? Orange : Green;

    private static string TempVerdict(double t) => t switch
    {
        < 55 => "🟢 Frio e tranquilo",
        < 75 => "🟢 Temperatura normal",
        < 85 => "🟠 Quente — normal em jogo pesado",
        < 95 => "🔴 Muito quente — fique de olho",
        _ => "🔴 CRÍTICO — risco de desligar!"
    };

    private static (string, string, double?) MainDisk()
    {
        try
        {
            var drive = DriveInfo.GetDrives().FirstOrDefault(d => d.IsReady && d.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase))
                        ?? DriveInfo.GetDrives().FirstOrDefault(d => d.IsReady);
            if (drive == null) return ("—", "Nenhum disco", null);
            double total = drive.TotalSize / 1073741824.0;
            double free = drive.AvailableFreeSpace / 1073741824.0;
            double usedPct = total > 0 ? (total - free) / total * 100 : 0;
            return ($"{usedPct:0} %", $"{drive.Name} {total - free:0} de {total:0} GB  •  {free:0} GB livres", usedPct);
        }
        catch { return ("—", "", null); }
    }

    private void UpdateSensors(Snapshot s)
    {
        string filter = _sensorSearch.Text.Trim();
        var rows = string.IsNullOrEmpty(filter)
            ? s.Sensors
            : s.Sensors.Where(r => (r.Hardware + " " + r.Sensor + " " + r.Type)
                .Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

        _sensors.BeginUpdate();
        try
        {
            var seen = new HashSet<string>();
            foreach (var r in rows)
            {
                seen.Add(r.Key);
                if (!_sensorItems.TryGetValue(r.Key, out var item))
                {
                    string typeIcon = r.Type switch
                    {
                        "Temperatura" => "🌡️", "Uso" => "📊", "Clock" => "⏩",
                        "Ventoinha" => "🌀", "Energia" => "⚡", "Voltagem" => "🔌",
                        "Dados" => "💾", "Taxa" => "🌐", "Nível" => "🔋", _ => "•"
                    };
                    item = new ListViewItem(new[] { r.Hardware, r.Sensor, $"{typeIcon} {r.Type}", r.Current, r.Min, r.Max });
                    _sensorItems[r.Key] = item;
                    _sensors.Items.Add(item);
                }
                else
                {
                    item.SubItems[3].Text = r.Current;
                    item.SubItems[4].Text = r.Min;
                    item.SubItems[5].Text = r.Max;
                }
                item.ForeColor = r.Type == "Temperatura" && double.TryParse(
                    r.Current.Replace(" °C", "").Replace(",", "."), System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var t)
                    ? TempColor(t, 75, 90) : TextMain;
            }
            foreach (var key in _sensorItems.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                _sensors.Items.Remove(_sensorItems[key]);
                _sensorItems.Remove(key);
            }
        }
        finally { _sensors.EndUpdate(); }
    }

    private int ProcIconIndex(ProcessRow p)
    {
        if (_procIconIndex.TryGetValue(p.Name, out var idx)) return idx;
        string path = IconPathFor(p);
        if (string.IsNullOrEmpty(path)) return -1;
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(path);
            if (icon == null) return -1;
            _procIcons.Images.Add(icon.ToBitmap());
            idx = _procIcons.Images.Count - 1;
            _procIconIndex[p.Name] = idx;
            return idx;
        }
        catch { return -1; }
    }

    private void UpdateProcesses(Snapshot s)
    {
        if (s.Processes.Count == 0) return;
        var rows = s.Processes.Take(30).ToList();
        var existing = new Dictionary<int, ListViewItem>();
        foreach (ListViewItem item in _processes.Items)
            existing[((ProcessRow)item.Tag!).Pid] = item;
        var newItems = new List<ListViewItem>();
        foreach (var p in rows)
        {
            string ram = p.RamMb >= 1024 ? $"{p.RamMb / 1024:0.00} GB" : $"{p.RamMb:0} MB";
            if (existing.TryGetValue(p.Pid, out var item))
            {
                item.Tag = p;
                item.SubItems[1].Text = $"{p.CpuPercent:0.0} %";
                item.SubItems[2].Text = ram;
                item.SubItems[3].Text = p.Threads.ToString();
                if (item.ImageIndex < 0) item.ImageIndex = ProcIconIndex(p);
            }
            else
            {
                item = new ListViewItem(new[]
                {
                    p.Name, $"{p.CpuPercent:0.0} %", ram, p.Threads.ToString()
                }) { Tag = p, ImageIndex = ProcIconIndex(p) };
            }
            newItems.Add(item);
        }
        bool sameOrder = _processes.Items.Count == newItems.Count &&
            _processes.Items.Cast<ListViewItem>().SequenceEqual(newItems);
        _processes.BeginUpdate();
        try
        {
            if (!sameOrder)
            {
                _processes.Items.Clear();
                _processes.Items.AddRange(newItems.ToArray());
            }
            _processes.Invalidate();
        }
        finally { _processes.EndUpdate(); }
    }

    // ---------------- utilidades de tela ----------------
    private static void DoubleBuffer(Control c)
        => typeof(Control).GetProperty("DoubleBuffered",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(c, true);

    private static void FitColumns(ListView lv, int[] proportions)
    {
        if (lv.Columns.Count == 0 || lv.ClientSize.Width < 100) return;
        int available = lv.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2;
        int total = proportions.Sum();
        int used = 0;
        for (int i = 0; i < lv.Columns.Count && i < proportions.Length; i++)
        {
            int w = i == lv.Columns.Count - 1
                ? Math.Max(60, available - used)
                : Math.Max(60, available * proportions[i] / total);
            lv.Columns[i].Width = w;
            used += w;
        }
    }

    private static Panel MakeLegendPanel()
    {
        var legend = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = PanelBg };
        (string label, Color color)[] items =
        {
            ("Uso baixo", Color.FromArgb(63, 185, 80)),
            ("Uso médio", Color.FromArgb(240, 200, 60)),
            ("Uso alto", Color.FromArgb(240, 136, 62)),
            ("Uso muito alto", Color.FromArgb(248, 81, 73))
        };
        legend.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int x = 16, segW = 150;
            using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                       new Rectangle(x, 8, segW * items.Length, 10),
                       items[0].color, items[^1].color,
                       System.Drawing.Drawing2D.LinearGradientMode.Horizontal))
            {
                brush.InterpolationColors = new System.Drawing.Drawing2D.ColorBlend(items.Length)
                {
                    Colors = items.Select(i => i.color).ToArray(),
                    Positions = new[] { 0f, 0.38f, 0.68f, 1f }
                };
                g.FillRectangle(brush, x, 8, segW * items.Length, 10);
            }
            for (int i = 0; i < items.Length; i++)
            {
                int sx = x + i * segW;
                using var dot = new SolidBrush(items[i].color);
                g.FillEllipse(dot, sx, 26, 12, 12);
                TextRenderer.DrawText(g, items[i].label, new Font("Segoe UI", 9.5f),
                    new Point(sx + 17, 24), TextMain);
            }
        };
        return legend;
    }

    private void UpdateGraphCards(Snapshot s)
    {
        if (_graphCards.Count < 5) return;
        var last = _history.TakeLast(180).ToList();
        _graphCards[0].Set(last.Select(h => h.cpu).ToList(), s.CpuLoad);
        _graphCards[1].Set(last.Select(h => h.gpu).ToList(), s.GpuLoad);
        _graphCards[2].Set(last.Select(h => h.ram).ToList(), s.RamPercent);
        double Conv(double c) => _settings.Fahrenheit ? c * 9 / 5 + 32 : c;
        _graphCards[3].SetUnit(_settings.Fahrenheit ? "°F" : "°C");
        _graphCards[4].SetUnit(_settings.Fahrenheit ? "°F" : "°C");
        _graphCards[3].Set(last.Select(h => Conv(h.cpuT)).ToList(),
            s.CpuTemp.HasValue ? Conv(s.CpuTemp.Value) : null);
        _graphCards[4].Set(last.Select(h => Conv(h.gpuT)).ToList(),
            s.GpuTemp.HasValue ? Conv(s.GpuTemp.Value) : null);
    }

    private void UpdateSystemUptime()
    {
        if (_systemCards.Count == 0) return;
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        _systemCards[^1].UpdateContent(
            $"{(int)up.TotalDays} dia(s) e {up.Hours}h {up.Minutes:00}min",
            new() { $"Ligou em {DateTime.Now - up:dd/MM/yyyy 'às' HH:mm}",
                    up.TotalDays >= 7 ? "Dica: reiniciar de vez em quando deixa o PC mais leve." : "Tudo certo por aqui." },
            null);
    }

    private sealed class GraphCard : Panel
    {
        private readonly Color _accent;
        private string _unit;
        public void SetUnit(string unit) => _unit = unit;
        private readonly Label _value = new();
        private readonly Label _status = new();
        private List<double> _values = new();

        public GraphCard(string icon, string title, Color accent, string unit)
        {
            _accent = accent;
            _unit = unit;
            Size = new Size(372, 232);
            BackColor = Bg;
            Margin = new Padding(7);
            DoubleBuffered = true;
            var iconLabel = new Label
            {
                Text = icon, Font = new Font("Segoe UI Emoji", 17f), AutoSize = false,
                Location = new Point(14, 12), Size = new Size(46, 46),
                TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.Transparent
            };
            var titleLabel = new Label
            {
                Text = title, ForeColor = TextMuted,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold), AutoSize = false,
                Location = new Point(68, 14), Size = new Size(290, 26), BackColor = Color.Transparent
            };
            _value.Font = new Font("Segoe UI", 24f, FontStyle.Bold);
            _value.ForeColor = TextMain;
            _value.AutoSize = false;
            _value.Location = new Point(68, 40);
            _value.Size = new Size(170, 42);
            _value.Text = "—";
            _value.BackColor = Color.Transparent;
            _status.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            _status.AutoSize = false;
            _status.Location = new Point(238, 52);
            _status.Size = new Size(122, 28);
            _status.TextAlign = ContentAlignment.MiddleRight;
            _status.BackColor = Color.Transparent;
            Controls.AddRange(new Control[] { iconLabel, titleLabel, _value, _status });
        }

        public void Set(List<double> values, double? current)
        {
            _values = values;
            if (current.HasValue)
            {
                _value.Text = $"{current:0} {_unit}";
                double v = current.Value;
                (_status.Text, _status.ForeColor) = _unit == "°C"
                    ? v < 60 ? ("🟢 Frio", Green) : v < 80 ? ("🟢 Normal", Green)
                      : v < 90 ? ("🟠 Quente", Orange) : ("🔴 Muito quente", Red)
                    : v < 50 ? ("🟢 Tranquilo", Green) : v < 80 ? ("🟡 Trabalhando", Yellow)
                      : v < 95 ? ("🟠 Pesado", Orange) : ("🔴 No limite", Red);
            }
            else
            {
                _value.Text = "—";
                _status.Text = "sem leitura";
                _status.ForeColor = TextMuted;
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var path = RoundedPath(rect, 16))
            {
                using var fill = new System.Drawing.Drawing2D.LinearGradientBrush(
                    rect, CardFill, PanelBg,
                    System.Drawing.Drawing2D.LinearGradientMode.Vertical);
                g.FillPath(fill, path);
                using var pen = new Pen(Color.FromArgb(110, _accent), 1.5f);
                g.DrawPath(pen, path);
            }
            using (var circle = new SolidBrush(Color.FromArgb(45, _accent)))
                g.FillEllipse(circle, 14, 12, 46, 46);

            var chart = new Rectangle(18, 96, Width - 36, Height - 122);
            using var grid = new Pen(Border);
            foreach (int pct in new[] { 0, 50, 100 })
            {
                int y = chart.Bottom - chart.Height * pct / 100;
                g.DrawLine(grid, chart.Left, y, chart.Right, y);
                TextRenderer.DrawText(g, pct.ToString(), new Font("Segoe UI", 8f),
                    new Point(chart.Right - 26, y - 16), TextMuted);
            }
            var pts = new List<PointF>();
            for (int i = 0; i < _values.Count; i++)
            {
                if (double.IsNaN(_values[i])) continue;
                float x = chart.Left + chart.Width * i / (float)Math.Max(1, _values.Count - 1);
                float y = chart.Bottom - chart.Height * (float)Math.Clamp(_values[i], 0, 100) / 100f;
                pts.Add(new PointF(x, y));
            }
            if (pts.Count >= 2)
            {
                var area = new List<PointF>(pts)
                {
                    new(pts[^1].X, chart.Bottom), new(pts[0].X, chart.Bottom)
                };
                using var areaBrush = new SolidBrush(Color.FromArgb(55, _accent));
                g.FillPolygon(areaBrush, area.ToArray());
                using var line = new Pen(_accent, 2.2f);
                g.DrawLines(line, pts.ToArray());
            }
            TextRenderer.DrawText(g, "últimos minutos", new Font("Segoe UI", 8.5f),
                new Point(18, Height - 22), TextMuted);
            base.OnPaint(e);
        }

        private static System.Drawing.Drawing2D.GraphicsPath RoundedPath(Rectangle r, int radius)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    // ---------------- telas em cartões (linguagem simples) ----------------
    private string _healthSignature = "";

    private void FillHealthCards(Snapshot s)
    {
        if (s.Disks.Count == 0)
        {
            if (_healthCards.Count == 0)
            {
                var card = new InfoCard("💽", "Nenhum disco detectado",
                    "Não deu para ler a saúde",
                    new() { "Isso pode acontecer com alguns discos externos USB ou controladoras RAID,",
                            "que não mostram as informações de saúde para o Windows." },
                    Yellow, null, null, 460, 220);
                _healthCards["none"] = card;
                _diskHealthPanel.Controls.Add(card);
            }
            return;
        }
        var seen = new HashSet<string>();
        foreach (var d in s.Disks)
        {
            seen.Add(d.Name);
            var color = d.PlainStatus switch
            {
                "Saúde crítica" => Red,
                "Atenção" => Orange,
                _ => Green
            };
            string icon = d.PlainStatus switch
            {
                "Saúde crítica" => "🚨",
                "Atenção" => "⚠️",
                _ => "💚"
            };
            double? liveTemp = s.StorageTemps
                .Where(kv => d.Name.Contains(kv.Key.Split(' ')[0], StringComparison.OrdinalIgnoreCase) ||
                             kv.Key.Contains(d.Name.Split(' ')[0], StringComparison.OrdinalIgnoreCase))
                .Select(kv => (double?)kv.Value).FirstOrDefault() ?? d.Temperature;
            var lines = new List<string>();
            var meta = new List<string>();
            if (!string.IsNullOrEmpty(d.Type)) meta.Add(d.Type);
            if (d.SizeGb.HasValue) meta.Add($"{d.SizeGb:0} GB");
            if (liveTemp.HasValue) meta.Add($"🌡️ {liveTemp:0} °C");
            if (d.PowerOnHours.HasValue) meta.Add($"⏱️ {d.PowerOnHours} horas de uso");
            lines.Add(string.Join("   •   ", meta));
            lines.Add(d.PlainExplanation);
            if (d.HealthPercent.HasValue)
                lines.Add($"Vida útil restante: {d.HealthPercent:0}%");
            if (d.BadSectors > 0)
                lines.Add($"Pedacinhos defeituosos: {d.BadSectors}");
            var tech = d.Details.Where(x => !x.StartsWith("Rotação") || d.Type == "HD").Take(6).ToList();
            if (tech.Count > 0)
            {
                lines.Add("");
                lines.Add("Detalhes técnicos:");
                lines.AddRange(tech.Select(t => "• " + t));
            }
            if (_healthCards.TryGetValue(d.Name, out var existing))
            {
                existing.UpdateContent(d.PlainStatus, lines, d.HealthPercent);
            }
            else
            {
                var card = new InfoCard(icon, d.Name, d.PlainStatus,
                    lines, color, d.PlainStatus, d.HealthPercent, 470, 330);
                _healthCards[d.Name] = card;
                _diskHealthPanel.Controls.Add(card);
            }
        }
        foreach (var key in _healthCards.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _diskHealthPanel.Controls.Remove(_healthCards[key]);
            _healthCards.Remove(key);
        }
    }

    private void FillSystemCards(List<SystemCard> cards)
    {
        _systemPanel.Controls.Clear();
        _systemCards = new List<InfoCard>();
        var accents = new[] { Cyan, Purple, Pink, Green, Orange, Yellow };
        for (int i = 0; i < cards.Count; i++)
        {
            var c = cards[i];
            var card = new InfoCard(c.Icon, c.Title, c.Headline,
                c.Lines.Where(l => l.Length > 0).ToList(),
                accents[i % accents.Length], null, null, 360, 200);
            _systemCards.Add(card);
            _systemPanel.Controls.Add(card);
        }
    }

    private void FillDisksNetCards(Snapshot s)
    {
        var seen = new HashSet<string>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                string key = "drive:" + d.Name;
                seen.Add(key);
                double total = d.TotalSize / 1073741824.0, free = d.AvailableFreeSpace / 1073741824.0;
                double pct = total > 0 ? (total - free) / total * 100 : 0;
                string verdict = pct >= 93 ? "Quase cheio!" : pct >= 80 ? "Ficando cheio" : "Espaço de sobra";
                var lines = new List<string>
                    { $"{total - free:0} de {total:0} GB usados ({pct:0}%)", verdict,
                      "👆 Clique para ver o que ocupa espaço" };
                if (_diskNetCards.TryGetValue(key, out var existing))
                    existing.UpdateContent($"{free:0} GB livres", lines, pct);
                else
                {
                    var card = new InfoCard("💽", $"Disco {d.Name} {d.VolumeLabel}".Trim(),
                        $"{free:0} GB livres", lines,
                        pct >= 93 ? Red : pct >= 80 ? Orange : Green, verdict, pct, 360, 200);
                    string letter = d.Name.TrimEnd('\\');
                    string volLabel = d.VolumeLabel;
                    card.Cursor = Cursors.Hand;
                    void OpenSpace(object? _, EventArgs __) =>
                        new DiskSpaceForm(letter, volLabel).Show(this);
                    card.Click += OpenSpace;
                    foreach (Control child in card.Controls) child.Click += OpenSpace;
                    _diskNetCards[key] = card;
                    _disksNetPanel.Controls.Add(card);
                }
            }
            catch { }
        }
        foreach (var a in s.NetAdapters)
        {
            string key = "net:" + a.Name;
            seen.Add(key);
            var lines = new List<string>
            {
                $"⬆ Enviando: {HardwareMonitor.FormatRate(a.UpBps)}",
                $"Baixado: {a.ReceivedMb:0} MB  •  Enviado: {a.SentMb:0} MB",
                a.Description
            };
            if (_diskNetCards.TryGetValue(key, out var existing))
                existing.UpdateContent($"⬇ {HardwareMonitor.FormatRate(a.DownBps)}", lines, null);
            else
            {
                var card = new InfoCard("🌐", a.Name,
                    $"⬇ {HardwareMonitor.FormatRate(a.DownBps)}", lines,
                    Cyan, null, null, 360, 200);
                _diskNetCards[key] = card;
                _disksNetPanel.Controls.Add(card);
            }
        }
        foreach (var key in _diskNetCards.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _disksNetPanel.Controls.Remove(_diskNetCards[key]);
            _diskNetCards.Remove(key);
        }
    }

    private sealed class InfoCard : Panel
    {
        private readonly Color _accent;
        private readonly string? _status;
        private double? _percent;
        private readonly Label _headlineLabel = new();
        private readonly Label _body = new();

        public void UpdateContent(string headline, List<string> lines, double? percent)
        {
            if (_headlineLabel.Text != headline) _headlineLabel.Text = headline;
            string body = string.Join("\n", lines);
            if (_body.Text != body) _body.Text = body;
            _percent = percent;
            Invalidate();
        }

        public InfoCard(string icon, string title, string headline, List<string> lines,
            Color accent, string? status, double? percent, int width, int height)
        {
            _accent = accent;
            _status = status;
            _percent = percent;
            Size = new Size(width, height);
            BackColor = Bg;
            Margin = new Padding(7);
            DoubleBuffered = true;

            var iconLabel = new Label
            {
                Text = icon,
                Font = new Font("Segoe UI Emoji", 19f),
                AutoSize = false,
                Location = new Point(16, 14),
                Size = new Size(50, 50),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent
            };
            var titleLabel = new Label
            {
                Text = title,
                ForeColor = TextMuted,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                AutoSize = false,
                Location = new Point(76, 16),
                Size = new Size(width - 92, 26),
                BackColor = Color.Transparent
            };
            var headlineLabel = _headlineLabel;
            headlineLabel.Text = headline;
            headlineLabel.ForeColor = accent;
            headlineLabel.Font = new Font("Segoe UI", 19f, FontStyle.Bold);
            headlineLabel.AutoSize = false;
            headlineLabel.Location = new Point(76, 42);
            headlineLabel.Size = new Size(width - 92, 38);
            headlineLabel.BackColor = Color.Transparent;
            var body = _body;
            body.Text = string.Join("\n", lines);
            body.ForeColor = TextMain;
            body.Font = new Font("Segoe UI", 10f);
            body.AutoSize = false;
            body.Location = new Point(18, 92);
            body.Size = new Size(width - 36, height - 92 - (_percent.HasValue ? 26 : 12));
            body.BackColor = Color.Transparent;
            Controls.AddRange(new Control[] { iconLabel, titleLabel, headlineLabel, body });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Width - 3, Height - 3);
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = 32;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(
                       rect, CardFill, PanelBg,
                       System.Drawing.Drawing2D.LinearGradientMode.Vertical))
                g.FillPath(fill, path);
            using (var pen = new Pen(Color.FromArgb(110, _accent), 1.5f))
                g.DrawPath(pen, path);
            using (var circle = new SolidBrush(Color.FromArgb(45, _accent)))
                g.FillEllipse(circle, 16, 14, 50, 50);
            using (var ring = new Pen(Color.FromArgb(120, _accent), 1.5f))
                g.DrawEllipse(ring, 16, 14, 50, 50);
            if (_percent.HasValue)
            {
                var barRect = new Rectangle(18, Height - 22, Width - 36, 10);
                using var bgBar = new SolidBrush(Border);
                g.FillRectangle(bgBar, barRect);
                using var fgBar = new SolidBrush(_accent);
                g.FillRectangle(fgBar, barRect.X, barRect.Y,
                    (int)(barRect.Width * Math.Clamp(_percent.Value, 0, 100) / 100), barRect.Height);
            }
            base.OnPaint(e);
        }
    }

    // ---------------- Meu PC: cartões vivos + copiar resumo ----------------
    private readonly Dictionary<string, InfoCard> _systemDynamicCards = new();

    private InfoCard DynamicSystemCard(string key, string icon, string title,
        string headline, List<string> lines, Color accent, double? percent = null)
    {
        if (_systemDynamicCards.TryGetValue(key, out var card))
        {
            card.UpdateContent(headline, lines, percent);
            return card;
        }
        card = new InfoCard(icon, title, headline, lines, accent, null, percent, 360, 200);
        _systemDynamicCards[key] = card;
        _systemPanel.Controls.Add(card);
        return card;
    }

    private void UpdateSystemDynamic(Snapshot s)
    {
        // resumo geral com avisos
        var warnings = new List<string>();
        foreach (var d in s.Disks.Where(d => d.AtRisk))
            warnings.Add($"🚨 O disco {d.Name} está em risco — faça backup!");
        foreach (var d in s.Disks.Where(d => d.Warning && !d.AtRisk))
            warnings.Add($"⚠️ O disco {d.Name} merece atenção.");
        double worstTemp = Math.Max(s.CpuTemp ?? 0, s.GpuTemp ?? 0);
        if (worstTemp >= 85) warnings.Add($"🌡️ Temperatura alta: {HardwareMonitor.TempText(worstTemp)}.");
        if (s.RamPercent >= 90) warnings.Add($"🧠 Memória quase cheia: {s.RamPercent:0}%.");
        var (diskText, diskDetail, diskPct) = MainDisk();
        if (diskPct >= 93) warnings.Add($"💽 Disco principal quase cheio: {diskText} usado.");
        DynamicSystemCard("summary", warnings.Count > 0 ? "⚠️" : "🏆", "Resumo geral",
            warnings.Count > 0 ? $"{warnings.Count} aviso(s)" : "PC saudável",
            warnings.Count > 0 ? warnings : new() { "Nenhum problema detectado. Tudo funcionando bem! 🎉" },
            warnings.Count > 0 ? Orange : Green);

        // discos com saúde e espaço
        foreach (var d in s.Disks)
        {
            var lines = new List<string>
            {
                $"{d.Type}  •  {(d.SizeGb.HasValue ? $"{d.SizeGb:0} GB" : "")}",
                d.PlainExplanation
            };
            if (d.PowerOnHours.HasValue) lines.Add($"🕰️ {d.PowerOnHours} horas de uso");
            DynamicSystemCard("disk:" + d.Name, "💽", d.Name, d.PlainStatus, lines,
                d.AtRisk ? Red : d.Warning ? Orange : Green, d.HealthPercent);
        }

        // internet
        var adapter = s.NetAdapters.FirstOrDefault();
        if (adapter != null)
        {
            string ip = "";
            try
            {
                var ni = NetworkInterface.GetAllNetworkInterfaces()
                    .FirstOrDefault(n => n.Name == adapter.Name);
                ip = ni?.GetIPProperties().UnicastAddresses
                    .Select(a => a.Address.ToString()).FirstOrDefault(a => a.Contains('.')) ?? "";
            }
            catch { }
            DynamicSystemCard("net", "🌐", "Internet",
                $"⬇ {HardwareMonitor.FormatRate(s.NetDownBps)}",
                new() { $"Conexão: {adapter.Name} ({adapter.LinkMbps:0} Mbps)",
                        $"⬆ Enviando: {HardwareMonitor.FormatRate(s.NetUpBps)}",
                        ip.Length > 0 ? $"Seu IP na rede: {ip}" : "" },
                Cyan);
        }
    }

    private void CopyPcSummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine("🩺 Resumo do meu PC (PC Vital)");
        sb.AppendLine(HardwareMonitor.SystemInfo());
        if (_last != null)
        {
            sb.AppendLine("== SAÚDE DOS DISCOS ==");
            sb.AppendLine(DiskHealthReader.FormatReport(_last.Disks));
        }
        try
        {
            Clipboard.SetText(sb.ToString());
            MessageBox.Show("Resumo copiado! 📋\nÉ só colar onde quiser (WhatsApp, e-mail, anúncio…).",
                "PC Vital", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch { }
    }

    // ---------------- aba Histórico de eventos ----------------
    private Panel BuildHistoryPage()
    {
        var page = new Panel { BackColor = Bg };
        var list = MakeList("Quando", "O que aconteceu", "Por quê / o que significa");
        list.Dock = DockStyle.Fill;
        list.OwnerDraw = true;
        list.DrawColumnHeader += (_, e) =>
        {
            using var bg = new SolidBrush(Border);
            e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "",
                new Font("Segoe UI", 10f, FontStyle.Bold), Rectangle.Inflate(e.Bounds, -8, 0),
                TextMain, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
        list.DrawItem += (_, e) => e.DrawDefault = false;
        list.DrawSubItem += (_, e) =>
        {
            var ev = (PcEvent)e.Item.Tag!;
            using var bg = new SolidBrush(PanelBg);
            e.Graphics.FillRectangle(bg, e.Bounds);
            if (e.ColumnIndex == 1)
            {
                using var sev = new SolidBrush(ev.Severity switch
                {
                    3 => Color.FromArgb(90, Red),
                    2 => Color.FromArgb(90, Orange),
                    _ => Color.FromArgb(90, Yellow)
                });
                e.Graphics.FillRectangle(sev, e.Bounds);
            }
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? "", list.Font,
                Rectangle.Inflate(e.Bounds, -8, 0), TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using var grid = new Pen(Color.FromArgb(70, Border));
            e.Graphics.DrawLine(grid, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(grid, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
        };
        DoubleBuffer(list);
        list.Resize += (_, _) => FitColumns(list, new[] { 170, 420, 700 });

        var bar = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Bg, Padding = new Padding(14, 8, 14, 6) };
        var note = new Label
        {
            Text = "Travamentos, fechamentos e erros registrados pelo Windows nos últimos 30 dias, traduzidos pra você.",
            ForeColor = TextMuted, AutoSize = true, Location = new Point(14, 16),
            BackColor = Color.Transparent
        };
        var refresh = MakeButton("🔄 Atualizar");
        refresh.Dock = DockStyle.Right;
        bar.Controls.Add(refresh);
        bar.Controls.Add(note);

        void Load()
        {
            refresh.Enabled = false;
            refresh.Text = "🔎 Lendo…";
            _ = Task.Run(() =>
            {
                var events = EventHistory.Load();
                try
                {
                    BeginInvoke(() =>
                    {
                        list.BeginUpdate();
                        list.Items.Clear();
                        if (events.Count == 0)
                        {
                            var item = new ListViewItem("—")
                            {
                                Tag = new PcEvent(DateTime.Now, "✅", "", "", 0)
                            };
                            item.SubItems.Add("✅ Nenhum problema registrado");
                            item.SubItems.Add("Seu PC não travou nem fechou programa com erro nos últimos 30 dias. 🎉");
                            list.Items.Add(item);
                        }
                        foreach (var ev in events)
                        {
                            var item = new ListViewItem(ev.Time.ToString("dd/MM HH:mm")) { Tag = ev };
                            item.SubItems.Add($"{ev.Icon} {ev.Title}");
                            item.SubItems.Add(ev.Detail);
                            list.Items.Add(item);
                        }
                        list.EndUpdate();
                        refresh.Enabled = true;
                        refresh.Text = "🔄 Atualizar";
                    });
                }
                catch { }
            });
        }
        refresh.Click += (_, _) => Load();
        page.Controls.Add(list);
        page.Controls.Add(bar);
        Load();
        return page;
    }

    // ---------------- aba Configurações (estilo lista com interruptores) ----------------
    private sealed class ToggleSwitch : Control
    {
        private bool _on;
        public bool On
        {
            get => _on;
            set { _on = value; Invalidate(); }
        }
        public event Action<bool>? Toggled;

        public ToggleSwitch(bool on)
        {
            _on = on;
            Size = new Size(54, 30);
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            Click += (_, _) =>
            {
                On = !On;
                Toggled?.Invoke(On);
            };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Width - 2, Height - 2);
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = Height - 2;
            path.AddArc(rect.X, rect.Y, d, d, 90, 180);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 180);
            path.CloseFigure();
            using (var fill = new SolidBrush(On ? Purple : Border))
                g.FillPath(fill, path);
            int knob = Height - 8;
            int x = On ? Width - knob - 5 : 5;
            using var knobBrush = new SolidBrush(Color.White);
            g.FillEllipse(knobBrush, x, 4, knob, knob);
        }
    }

    private Panel BuildSettingsPage()
    {
        var page = new Panel { BackColor = Bg };
        var flow = MakeFlow();
        string pendingTheme = _settings.Theme;
        string pendingAccent = _settings.Accent;
        var saveBar = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = PanelBg, Padding = new Padding(14, 10, 14, 8) };
        var saveNote = new Label
        {
            Text = "As opções de liga/desliga valem na hora. Tema e cor: escolha e clique em Salvar. 💾",
            ForeColor = TextMuted, AutoSize = true, Location = new Point(14, 18),
            BackColor = Color.Transparent, Font = new Font("Segoe UI", 10.5f)
        };
        var saveBtn = MakeButton("💾 Salvar");
        saveBtn.Dock = DockStyle.Right;
        saveBtn.Width = 150;
        saveBtn.BackColor = Purple;
        saveBtn.ForeColor = Color.White;
        saveBtn.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
        saveBtn.Click += (_, _) =>
        {
            bool appearanceChanged = pendingTheme != _settings.Theme || pendingAccent != _settings.Accent;
            _settings.Theme = pendingTheme;
            _settings.Accent = pendingAccent;
            _settings.Save();
            if (appearanceChanged) ApplyAppearanceLive();
            MessageBox.Show("Configurações salvas e aplicadas! ✅", "PC Vital",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        saveBar.Controls.Add(saveBtn);
        saveBar.Controls.Add(saveNote);
        page.Controls.Add(flow);
        page.Controls.Add(saveBar);
        var rows = new List<Control>();
        int lastFlowWidth = 0;
        flow.Resize += (_, _) =>
        {
            if (Math.Abs(flow.ClientSize.Width - lastFlowWidth) < 4) return;
            lastFlowWidth = flow.ClientSize.Width;
            var pos = flow.AutoScrollPosition;
            int w = Math.Max(700, flow.ClientSize.Width - 44);
            flow.SuspendLayout();
            foreach (var row in rows) row.Width = w;
            flow.ResumeLayout();
            flow.AutoScrollPosition = new Point(-pos.X, -pos.Y);
        };

        void SectionHeader(string text)
        {
            var label = new Label
            {
                Text = text,
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                ForeColor = TextMain,
                AutoSize = false,
                Width = 1140,
                Height = 38,
                Margin = new Padding(6, 14, 6, 2)
            };
            rows.Add(label);
            flow.Controls.Add(label);
        }

        Panel Row(string title, string description)
        {
            var row = new Panel
            {
                Width = 1140,
                Height = 86,
                Margin = new Padding(6, 0, 6, 0),
                BackColor = Bg
            };
            row.Paint += (_, e) =>
            {
                using var pen = new Pen(Border);
                e.Graphics.DrawLine(pen, 0, row.Height - 1, row.Width, row.Height - 1);
            };
            var titleLabel = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
                ForeColor = TextMain,
                AutoSize = false,
                Location = new Point(4, 12),
                Size = new Size(760, 26)
            };
            var descLabel = new Label
            {
                Text = description,
                Font = new Font("Segoe UI", 10f),
                ForeColor = TextMuted,
                AutoSize = false,
                Location = new Point(4, 40),
                Size = new Size(760, 42)
            };
            row.Controls.Add(titleLabel);
            row.Controls.Add(descLabel);
            rows.Add(row);
            flow.Controls.Add(row);
            return row;
        }

        void ToggleRow(string title, string description, bool value, Action<bool> onChange)
        {
            var row = Row(title, description);
            var toggle = new ToggleSwitch(value) { Location = new Point(row.Width - 66, 26), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            toggle.Toggled += v => { onChange(v); _settings.Save(); };
            row.Controls.Add(toggle);
        }

        void ComboRow(string title, string description, string[] items, string value,
            Action<string> onChange)
        {
            var row = Row(title, description);
            var combo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 150,
                Location = new Point(row.Width - 162, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                BackColor = PanelBg,
                ForeColor = TextMain,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 11f)
            };
            combo.Items.AddRange(items.Cast<object>().ToArray());
            combo.SelectedItem = items.Contains(value) ? value : items[0];
            combo.SelectedIndexChanged += (_, _) =>
            {
                if (combo.SelectedItem is string v) { onChange(v); _settings.Save(); }
            };
            row.Controls.Add(combo);
        }

        void ButtonRow(string title, string description, string buttonText, Action onClick)
        {
            var row = Row(title, description);
            var btn = MakeButton(buttonText);
            btn.Location = new Point(row.Width - btn.Width - 12, 24);
            btn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btn.Click += (_, _) => onClick();
            row.Controls.Add(btn);
        }


        SectionHeader("▶️ Inicialização");
        ToggleRow("🚀 Iniciar junto com o Windows",
            "O PC Vital abre sozinho quando você liga o PC, já monitorando.",
            _settings.StartWithWindows,
            v => { _settings.StartWithWindows = v; SetStartWithWindows(v); });
        ToggleRow("🙈 Iniciar minimizado na bandeja",
            "Abre escondidinho perto do relógio, sem janela na tela.",
            _settings.StartMinimized, v => _settings.StartMinimized = v);
        ToggleRow("📌 Ao fechar, ficar minimizado",
            "Clicar no X só esconde o app na bandeja; ele continua monitorando.",
            _settings.CloseToTray, v => _settings.CloseToTray = v);
        ToggleRow("🪟 Sempre no topo da tela",
            "A janela fica por cima das outras, pra você sempre enxergar.",
            _settings.AlwaysOnTop, v => { _settings.AlwaysOnTop = v; TopMost = v; });

        SectionHeader("🎨 Aparência");
        ComboRow("🌙 Tema do app", "Escuro para usar à noite, claro para o dia.",
            new[] { "Escuro", "Claro" }, _settings.Theme,
            v => pendingTheme = v);
        var colorRow = Row("🖌️ Cor principal do app",
            "A cor de destaque das abas, interruptores e detalhes.");
        int cx = colorRow.Width - 5 * 48 - 12;
        foreach (var (name, color) in new[]
        {
            ("Roxo", Color.FromArgb(168, 85, 247)), ("Rosa", Color.FromArgb(244, 114, 182)),
            ("Ciano", Color.FromArgb(34, 211, 238)), ("Verde", Color.FromArgb(63, 185, 80)),
            ("Laranja", Color.FromArgb(240, 136, 62))
        })
        {
            var swatch = new Button
            {
                Text = _settings.Accent == name ? "✓" : "",
                BackColor = color,
                ForeColor = Color.White,
                Size = new Size(40, 34),
                Location = new Point(cx, 24),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Font = new Font("Segoe UI", 13f, FontStyle.Bold)
            };
            swatch.FlatAppearance.BorderSize = 0;
            string captured = name;
            swatch.Click += (_, _) =>
            {
                pendingAccent = captured;
                foreach (Control c in colorRow.Controls)
                    if (c is Button b && b.Width == 40) b.Text = b == swatch ? "✓" : "";
            };
            colorRow.Controls.Add(swatch);
            cx += 48;
        }

        SectionHeader("⚡ Tempo real e alertas");
        ComboRow("⏱️ Velocidade de atualização",
            "De quanto em quanto tempo os números atualizam.",
            new[] { "0,5 s", "1 s", "2 s", "5 s" },
            _settings.IntervalMs switch { 500 => "0,5 s", 2000 => "2 s", 5000 => "5 s", _ => "1 s" },
            v =>
            {
                _settings.IntervalMs = v switch { "0,5 s" => 500, "2 s" => 2000, "5 s" => 5000, _ => 1000 };
                _timer.Interval = _settings.IntervalMs;
            });
        ToggleRow("🌡️ Temperatura em °F",
            "Mostra as temperaturas em Fahrenheit em vez de Celsius.",
            _settings.Fahrenheit,
            v => { _settings.Fahrenheit = v; HardwareMonitor.Fahrenheit = v; });
        ToggleRow("🔔 Alertas ativados",
            "Aviso na tela quando algum componente esquentar demais.",
            _settings.AlertsEnabled, v => _settings.AlertsEnabled = v);
        ToggleRow("🔊 Som no alerta",
            "Toca um som junto com o aviso de temperatura.",
            _settings.AlertSound, v => _settings.AlertSound = v);
        var tempRow = Row("🌡️ Limite do alerta de temperatura",
            "Arraste para escolher a partir de quantos graus você quer ser avisado.");
        var tempValue = new Label
        {
            Text = $"{_settings.AlertTempC} °C",
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            ForeColor = Orange,
            AutoSize = true,
            Location = new Point(tempRow.Width - 76, 28),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            BackColor = Color.Transparent
        };
        tempRow.Controls.Add(tempValue);
        var tempBar = new TrackBar
        {
            Minimum = 70, Maximum = 100,
            Value = Math.Clamp(_settings.AlertTempC, 70, 100),
            Location = new Point(tempRow.Width - 292, 20),
            Width = 200,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            TickStyle = TickStyle.None,
            BackColor = Bg
        };
        tempBar.ValueChanged += (_, _) =>
        {
            _settings.AlertTempC = tempBar.Value;
            tempValue.Text = $"{tempBar.Value} °C";
            _settings.Save();
        };
        tempRow.Controls.Add(tempBar);

        SectionHeader("🔄 Atualizações");
        ToggleRow("🔄 Avisar quando tiver versão nova",
            $"O app confere sozinho no GitHub ao abrir (e a cada 6 horas) e te avisa. " +
            $"Você está na versão {Updater.CurrentVersionText}.",
            _settings.CheckUpdates, v => _settings.CheckUpdates = v);
        ButtonRow("🔍 Procurar atualização agora",
            "Confere na hora se saiu uma versão nova no GitHub.",
            "🔍 Procurar", () => _ = CheckForUpdatesAsync(manual: true));

        SectionHeader("📄 Relatórios");
        ButtonRow("📄 Relatório completo",
            "Gera um arquivo de texto com tudo sobre o seu PC.",
            "📄 Gerar", ExportReport);
        ButtonRow("📈 Histórico em planilha (CSV)",
            "Exporta as medições desta sessão para abrir no Excel.",
            "📈 Exportar", ExportCsv);
        ButtonRow("📋 Copiar resumo do PC",
            "Copia as peças do PC em texto, pra colar onde quiser.",
            "📋 Copiar", CopyPcSummary);

        SectionHeader("↩️ Restaurar");
        ButtonRow("↩️ Voltar às configurações padrão",
            "Apaga suas escolhas e volta como o app veio de fábrica.",
            "↩️ Restaurar", () =>
            {
                var r = MessageBox.Show("Voltar todas as configurações ao padrão?",
                    "Configurações", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
                SetStartWithWindows(false);
                var fresh = new AppSettings();
                _settings.StartWithWindows = fresh.StartWithWindows;
                _settings.StartMinimized = fresh.StartMinimized;
                _settings.CloseToTray = fresh.CloseToTray;
                _settings.AlwaysOnTop = fresh.AlwaysOnTop;
                _settings.Theme = fresh.Theme;
                _settings.Accent = fresh.Accent;
                _settings.IntervalMs = fresh.IntervalMs;
                _settings.AlertsEnabled = fresh.AlertsEnabled;
                _settings.AlertTempC = fresh.AlertTempC;
                _settings.AlertSound = fresh.AlertSound;
                _settings.Fahrenheit = fresh.Fahrenheit;
                _settings.CheckUpdates = fresh.CheckUpdates;
                _settings.Save();
                TopMost = false;
                _timer.Interval = _settings.IntervalMs;
                HardwareMonitor.Fahrenheit = false;
                ApplyAppearanceLive();
                MessageBox.Show("Configurações restauradas e aplicadas! ✅\nFeche e abra a aba para ver os interruptores no padrão.",
                    "PC Vital", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        return page;
    }

    private static void SetStartWithWindows(bool enable)
    {
        try
        {
            string args = enable
                ? $"/create /tn \"PcVital\" /tr \"\\\"{Application.ExecutablePath}\\\"\" /sc onlogon /rl highest /f"
                : "/delete /tn \"PcVital\" /f";
            using var proc = Process.Start(new ProcessStartInfo("schtasks.exe", args)
            {
                UseShellExecute = false, CreateNoWindow = true
            });
            proc?.WaitForExit(5000);
        }
        catch { }
    }

    // ---------------- driver de temperatura (PawnIO) ----------------
    private static bool SensorDriverInstalled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\PawnIO");
            if (key != null) return true;
        }
        catch { }
        return Directory.Exists(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO"));
    }

    private async Task InstallSensorDriverAsync()
    {
        if (SensorDriverInstalled())
        {
            var restart = MessageBox.Show(
                "O driver de sensores já está instalado, mas a temperatura da CPU ainda não apareceu.\n\n" +
                "Reiniciar o PC Vital agora para ele tentar de novo?",
                "PC Vital", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (restart == DialogResult.Yes) RestartApp();
            return;
        }
        var ok = MessageBox.Show(
            "Para medir a temperatura do processador, o PC Vital precisa do PawnIO, " +
            "um driver oficial, gratuito e de código aberto (o mesmo usado pelo LibreHardwareMonitor).\n\n" +
            "Posso baixar do site oficial e instalar agora? Leva menos de um minuto e só precisa fazer uma vez.",
            "Ativar temperatura da CPU", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ok != DialogResult.Yes) return;

        _driverButton.Enabled = false;
        _driverButton.Text = "⏳ Instalando driver…";
        try
        {
            string setup = Path.Combine(Path.GetTempPath(), "PawnIO_setup.exe");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) })
            {
                var bytes = await http.GetByteArrayAsync(
                    "https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe");
                await File.WriteAllBytesAsync(setup, bytes);
            }
            using var proc = Process.Start(new ProcessStartInfo(setup, "-install -silent")
            {
                UseShellExecute = true
            });
            if (proc != null) await proc.WaitForExitAsync();
            var restart = MessageBox.Show(
                "Driver instalado! 🎉\n\nReiniciar o PC Vital agora para a temperatura da CPU aparecer?",
                "PC Vital", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (restart == DialogResult.Yes) RestartApp();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Não consegui instalar o driver automaticamente (" + ex.Message + ").\n\n" +
                "Você pode baixar manualmente em pawnio.eu e instalar — depois é só reabrir o PC Vital.",
                "PC Vital", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _driverButton.Enabled = true;
            _driverButton.Text = "🌡️ Ativar temperatura da CPU";
        }
    }

    private void ApplyAppearanceLive()
    {
        var old = new Dictionary<Color, Color>();
        Color oldBg = Bg, oldPanel = PanelBg, oldBorder = Border,
              oldText = TextMain, oldMuted = TextMuted, oldAccent = Purple, oldCard = CardFill;
        // volta aos padrões escuros antes de aplicar (troca claro->escuro)
        Bg = Color.FromArgb(24, 30, 40);
        PanelBg = Color.FromArgb(35, 43, 56);
        Border = Color.FromArgb(70, 82, 99);
        TextMain = Color.FromArgb(230, 237, 243);
        TextMuted = Color.FromArgb(172, 182, 196);
        CardFill = Color.FromArgb(45, 54, 68);
        ApplyPalette();
        old[oldBg] = Bg; old[oldPanel] = PanelBg; old[oldBorder] = Border;
        old[oldText] = TextMain; old[oldMuted] = TextMuted;
        old[oldAccent] = Purple; old[oldCard] = CardFill;

        void Recolor(Control c)
        {
            if (c.Tag as string != "fixed-colors")
            {
                if (old.TryGetValue(c.BackColor, out var nb)) c.BackColor = nb;
                if (old.TryGetValue(c.ForeColor, out var nf)) c.ForeColor = nf;
            }
            foreach (Control child in c.Controls) Recolor(child);
            c.Invalidate();
        }
        BackColor = Bg;
        ForeColor = TextMain;
        Recolor(this);
    }

    private void RestartApp()
    {
        // reinicia de verdade: um script espera este processo fechar
        // (liberando a trava de instância única) e reabre o app
        try
        {
            string exe = Application.ExecutablePath.Replace("'", "''");
            string script =
                $"try {{ Wait-Process -Id {Environment.ProcessId} -Timeout 30 }} catch {{}}; " +
                $"Start-Sleep -Milliseconds 400; Start-Process -FilePath '{exe}'";
            Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"{script}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch { }
        _exiting = true;
        Close();
    }

    public void CloseForRebuild()
    {
        _exiting = true;
        Close();
    }

    // ---------------- detalhes dos cartões ----------------
    private readonly Dictionary<string, DetailForm> _openDetails = new();

    private void OpenDetail(string key, string icon, string title, Color accent)
    {
        if (_openDetails.TryGetValue(key, out var existing) && !existing.IsDisposed)
        {
            existing.Activate();
            return;
        }
        string subtitle = key switch
        {
            "ram" => "Programas que mais estão usando memória RAM agora",
            "cpu" => "Programas que mais estão usando o processador agora",
            "gpu" => "Programas que mais estão usando a placa de vídeo agora",
            "vram" => "Programas que mais estão usando a memória da placa de vídeo",
            "net" => "Adaptadores de rede e quanto estão baixando/enviando",
            "disk" => "Discos, espaço usado e sensores de armazenamento",
            "diskhealth" => "Saúde de cada SSD/HD (menor vida útil primeiro)",
            "cputemp" or "gputemp" => "Todas as temperaturas do PC, da maior para a menor",
            "fan" => "Todas as ventoinhas detectadas",
            "power" => "Consumo de energia de cada componente",
            "procs" => "Processos abertos, ordenáveis por CPU ou memória",
            _ => "Detalhes ao vivo — use o filtro e a ordenação"
        };
        var legendKind = key switch
        {
            "diskhealth" => DetailForm.LegendKind.Health,
            "cputemp" or "gputemp" => DetailForm.LegendKind.Temperature,
            "uptime" => DetailForm.LegendKind.None,
            _ => DetailForm.LegendKind.Usage
        };
        var form = new DetailForm(icon, title, subtitle, accent,
            () => BuildDetailTable(key), legendKind);
        _openDetails[key] = form;
        form.FormClosed += (_, _) => _openDetails.Remove(key);
        form.Show(this);
    }

    private static double ParseNum(string text)
    {
        var cleaned = new string(text.Where(c => char.IsDigit(c) || c is '.' or ',' or '-').ToArray())
            .Replace(",", ".");
        return double.TryParse(cleaned, System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private readonly Dictionary<int, string> _iconPaths = new();

    private string IconPathForPid(int pid)
    {
        if (_iconPaths.TryGetValue(pid, out var cached)) return cached;
        string path = "";
        try
        {
            using var proc = Process.GetProcessById(pid);
            path = proc.MainModule?.FileName ?? "";
        }
        catch { }
        _iconPaths[pid] = path;
        return path;
    }

    private string IconPathFor(ProcessRow p)
    {
        if (_iconPaths.TryGetValue(p.Pid, out var cached)) return cached;
        string path = "";
        try
        {
            using var proc = Process.GetProcessById(p.Pid);
            path = proc.MainModule?.FileName ?? "";
        }
        catch { }
        _iconPaths[p.Pid] = path;
        return path;
    }

    private static DetailCell Cell(string text, double sort = 0, double heat = -1, Color? fixedColor = null)
        => new(text, sort, heat, fixedColor);

    private List<DetailTableRow> SensorTableRows(Snapshot s, Func<SensorRow, bool> filter,
        Func<SensorRow, double> heat)
        => s.Sensors.Where(filter).Select(r => new DetailTableRow(new List<DetailCell>
        {
            Cell(r.Sensor),
            Cell(r.Current, ParseNum(r.Current), heat(r)),
            Cell(r.Min, ParseNum(r.Min)),
            Cell(r.Max, ParseNum(r.Max)),
            Cell(r.Hardware)
        }, Key: r.Hardware + "|" + r.Sensor + "|" + r.Type)).ToList();

    private DetailTable BuildDetailTable(string key)
    {
        var s = _last;
        var empty = new DetailTable(new() { ("Item", 300), ("Valor", 160) }, new());
        if (s == null) return empty;
        string RamText(double mb) => mb >= 1024 ? $"{mb / 1024:0.00} GB" : $"{mb:0} MB";
        double maxRam = Math.Max(1, s.Processes.Select(p => p.RamMb).DefaultIfEmpty(1).Max());

        switch (key)
        {
            case "ram":
                return new DetailTable(
                    new() { ("Programa", 320), ("Memória", 150), ("Processador", 150), ("Threads", 110) },
                    s.Processes.Select(p => new DetailTableRow(new List<DetailCell>
                    {
                        Cell(p.Name),
                        Cell(RamText(p.RamMb), p.RamMb, p.RamMb / maxRam),
                        Cell($"{p.CpuPercent:0.0} %", p.CpuPercent, p.CpuPercent / 60),
                        Cell(p.Threads.ToString(), p.Threads)
                    }, IconPathFor(p), p.Name, p.Pid.ToString())).ToList(), 1);
            case "cpu":
            case "procs":
                return new DetailTable(
                    new() { ("Programa", 320), ("Processador", 150), ("Memória", 150), ("Threads", 110) },
                    s.Processes.Select(p => new DetailTableRow(new List<DetailCell>
                    {
                        Cell(p.Name),
                        Cell($"{p.CpuPercent:0.0} %", p.CpuPercent, p.CpuPercent / 60),
                        Cell(RamText(p.RamMb), p.RamMb, p.RamMb / maxRam),
                        Cell(p.Threads.ToString(), p.Threads)
                    }, IconPathFor(p), p.Name, p.Pid.ToString())).ToList(), 1);
            case "gpu":
            {
                var procs = HardwareMonitor.GpuProcesses();
                if (procs.Count > 0)
                    return new DetailTable(
                        new() { ("Programa", 320), ("Placa de vídeo", 170), ("Memória da GPU", 170) },
                        procs.Select(p => new DetailTableRow(new List<DetailCell>
                        {
                            Cell(p.Name),
                            Cell($"{p.GpuPercent:0.0} %", p.GpuPercent, p.GpuPercent / 80),
                            Cell(RamText(p.VramMb), p.VramMb, p.VramMb / 2048)
                        }, IconPathForPid(p.Pid), p.Name, p.Pid.ToString())).ToList(), 1);
                return SensorDetail(s, r => r.Hardware == s.GpuName, r => ParseNum(r.Current) / 100);
            }
            case "vram":
            {
                var procs = HardwareMonitor.GpuProcesses();
                if (procs.Count > 0)
                    return new DetailTable(
                        new() { ("Programa", 320), ("Memória da GPU", 170), ("Placa de vídeo", 170) },
                        procs.Select(p => new DetailTableRow(new List<DetailCell>
                        {
                            Cell(p.Name),
                            Cell(RamText(p.VramMb), p.VramMb, p.VramMb / 2048),
                            Cell($"{p.GpuPercent:0.0} %", p.GpuPercent, p.GpuPercent / 80)
                        }, IconPathForPid(p.Pid), p.Name, p.Pid.ToString())).ToList(), 1);
                return SensorDetail(s, r => r.Hardware == s.GpuName && r.Type == "Dados",
                    r => ParseNum(r.Current) / 4);
            }
            case "net":
                return new DetailTable(
                    new() { ("Adaptador", 280), ("⬇ Baixando", 160), ("⬆ Enviando", 160),
                            ("Total baixado", 150), ("Total enviado", 150), ("Link", 110) },
                    s.NetAdapters.Select(a => new DetailTableRow(new List<DetailCell>
                    {
                        Cell(a.Name),
                        Cell(HardwareMonitor.FormatRate(a.DownBps), a.DownBps, a.DownBps / 10_000_000),
                        Cell(HardwareMonitor.FormatRate(a.UpBps), a.UpBps, a.UpBps / 10_000_000),
                        Cell($"{a.ReceivedMb:0} MB", a.ReceivedMb),
                        Cell($"{a.SentMb:0} MB", a.SentMb),
                        Cell($"{a.LinkMbps:0} Mbps", a.LinkMbps)
                    })).ToList(), 1);
            case "disk":
            {
                var rows = new List<DetailTableRow>();
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!d.IsReady) continue;
                        double total = d.TotalSize / 1073741824.0, free = d.AvailableFreeSpace / 1073741824.0;
                        double pct = total > 0 ? (total - free) / total * 100 : 0;
                        rows.Add(new DetailTableRow(new List<DetailCell>
                        {
                            Cell($"Disco {d.Name} {d.VolumeLabel}".Trim()),
                            Cell($"{pct:0} % usado", pct, pct / 100),
                            Cell($"{total - free:0} GB", total - free),
                            Cell($"{free:0} GB livres", free),
                            Cell($"{total:0} GB", total)
                        }));
                    }
                    catch { }
                }
                return new DetailTable(
                    new() { ("Disco", 280), ("Uso", 150), ("Usado", 140), ("Livre", 150), ("Tamanho total", 150) },
                    rows, 1);
            }
            case "diskhealth":
                return new DetailTable(
                    new() { ("Disco", 320), ("Saúde", 170), ("Vida útil", 140), ("Temperatura", 150), ("Tempo de uso", 170) },
                    s.Disks.Select(d => new DetailTableRow(new List<DetailCell>
                    {
                        Cell(d.Name),
                        Cell(d.PlainStatus, d.AtRisk ? 0 : d.Warning ? 1 : 2, -1,
                            d.AtRisk ? Color.FromArgb(220, 248, 81, 73)
                            : d.Warning ? Color.FromArgb(220, 240, 200, 60)
                            : Color.FromArgb(220, 63, 185, 80)),
                        Cell(d.HealthPercent.HasValue ? $"{d.HealthPercent:0} %" : "—",
                            d.HealthPercent ?? 101, d.HealthPercent.HasValue ? (100 - d.HealthPercent.Value) / 100 : -1),
                        Cell(d.Temperature.HasValue ? $"{d.Temperature:0} °C" : "—",
                            d.Temperature ?? 0, (d.Temperature ?? 0) / 80),
                        Cell(d.PowerOnHours.HasValue ? $"{d.PowerOnHours} horas" : "—",
                            d.PowerOnHours ?? 0)
                    })).ToList(), 2);
            case "cputemp":
            case "gputemp":
                return SensorDetail(s, r => r.Type == "Temperatura", r => ParseNum(r.Current) / 95);
            case "fan":
                return SensorDetail(s, r => r.Type == "Ventoinha", r => ParseNum(r.Current) / 3000);
            case "power":
                return SensorDetail(s, r => r.Type is "Energia" or "Voltagem" or "Corrente",
                    r => r.Type == "Energia" ? ParseNum(r.Current) / 150 : -1);
            case "uptime":
            {
                var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
                return new DetailTable(
                    new() { ("Item", 320), ("Valor", 220), ("Detalhe", 360) },
                    new List<DetailTableRow>
                    {
                        new(new() { Cell("⏱️ Tempo ligado"), Cell($"{(int)up.TotalHours}h {up.Minutes:00}min", up.TotalHours),
                                    Cell($"Ligou em {DateTime.Now - up:dd/MM/yyyy HH:mm}") }),
                        new(new() { Cell("🖥️ Processador"), Cell($"{s.CpuLoad:0} %", s.CpuLoad ?? 0, (s.CpuLoad ?? 0) / 100),
                                    Cell(s.CpuName) }),
                        new(new() { Cell("🎮 Placa de vídeo"), Cell($"{s.GpuLoad:0} %", s.GpuLoad ?? 0, (s.GpuLoad ?? 0) / 100),
                                    Cell(s.GpuName) }),
                        new(new() { Cell("🧠 Memória RAM"), Cell($"{s.RamPercent:0} %", s.RamPercent ?? 0, (s.RamPercent ?? 0) / 100),
                                    Cell($"{s.RamUsedGb:0.0} de {s.RamTotalGb:0.0} GB") }),
                        new(new() { Cell("🧩 Programas abertos"), Cell(Process.GetProcesses().Length.ToString(),
                                    Process.GetProcesses().Length), Cell(Environment.MachineName) })
                    }, 1);
            }
            default:
                return SensorDetail(s, _ => true, _ => -1);
        }
    }

    private DetailTable SensorDetail(Snapshot s, Func<SensorRow, bool> filter, Func<SensorRow, double> heat)
        => new(new() { ("Sensor", 300), ("Agora", 150), ("Mínimo", 140), ("Máximo", 140), ("Onde fica", 300) },
               SensorTableRows(s, filter, heat), 1);


    // ---------------- exportação ----------------
    private void ExportReport()
    {
        if (_last == null) return;
        using var dlg = new SaveFileDialog
        {
            Filter = "Texto (*.txt)|*.txt",
            FileName = $"pc-vital-relatorio-{DateTime.Now:yyyyMMdd-HHmm}.txt"
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        var s = _last;
        var sb = new StringBuilder();
        sb.AppendLine($"PC Vital — Relatório de {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
        sb.AppendLine($"Computador: {Environment.MachineName}");
        sb.AppendLine();
        sb.AppendLine($"CPU: {s.CpuName} — uso {s.CpuLoad:0}%, temperatura {s.CpuTemp:0.0} °C, clock {(s.CpuClockMhz / 1000):0.00} GHz, {s.CpuPowerW:0.0} W");
        sb.AppendLine($"GPU: {s.GpuName} — uso {s.GpuLoad:0}%, temperatura {s.GpuTemp:0.0} °C, VRAM {(s.VramUsedMb / 1024):0.0}/{(s.VramTotalMb / 1024):0.0} GB");
        sb.AppendLine($"RAM: {s.RamUsedGb:0.0} de {s.RamTotalGb:0.0} GB ({s.RamPercent:0}%)");
        sb.AppendLine($"Rede: download {HardwareMonitor.FormatRate(s.NetDownBps)}, upload {HardwareMonitor.FormatRate(s.NetUpBps)}");
        sb.AppendLine();
        sb.AppendLine("== SAÚDE DOS DISCOS ==");
        sb.AppendLine(DiskHealthReader.FormatReport(s.Disks));
        sb.AppendLine("== TODOS OS SENSORES ==");
        foreach (var r in s.Sensors)
            sb.AppendLine($"{r.Hardware} | {r.Sensor} ({r.Type}): {r.Current}  [mín {r.Min} / máx {r.Max}]");
        sb.AppendLine();
        sb.AppendLine(HardwareMonitor.SystemInfo());
        File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
        MessageBox.Show("Relatório salvo em:\n" + dlg.FileName, "PC Vital", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ExportCsv()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"pc-vital-historico-{DateTime.Now:yyyyMMdd-HHmm}.csv"
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        File.WriteAllLines(dlg.FileName, _csv, Encoding.UTF8);
        MessageBox.Show("Histórico salvo em:\n" + dlg.FileName, "PC Vital", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ---------------- cartão ----------------
    private sealed class Card : Panel
    {
        private readonly Label _big = new();
        private readonly Label _detail = new();
        private readonly Panel _barBg = new();
        private readonly Panel _bar = new();
        private Color _accent;
        private readonly Color _baseAccent;
        private bool _alert;
        private bool _hover;

        public void SetAlert(bool alert)
        {
            if (_alert == alert) return;
            _alert = alert;
            _accent = alert ? Red : _baseAccent;
            _big.ForeColor = alert ? Red : TextMain;
            Invalidate();
        }

        public event Action? Clicked;

        public Card(string icon, string title, Color accent)
        {
            _accent = accent;
            _baseAccent = accent;
            Size = new Size(272, 172);
            BackColor = Bg;
            Margin = new Padding(7);
            Cursor = Cursors.Hand;
            DoubleBuffered = true;

            var iconLabel = new Label
            {
                Text = icon,
                Font = new Font("Segoe UI Emoji", 17f),
                AutoSize = false,
                Location = new Point(14, 12),
                Size = new Size(44, 44),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            var titleLabel = new Label
            {
                Text = title,
                ForeColor = accent,
                Font = new Font("Segoe UI", title.Length > 15 ? 10f : 11f, FontStyle.Bold),
                AutoSize = false,
                Location = new Point(62, 14),
                Size = new Size(128, 40),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            _big.Font = new Font("Segoe UI", 26f, FontStyle.Bold);
            _big.ForeColor = TextMain;
            _big.AutoSize = false;
            _big.Location = new Point(16, 56);
            _big.Size = new Size(240, 46);
            _big.Text = "—";
            _big.BackColor = Color.Transparent;
            _big.Cursor = Cursors.Hand;
            _detail.ForeColor = TextMuted;
            _detail.Font = new Font("Segoe UI", 9f);
            _detail.AutoSize = false;
            _detail.Location = new Point(16, 100);
            _detail.Size = new Size(240, 44);
            _detail.BackColor = Color.Transparent;
            _detail.Cursor = Cursors.Hand;
            _barBg.BackColor = Border;
            _barBg.Location = new Point(16, 152);
            _barBg.Size = new Size(240, 7);
            _bar.BackColor = accent;
            _bar.Location = new Point(0, 0);
            _bar.Size = new Size(0, 7);
            _barBg.Controls.Add(_bar);
            Controls.AddRange(new Control[] { iconLabel, titleLabel, _big, _detail, _barBg });

            void Hook(Control c)
            {
                c.Click += (_, _) => Clicked?.Invoke();
                c.MouseEnter += (_, _) => { _hover = true; Invalidate(); };
                c.MouseLeave += (_, _) => { _hover = false; Invalidate(); };
            }
            Hook(this);
            foreach (Control c in Controls) Hook(c);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Width - 3, Height - 3);
            using var path = Rounded(rect, 16);
            using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(
                       rect, CardFill, PanelBg,
                       System.Drawing.Drawing2D.LinearGradientMode.Vertical))
                g.FillPath(fill, path);
            if (_alert)
            {
                using var alertFill = new SolidBrush(Color.FromArgb(45, Red));
                g.FillPath(alertFill, path);
            }
            using (var pen = new Pen(_alert ? Red : _hover ? _accent : Border, _alert || _hover ? 2f : 1f))
                g.DrawPath(pen, path);
            // círculo do ícone
            using (var circle = new SolidBrush(Color.FromArgb(45, _accent)))
                g.FillEllipse(circle, 14, 12, 44, 44);
            using (var ring = new Pen(Color.FromArgb(120, _accent), 1.5f))
                g.DrawEllipse(ring, 14, 12, 44, 44);
            // dica de clique
            TextRenderer.DrawText(g, "detalhes ›", new Font("Segoe UI", 8f),
                new Rectangle(Width - 78, 14, 64, 18),
                _hover ? _accent : TextMuted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            base.OnPaint(e);
        }

        private static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle r, int radius)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public void Set(string big, string detail, double? percent, Color barColor)
        {
            _big.Text = big;
            _detail.Text = detail;
            _bar.BackColor = barColor;
            _bar.Width = percent.HasValue
                ? (int)(_barBg.Width * Math.Clamp(percent.Value, 0, 100) / 100)
                : 0;
        }
    }

}
