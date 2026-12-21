using System.Diagnostics.Eventing.Reader;

namespace PcVital;

public sealed record PcEvent(DateTime Time, string Icon, string Title, string Detail, int Severity);

/// <summary>Lê o registro de eventos do Windows e traduz para linguagem simples.</summary>
public static class EventHistory
{
    public static List<PcEvent> Load(int days = 30, int max = 200)
    {
        var events = new List<PcEvent>();
        string since = DateTime.UtcNow.AddDays(-days).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

        Query(events, "System", since, max,
            "*[System[(EventID=41 or EventID=6008 or EventID=1001 or EventID=4101 or " +
            "EventID=7 or EventID=51 or EventID=153 or EventID=55 or EventID=18 or EventID=19)]]",
            DescribeSystem);
        Query(events, "Application", since, max,
            "*[System[(EventID=1000 or EventID=1002 or EventID=1026)]]",
            DescribeApplication);

        return events.OrderByDescending(e => e.Time).Take(max).ToList();
    }

    private static void Query(List<PcEvent> events, string log, string since, int max,
        string xpath, Func<EventRecord, PcEvent?> describe)
    {
        try
        {
            var query = new EventLogQuery(log, PathType.LogName,
                $"*[System[TimeCreated[@SystemTime>='{since}']]] and {xpath}")
            {
                ReverseDirection = true
            };
            using var reader = new EventLogReader(query);
            int count = 0;
            while (reader.ReadEvent() is { } record && count < max)
            {
                using (record)
                {
                    var ev = describe(record);
                    if (ev != null)
                    {
                        events.Add(ev);
                        count++;
                    }
                }
            }
        }
        catch { }
    }

    private static string Prop(EventRecord r, int index)
    {
        try
        {
            return r.Properties.Count > index
                ? r.Properties[index].Value?.ToString() ?? ""
                : "";
        }
        catch { return ""; }
    }

    private static string FirstLine(string text)
        => text.Split('\n', '\r').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";

    private static PcEvent? DescribeSystem(EventRecord r)
    {
        var time = r.TimeCreated ?? DateTime.Now;
        string provider = r.ProviderName ?? "";
        switch (r.Id)
        {
            case 41 when provider.Contains("Kernel-Power"):
                return new PcEvent(time, "🧊", "PC desligou ou travou de repente",
                    "O Windows registrou que o PC perdeu energia ou travou sem desligar direito. " +
                    "Causas comuns: queda de luz, fonte fraca, superaquecimento ou botão segurado.", 3);
            case 6008:
                return new PcEvent(time, "⚠️", "Desligamento inesperado",
                    $"O desligamento anterior foi inesperado ({Prop(r, 0)} {Prop(r, 1)}).", 2);
            case 1001 when provider.Contains("BugCheck"):
                return new PcEvent(time, "🔵", "Tela azul (erro grave do Windows)",
                    FirstLine(SafeMessage(r)), 3);
            case 4101:
                return new PcEvent(time, "🖥️", "Driver de vídeo reiniciou",
                    "A placa de vídeo parou de responder e o Windows recuperou o driver " +
                    "(aquela piscada de tela). Se repetir muito, atualize o driver de vídeo.", 2);
            case 7 or 51 or 153 when provider.Contains("disk", StringComparison.OrdinalIgnoreCase):
                return new PcEvent(time, "💽", "Erro de disco",
                    "O Windows teve problema para ler/gravar num disco. " +
                    "Confira a aba Saúde dos discos e mantenha backup em dia.", 3);
            case 55 when provider.Contains("Ntfs", StringComparison.OrdinalIgnoreCase):
                return new PcEvent(time, "💽", "Erro no sistema de arquivos",
                    "A estrutura de arquivos de um disco está com problema. " +
                    "Vale rodar a verificação de disco do Windows.", 2);
            case 18 or 19 when provider.Contains("WHEA"):
                return new PcEvent(time, "🔥", "Erro de hardware (processador/memória)",
                    "O hardware detectou um erro interno. Causas comuns: superaquecimento, " +
                    "memória com defeito ou overclock instável.", 3);
            default:
                return null;
        }
    }

    private static PcEvent? DescribeApplication(EventRecord r)
    {
        var time = r.TimeCreated ?? DateTime.Now;
        switch (r.Id)
        {
            case 1000:
            {
                string app = Prop(r, 0);
                string module = Prop(r, 3);
                return new PcEvent(time, "🎮", $"{NiceName(app)} fechou sozinho (erro)",
                    $"O programa {app} travou e foi fechado pelo Windows" +
                    (module.Length > 0 ? $", com falha no módulo {module}." : ".") +
                    " Se acontecer sempre no mesmo jogo, atualize driver de vídeo e o próprio jogo.", 2);
            }
            case 1002:
            {
                string app = Prop(r, 0);
                return new PcEvent(time, "⏳", $"{NiceName(app)} parou de responder",
                    $"O programa {app} travou e parou de responder ao Windows.", 1);
            }
            case 1026:
                return new PcEvent(time, "💥", "Um programa fechou com erro grave",
                    FirstLine(SafeMessage(r)), 2);
            default:
                return null;
        }
    }

    private static string NiceName(string app)
        => app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app;

    private static string SafeMessage(EventRecord r)
    {
        try { return r.FormatDescription() ?? ""; }
        catch { return ""; }
    }
}
