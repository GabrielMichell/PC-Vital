namespace PcVital;

internal static class Program
{
    private static MainForm? _current;
    private static bool _swapping;

    [STAThread]
    private static void Main()
    {
        // uma cópia só do app
        using var mutex = new Mutex(true, "PcVital.SingleInstance", out bool isNew);
        if (!isNew)
        {
            MessageBox.Show("O PC Vital já está aberto. 🙂\nProcure o ícone perto do relógio ou na barra de tarefas.",
                "PC Vital", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        _current = new MainForm();
        _current.FormClosed += OnFormClosed;
        Application.Run(_current);
    }

    private static void OnFormClosed(object? sender, FormClosedEventArgs e)
    {
        if (!_swapping) Application.ExitThread();
    }

    /// <summary>Recria a janela no mesmo processo (aplicar tema/cor sem reiniciar o app).</summary>
    public static void RebuildWindow(MainForm old)
    {
        _swapping = true;
        var bounds = old.Bounds;
        var state = old.WindowState;
        var fresh = new MainForm
        {
            Bounds = bounds,
            WindowState = state == FormWindowState.Minimized ? FormWindowState.Normal : state
        };
        fresh.FormClosed += OnFormClosed;
        _current = fresh;
        fresh.Show();
        old.CloseForRebuild();
        _swapping = false;
    }
}
