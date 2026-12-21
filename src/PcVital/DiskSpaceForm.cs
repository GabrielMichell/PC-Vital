namespace PcVital;

/// <summary>Mostra o que ocupa espaço num disco: pastas do topo, maiores primeiro.</summary>
public sealed class DiskSpaceForm : Form
{
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        OwnerDraw = true,
        BorderStyle = BorderStyle.None,
        Font = new Font("Segoe UI", 10.5f)
    };
    private readonly Label _status = new()
    {
        Dock = DockStyle.Bottom,
        Height = 30,
        Padding = new Padding(12, 6, 0, 0)
    };
    private readonly Dictionary<string, ListViewItem> _items = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly string _root;
    private readonly long _usedBytes;

    public DiskSpaceForm(string driveLetter, string label)
    {
        _root = driveLetter + "\\";
        try
        {
            var drive = new DriveInfo(driveLetter);
            _usedBytes = drive.TotalSize - drive.AvailableFreeSpace;
        }
        catch { _usedBytes = 0; }

        Text = $"PC Vital — O que ocupa espaço no disco {driveLetter}";
        Size = new Size(900, 640);
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;

        var header = new Panel { Dock = DockStyle.Top, Height = 84 };
        var title = new Label
        {
            Text = $"💽 Disco {driveLetter} {label}",
            Font = new Font("Segoe UI", 19f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(16, 8),
            BackColor = Color.Transparent
        };
        var sub = new Label
        {
            Text = "Pastas que mais ocupam espaço, da maior para a menor • clique duas vezes numa pasta para abrir no Explorer",
            AutoSize = true,
            Location = new Point(20, 50),
            BackColor = Color.Transparent
        };
        header.Controls.Add(title);
        header.Controls.Add(sub);
        Controls.Add(_list);
        Controls.Add(header);
        Controls.Add(_status);
        _status.Text = "🔎 Medindo as pastas… isso pode levar alguns minutos no disco do sistema.";

        _list.Columns.Add("Pasta", 380);
        _list.Columns.Add("Tamanho", 170);
        _list.Columns.Add("Parte do disco usado", 260);
        _list.DrawColumnHeader += (_, e) =>
        {
            using var bg = new SolidBrush(Color.FromArgb(70, 82, 99));
            e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "",
                new Font("Segoe UI", 10f, FontStyle.Bold), Rectangle.Inflate(e.Bounds, -8, 0),
                Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
        _list.DrawItem += (_, e) => e.DrawDefault = false;
        _list.DrawSubItem += (_, e) =>
        {
            double heat = e.Item.Tag is double h && e.ColumnIndex > 0 ? h : -1;
            using var bg = new SolidBrush(Color.FromArgb(35, 43, 56));
            e.Graphics.FillRectangle(bg, e.Bounds);
            if (heat >= 0)
            {
                using var heatBrush = new SolidBrush(DetailForm.HeatColor(heat));
                e.Graphics.FillRectangle(heatBrush, e.Bounds);
            }
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? "", _list.Font,
                Rectangle.Inflate(e.Bounds, -8, 0),
                heat > 0.3 ? Color.FromArgb(40, 26, 0) : Color.FromArgb(230, 237, 243),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using var grid = new Pen(Color.FromArgb(90, 70, 82, 99));
            e.Graphics.DrawLine(grid, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(grid, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
        };
        _list.DoubleClick += (_, _) =>
        {
            if (_list.SelectedItems.Count == 0) return;
            string path = _list.SelectedItems[0].Name;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
                { UseShellExecute = true });
            }
            catch { }
        };
        FormClosed += (_, _) => _cts.Cancel();
        Shown += (_, _) => _ = ScanAsync();
    }

    private async Task ScanAsync()
    {
        var entries = new List<(string path, string name, bool isDir)>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(_root))
                entries.Add((dir, "📁 " + Path.GetFileName(dir), true));
            foreach (var file in Directory.EnumerateFiles(_root))
                entries.Add((file, "📄 " + Path.GetFileName(file), false));
        }
        catch { }

        var sizes = new Dictionary<string, long>();
        var gate = new object();
        int done = 0;
        await Task.Run(() =>
        {
            Parallel.ForEach(entries, new ParallelOptions
            {
                MaxDegreeOfParallelism = 4,
                CancellationToken = _cts.Token
            }, entry =>
            {
                long size = entry.isDir ? DirectorySize(entry.path) : FileSize(entry.path);
                lock (gate) sizes[entry.path] = size;
                int finished = Interlocked.Increment(ref done);
                if (finished % 2 == 0 || finished == entries.Count)
                {
                    try
                    {
                        BeginInvoke(() => ShowSizes(entries, sizes, finished, entries.Count));
                    }
                    catch { }
                }
            });
        }, _cts.Token).ContinueWith(_ => { });
        try
        {
            BeginInvoke(() =>
            {
                ShowSizes(entries, sizes, entries.Count, entries.Count);
                _status.Text = "✅ Medição pronta! As pastas maiores estão no topo.";
            });
        }
        catch { }
    }

    private void ShowSizes(List<(string path, string name, bool isDir)> entries,
        Dictionary<string, long> sizes, int done, int total)
    {
        if (IsDisposed) return;
        var ordered = entries
            .Where(e => sizes.ContainsKey(e.path))
            .OrderByDescending(e => sizes[e.path])
            .ToList();
        _list.BeginUpdate();
        for (int i = 0; i < ordered.Count; i++)
        {
            var e = ordered[i];
            long size = sizes[e.path];
            double part = _usedBytes > 0 ? (double)size / _usedBytes : 0;
            string sizeText = size >= 1L << 30 ? $"{size / (double)(1L << 30):0.0} GB"
                : size >= 1L << 20 ? $"{size / (double)(1L << 20):0} MB"
                : $"{size / 1024.0:0} KB";
            string partText = $"{part * 100:0.0}% do usado";
            if (!_items.TryGetValue(e.path, out var item))
            {
                item = new ListViewItem(e.name) { Name = e.path };
                item.SubItems.Add(sizeText);
                item.SubItems.Add(partText);
                _items[e.path] = item;
                _list.Items.Add(item);
            }
            item.SubItems[1].Text = sizeText;
            item.SubItems[2].Text = partText;
            item.Tag = Math.Min(1, part * 2);
            if (item.Index != i)
            {
                _list.Items.Remove(item);
                _list.Items.Insert(i, item);
            }
        }
        _list.EndUpdate();
        if (done < total)
            _status.Text = $"🔎 Medindo as pastas… {done} de {total} prontas (as grandes demoram mais).";
    }

    private long DirectorySize(string path)
    {
        long total = 0;
        var stack = new Stack<string>();
        stack.Push(path);
        while (stack.Count > 0)
        {
            if (_cts.IsCancellationRequested) return total;
            string current = stack.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                {
                    try { total += new FileInfo(file).Length; } catch { }
                }
                foreach (var dir in Directory.EnumerateDirectories(current))
                {
                    try
                    {
                        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
                            stack.Push(dir);
                    }
                    catch { }
                }
            }
            catch { }
        }
        return total;
    }

    private static long FileSize(string path)
    {
        try { return new FileInfo(path).Length; } catch { return 0; }
    }
}
