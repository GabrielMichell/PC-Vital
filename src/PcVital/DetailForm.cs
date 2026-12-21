namespace PcVital;

/// <summary>Uma célula da tabela de detalhes, com valor para ordenar e intensidade para colorir.</summary>
public sealed record DetailCell(string Text, double SortValue = 0, double Heat = -1, Color? Fixed = null);

public sealed record DetailTableRow(List<DetailCell> Cells, string? IconPath = null, string IconKey = "", string Key = "");

public sealed record DetailTable(List<(string Title, int Width)> Columns, List<DetailTableRow> Rows, int DefaultSortColumn = 1);

/// <summary>
/// Janela de detalhes de um cartão, no estilo do Gerenciador de Tarefas:
/// colunas próprias de cada recurso, ícone de cada programa, células
/// coloridas conforme a intensidade do uso e ordenação clicando no título
/// da coluna. Atualiza ao vivo, com filtro pelo nome.
/// </summary>
public sealed class DetailForm : Form
{
    private static Color Bg = Color.FromArgb(13, 17, 23);
    private static Color PanelBg = Color.FromArgb(22, 27, 34);
    private static Color Border = Color.FromArgb(48, 54, 61);
    private static Color TextMain = Color.FromArgb(230, 237, 243);
    private static Color TextMuted = Color.FromArgb(139, 148, 158);

    public static void ApplyTheme(Color bg, Color panel, Color border, Color text, Color muted)
    {
        Bg = bg; PanelBg = panel; Border = border; TextMain = text; TextMuted = muted;
    }

    public enum LegendKind { Usage, Temperature, Health, None }

    private readonly Func<DetailTable> _provider;
    private readonly ListView _list = new();
    private readonly TextBox _search = new();
    private readonly ImageList _icons = new() { ImageSize = new Size(20, 20), ColorDepth = ColorDepth.Depth32Bit };
    private readonly Dictionary<string, int> _iconIndex = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private DetailTable? _table;
    private int _sortColumn;
    private bool _sortDescending = true;
    private bool _busy;

    public DetailForm(string icon, string title, string subtitle, Color accent,
        Func<DetailTable> provider, LegendKind legendKind = LegendKind.Usage)
    {
        _provider = provider;
        Text = $"PC Vital — {title}";
        Size = new Size(960, 660);
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Bg;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 10f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = PanelBg };
        header.Paint += (_, e) =>
        {
            using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                header.ClientRectangle, Color.FromArgb(40, accent), PanelBg,
                System.Drawing.Drawing2D.LinearGradientMode.Horizontal);
            e.Graphics.FillRectangle(brush, header.ClientRectangle);
            using var stripe = new SolidBrush(accent);
            e.Graphics.FillRectangle(stripe, 0, header.Height - 3, header.Width, 3);
        };
        var titleLabel = new Label
        {
            Text = $"{icon}  {title}",
            Font = new Font("Segoe UI", 17f, FontStyle.Bold),
            ForeColor = TextMain,
            AutoSize = true,
            Location = new Point(16, 10),
            BackColor = Color.Transparent
        };
        var sub = new Label
        {
            Text = subtitle + "  •  clique no título de uma coluna para ordenar",
            ForeColor = TextMuted,
            AutoSize = true,
            Location = new Point(20, 46),
            BackColor = Color.Transparent
        };
        header.Controls.Add(titleLabel);
        header.Controls.Add(sub);

        var bar = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Bg, Padding = new Padding(14, 9, 14, 7) };
        _search.Dock = DockStyle.Fill;
        _search.BackColor = PanelBg;
        _search.ForeColor = TextMain;
        _search.BorderStyle = BorderStyle.FixedSingle;
        _search.PlaceholderText = "🔎 Filtrar… (digite parte do nome)";
        _search.TextChanged += (_, _) => Render();
        bar.Controls.Add(_search);

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.OwnerDraw = true;
        _list.SmallImageList = _icons;
        _list.BackColor = PanelBg;
        _list.ForeColor = TextMain;
        _list.BorderStyle = BorderStyle.None;
        _list.Font = new Font("Segoe UI", 10.5f);
        typeof(ListView).GetProperty("DoubleBuffered",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(_list, true);
        _list.Resize += (_, _) => FitColumns();
        _list.ColumnClick += (_, e) =>
        {
            if (_sortColumn == e.Column) _sortDescending = !_sortDescending;
            else { _sortColumn = e.Column; _sortDescending = e.Column != 0; }
            Render();
        };
        _list.DrawColumnHeader += DrawHeader;
        _list.DrawItem += (_, e) => e.DrawDefault = false;
        _list.DrawSubItem += DrawCell;

        if (legendKind != LegendKind.None)
        {
            var legend = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = PanelBg };
            (string label, Color color)[] items = legendKind switch
            {
                LegendKind.Health => new[]
                {
                    ("Saúde boa", Color.FromArgb(63, 185, 80)),
                    ("Atenção", Color.FromArgb(240, 200, 60)),
                    ("Saúde crítica", Color.FromArgb(248, 81, 73))
                },
                LegendKind.Temperature => new[]
                {
                    ("Frio", Color.FromArgb(63, 185, 80)),
                    ("Normal", Color.FromArgb(240, 200, 60)),
                    ("Quente", Color.FromArgb(240, 136, 62)),
                    ("Muito quente", Color.FromArgb(248, 81, 73))
                },
                _ => new[]
                {
                    ("Uso baixo", Color.FromArgb(63, 185, 80)),
                    ("Uso médio", Color.FromArgb(240, 200, 60)),
                    ("Uso alto", Color.FromArgb(240, 136, 62)),
                    ("Uso muito alto", Color.FromArgb(248, 81, 73))
                }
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
                        Positions = items.Select((_, i) => items.Length == 1 ? 0f : i / (float)(items.Length - 1)).ToArray()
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
            Controls.Add(legend);
        }

        Controls.Add(_list);
        Controls.Add(bar);
        Controls.Add(header);

        _timer.Tick += async (_, _) => await RefreshAsync();
        Shown += async (_, _) => { _timer.Start(); await RefreshAsync(); };
        FormClosed += (_, _) => _timer.Stop();
    }

    private void DrawHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        using var bg = new SolidBrush(Border);
        e.Graphics.FillRectangle(bg, e.Bounds);
        string text = e.Header?.Text ?? "";
        if (e.ColumnIndex == _sortColumn) text += _sortDescending ? "  ▼" : "  ▲";
        TextRenderer.DrawText(e.Graphics, text, new Font("Segoe UI", 10f, FontStyle.Bold),
            Rectangle.Inflate(e.Bounds, -8, 0), TextMain,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        using var pen = new Pen(Border);
        e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
    }

    internal static Color HeatColor(double heat)
    {
        // verde (baixo) -> amarelo (médio) -> laranja (alto) -> vermelho (muito alto)
        heat = Math.Clamp(heat, 0, 1);
        (double pos, Color c)[] stops =
        {
            (0, Color.FromArgb(63, 185, 80)),
            (0.38, Color.FromArgb(240, 200, 60)),
            (0.68, Color.FromArgb(240, 136, 62)),
            (1, Color.FromArgb(248, 81, 73))
        };
        for (int i = 1; i < stops.Length; i++)
        {
            if (heat > stops[i].pos) continue;
            double t = (heat - stops[i - 1].pos) / (stops[i].pos - stops[i - 1].pos);
            var a = stops[i - 1].c; var b = stops[i].c;
            return Color.FromArgb((int)(90 + 150 * heat),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }
        return Color.FromArgb(240, 248, 81, 73);
    }

    private void DrawCell(object? sender, DrawListViewSubItemEventArgs e)
    {
        var row = (DetailTableRow)e.Item.Tag!;
        var cell = row.Cells[e.ColumnIndex];
        using var bg = new SolidBrush(e.Item.Selected ? Color.FromArgb(55, 65, 81) : PanelBg);
        e.Graphics.FillRectangle(bg, e.Bounds);
        if (!e.Item.Selected && (cell.Fixed.HasValue || cell.Heat >= 0))
        {
            using var heat = new SolidBrush(cell.Fixed ?? HeatColor(cell.Heat));
            e.Graphics.FillRectangle(heat, e.Bounds);
        }
        var bounds = Rectangle.Inflate(e.Bounds, -8, 0);
        if (e.ColumnIndex == 0 && e.Item.ImageIndex >= 0)
        {
            _icons.Draw(e.Graphics, e.Bounds.X + 6, e.Bounds.Y + (e.Bounds.Height - 20) / 2, e.Item.ImageIndex);
            bounds = new Rectangle(bounds.X + 28, bounds.Y, bounds.Width - 28, bounds.Height);
        }
        bool dark = (cell.Heat > 0.3 || cell.Fixed.HasValue) && !e.Item.Selected;
        TextRenderer.DrawText(e.Graphics, cell.Text, _list.Font, bounds,
            dark ? Color.FromArgb(40, 26, 0) : TextMain,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        using var grid = new Pen(Color.FromArgb(70, Border));
        e.Graphics.DrawLine(grid, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        e.Graphics.DrawLine(grid, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
    }

    private void FitColumns()
    {
        if (_table == null || _list.Columns.Count == 0 || _list.ClientSize.Width < 100) return;
        int available = _list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2;
        int total = _table.Columns.Sum(c => c.Width);
        if (total <= 0) return;
        int used = 0;
        for (int i = 0; i < _list.Columns.Count; i++)
        {
            int w = i == _list.Columns.Count - 1
                ? Math.Max(60, available - used)
                : Math.Max(60, available * _table.Columns[i].Width / total);
            _list.Columns[i].Width = w;
            used += w;
        }
    }

    private int IconFor(DetailTableRow row)
    {
        if (string.IsNullOrEmpty(row.IconPath)) return -1;
        string key = row.IconKey.Length > 0 ? row.IconKey : row.IconPath;
        if (_iconIndex.TryGetValue(key, out var idx)) return idx;
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(row.IconPath);
            if (icon == null) return -1;
            _icons.Images.Add(icon.ToBitmap());
            idx = _icons.Images.Count - 1;
            _iconIndex[key] = idx;
            return idx;
        }
        catch { return -1; }
    }

    private async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var table = await Task.Run(_provider);
            if (IsDisposed) return;
            bool first = _table == null;
            _table = table;
            if (first)
            {
                _sortColumn = Math.Clamp(table.DefaultSortColumn, 0, table.Columns.Count - 1);
                _sortDescending = _sortColumn != 0;
                foreach (var (title, width) in table.Columns)
                    _list.Columns.Add(title, width);
                FitColumns();
            }
            Render();
        }
        catch { }
        finally { _busy = false; }
    }

    private void Render()
    {
        if (_table == null) return;
        string filter = _search.Text.Trim();
        var rows = _table.Rows.Where(r => filter.Length == 0 ||
            string.Join(" ", r.Cells.Select(c => c.Text))
                .Contains(filter, StringComparison.OrdinalIgnoreCase));
        rows = _sortColumn == 0
            ? (_sortDescending
                ? rows.OrderByDescending(r => r.Cells[0].Text)
                : rows.OrderBy(r => r.Cells[0].Text))
            : (_sortDescending
                ? rows.OrderByDescending(r => r.Cells[_sortColumn].SortValue)
                : rows.OrderBy(r => r.Cells[_sortColumn].SortValue));
        var list = rows.ToList();

        string RowKey(DetailTableRow r) => r.Key.Length > 0 ? r.Key : r.Cells[0].Text;
        var existing = new Dictionary<string, Queue<ListViewItem>>();
        foreach (ListViewItem item in _list.Items)
        {
            string k = RowKey((DetailTableRow)item.Tag!);
            if (!existing.TryGetValue(k, out var q)) existing[k] = q = new Queue<ListViewItem>();
            q.Enqueue(item);
        }
        var newItems = new List<ListViewItem>();
        foreach (var r in list)
        {
            ListViewItem item;
            if (existing.TryGetValue(RowKey(r), out var q) && q.Count > 0)
            {
                item = q.Dequeue();
                item.Tag = r;
                for (int i = 0; i < r.Cells.Count && i < item.SubItems.Count; i++)
                    if (item.SubItems[i].Text != r.Cells[i].Text)
                        item.SubItems[i].Text = r.Cells[i].Text;
                item.ImageIndex = IconFor(r);
            }
            else
            {
                item = new ListViewItem(r.Cells.Select(c => c.Text).ToArray())
                {
                    Tag = r,
                    ImageIndex = IconFor(r)
                };
            }
            newItems.Add(item);
        }
        bool sameOrder = _list.Items.Count == newItems.Count &&
            _list.Items.Cast<ListViewItem>().SequenceEqual(newItems);
        _list.BeginUpdate();
        try
        {
            if (!sameOrder)
            {
                _list.Items.Clear();
                _list.Items.AddRange(newItems.ToArray());
            }
            _list.Invalidate();
        }
        finally { _list.EndUpdate(); }
    }
}
