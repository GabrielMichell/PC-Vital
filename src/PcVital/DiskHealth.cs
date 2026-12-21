using System.Management;
using System.Text;

namespace PcVital;

public sealed class DiskHealthInfo
{
    public string Name = "Disco";
    public string Type = "";
    public string Bus = "";
    public string Serial = "";
    public string Firmware = "";
    public double? SizeGb;
    public string HealthStatus = "Desconhecido"; // Saudável / Atenção / Com problema
    public double? HealthPercent;               // 100 = novo
    public double? WearPercent;                 // desgaste usado (SSD/NVMe)
    public double? Temperature;
    public double? TemperatureMax;
    public ulong? PowerOnHours;
    public ulong? ReadErrors;
    public ulong? WriteErrors;
    public bool? PredictFailure;
    public long BadSectors;                     // realocados + pendentes + incorrigíveis
    public List<string> Details = new();

    /// <summary>Estado em linguagem simples, para leigos.</summary>
    public string PlainStatus => AtRisk ? "Saúde crítica" : Warning ? "Atenção" : "Saúde boa";

    public string PlainExplanation
    {
        get
        {
            if (PredictFailure == true)
                return "Este disco está avisando que vai falhar. Copie seus arquivos importantes para outro lugar o quanto antes e troque o disco.";
            if (HealthStatus == "Com problema")
                return "Este disco está com problema. Faça uma cópia dos arquivos importantes e considere trocar o disco.";
            if (BadSectors > 0)
                return $"Este disco tem {BadSectors} pedacinhos defeituosos. Faça uma cópia dos arquivos importantes e fique de olho: se esse número aumentar, troque o disco.";
            if (HealthPercent.HasValue && HealthPercent < 20)
                return "A vida útil deste disco está quase no fim. Planeje a troca e mantenha uma cópia dos arquivos.";
            if (HealthPercent.HasValue && HealthPercent < 50)
                return "Este disco já está bem gasto, mas ainda funciona. Mantenha uma cópia dos arquivos importantes.";
            if (HealthStatus == "Atenção")
                return "O Windows está de olho neste disco. Faça uma cópia dos arquivos importantes por segurança.";
            return HealthPercent.HasValue
                ? $"Este disco está saudável, com {HealthPercent:0}% da vida útil restante."
                : "Este disco está saudável, sem nenhum sinal de problema.";
        }
    }

    public bool AtRisk => PredictFailure == true || HealthStatus == "Com problema" || BadSectors > 0;
    public bool Warning => HealthStatus == "Atenção" || (HealthPercent.HasValue && HealthPercent < 50);

    public string Verdict
    {
        get
        {
            if (PredictFailure == true)
                return "🔴 RISCO DE FALHA — o próprio disco prevê que vai falhar. Faça backup AGORA e troque o disco.";
            if (HealthStatus == "Com problema")
                return "🔴 COM PROBLEMA — faça backup dos arquivos importantes e considere trocar o disco.";
            if (BadSectors > 0)
                return $"🟠 ATENÇÃO — {BadSectors} setor(es) defeituoso(s) detectado(s). Faça backup e acompanhe: se aumentar, troque o disco.";
            if (HealthPercent.HasValue && HealthPercent < 20)
                return "🟠 Vida útil quase no fim — planeje a troca e mantenha backup em dia.";
            if (HealthPercent.HasValue && HealthPercent < 50)
                return "🟡 Desgaste considerável, mas ainda utilizável. Mantenha backup.";
            if (HealthStatus == "Atenção")
                return "🟠 O Windows marcou este disco com atenção. Faça backup e acompanhe.";
            return "🟢 Saudável — nenhum sinal de problema.";
        }
    }
}

/// <summary>
/// Lê a saúde de SSD/HD/NVMe usando as informações oficiais do Windows
/// (MSFT_PhysicalDisk + contadores de confiabilidade) e os atributos
/// S.M.A.R.T. clássicos (root\wmi), quando o disco os expõe.
/// </summary>
public static class DiskHealthReader
{
    private static List<DiskHealthInfo> _cache = new();
    private static DateTime _cacheTime = DateTime.MinValue;
    private static readonly object Lock = new();

    public static List<DiskHealthInfo> ReadCached()
    {
        lock (Lock)
        {
            if (DateTime.Now - _cacheTime < TimeSpan.FromSeconds(10) && _cache.Count > 0)
                return _cache;
            try { _cache = Read(); }
            catch { /* mantém o cache anterior */ }
            _cacheTime = DateTime.Now;
            return _cache;
        }
    }

    private static object? Get(ManagementBaseObject obj, string prop)
    {
        try { return obj[prop]; } catch { return null; }
    }

    private static string Str(ManagementBaseObject obj, string prop)
        => Get(obj, prop)?.ToString()?.Trim() ?? "";

    private static double? Num(ManagementBaseObject obj, string prop)
    {
        var v = Get(obj, prop);
        if (v == null) return null;
        try { return Convert.ToDouble(v); } catch { return null; }
    }

    private static ulong? ULong(ManagementBaseObject obj, string prop)
    {
        var v = Get(obj, prop);
        if (v == null) return null;
        try { return Convert.ToUInt64(v); } catch { return null; }
    }

    public static List<DiskHealthInfo> Read()
    {
        var disks = new List<DiskHealthInfo>();
        var byDeviceId = new Dictionary<string, DiskHealthInfo>();

        // ---- discos físicos + status de saúde do Windows ----
        try
        {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk"));
            foreach (ManagementObject d in searcher.Get())
            {
                var info = new DiskHealthInfo
                {
                    Name = Str(d, "FriendlyName"),
                    Serial = Str(d, "SerialNumber"),
                    Firmware = Str(d, "FirmwareVersion"),
                    SizeGb = Num(d, "Size") / 1073741824.0,
                    Type = (int)(Num(d, "MediaType") ?? 0) switch
                    {
                        3 => "HD",
                        4 => "SSD",
                        5 => "SCM",
                        _ => "Disco"
                    },
                    Bus = (int)(Num(d, "BusType") ?? 0) switch
                    {
                        7 => "USB",
                        10 => "SAS",
                        11 => "SATA",
                        12 => "SD",
                        13 => "MMC",
                        17 => "NVMe",
                        3 => "ATA",
                        1 => "SCSI",
                        _ => ""
                    },
                    HealthStatus = (int)(Num(d, "HealthStatus") ?? -1) switch
                    {
                        0 => "Saudável",
                        1 => "Atenção",
                        2 => "Com problema",
                        _ => "Desconhecido"
                    }
                };
                if (info.Bus == "NVMe" && info.Type == "Disco") info.Type = "SSD NVMe";
                else if (info.Bus == "NVMe") info.Type += " NVMe";
                var spindle = Num(d, "SpindleSpeed");
                if (spindle is > 0 and < 30000) info.Details.Add($"Rotação: {spindle:0} RPM");
                disks.Add(info);
                var id = Str(d, "DeviceId");
                if (!string.IsNullOrEmpty(id)) byDeviceId[id] = info;
            }

            // ---- contadores de confiabilidade: desgaste, temperatura, horas, erros ----
            using var counters = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT * FROM MSFT_StorageReliabilityCounter"));
            foreach (ManagementObject c in counters.Get())
            {
                var id = Str(c, "DeviceId");
                DiskHealthInfo? info = null;
                if (!string.IsNullOrEmpty(id)) byDeviceId.TryGetValue(id, out info);
                info ??= disks.Count == 1 ? disks[0] : null;
                if (info == null) continue;

                info.WearPercent = Num(c, "Wear");
                if (info.WearPercent.HasValue)
                    info.HealthPercent = Math.Clamp(100 - info.WearPercent.Value, 0, 100);
                info.Temperature = Num(c, "Temperature");
                info.TemperatureMax = Num(c, "TemperatureMax");
                info.PowerOnHours = ULong(c, "PowerOnHours");
                info.ReadErrors = ULong(c, "ReadErrorsTotal");
                info.WriteErrors = ULong(c, "WriteErrorsTotal");
                var readCorr = ULong(c, "ReadErrorsCorrected");
                var writeCorr = ULong(c, "WriteErrorsCorrected");
                if (readCorr is > 0) info.Details.Add($"Erros de leitura corrigidos: {readCorr}");
                if (writeCorr is > 0) info.Details.Add($"Erros de escrita corrigidos: {writeCorr}");
                var starts = ULong(c, "StartStopCycleCount");
                if (starts.HasValue) info.Details.Add($"Ciclos de ligar/desligar: {starts}");
            }
        }
        catch { /* segue para o S.M.A.R.T. */ }

        // ---- S.M.A.R.T. clássico (SATA) ----
        try { ReadSmart(disks); } catch { }

        return disks;
    }

    private static readonly Dictionary<int, string> SmartNames = new()
    {
        [1] = "Taxa de erros de leitura",
        [5] = "Setores realocados (defeituosos)",
        [9] = "Horas ligado",
        [12] = "Ciclos de energia (ligou/desligou)",
        [177] = "Desgaste das células (wear leveling)",
        [179] = "Blocos reservados usados",
        [181] = "Falhas de programa NAND",
        [182] = "Falhas de apagamento NAND",
        [187] = "Erros incorrigíveis reportados",
        [188] = "Timeouts de comando",
        [190] = "Temperatura do fluxo de ar",
        [194] = "Temperatura",
        [196] = "Eventos de realocação",
        [197] = "Setores pendentes (suspeitos)",
        [198] = "Setores incorrigíveis offline",
        [199] = "Erros de CRC (cabo/conexão)",
        [231] = "Vida útil restante do SSD",
        [233] = "Desgaste de mídia (media wearout)",
        [241] = "Total gravado (LBAs)",
        [242] = "Total lido (LBAs)"
    };

    private static void ReadSmart(List<DiskHealthInfo> disks)
    {
        var scope = new ManagementScope(@"\\.\root\wmi");
        scope.Connect();

        var predict = new Dictionary<string, bool>();
        try
        {
            using var s = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus"));
            foreach (ManagementObject o in s.Get())
                predict[Str(o, "InstanceName")] = Get(o, "PredictFailure") is true;
        }
        catch { }

        using var searcher = new ManagementObjectSearcher(scope,
            new ObjectQuery("SELECT InstanceName, VendorSpecific FROM MSStorageDriver_FailurePredictData"));
        foreach (ManagementObject o in searcher.Get())
        {
            string instance = Str(o, "InstanceName");
            if (Get(o, "VendorSpecific") is not byte[] data || data.Length < 362) continue;

            // tenta casar com um disco já conhecido pelo serial
            var info = disks.FirstOrDefault(d =>
                !string.IsNullOrWhiteSpace(d.Serial) &&
                instance.Replace(" ", "").Contains(d.Serial.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
            if (info == null)
            {
                // casa pelo modelo: "Disk&Ven_TOSHIBA&Prod_HDWD110" x "TOSHIBA HDWD110"
                string prod = Token(instance, "Prod_");
                string ven = Token(instance, "Ven_");
                info = disks.FirstOrDefault(d =>
                    (prod.Length >= 3 && d.Name.Replace(" ", "").Contains(prod, StringComparison.OrdinalIgnoreCase)) ||
                    (ven.Length >= 3 && prod.Length >= 2 &&
                     d.Name.Contains(ven, StringComparison.OrdinalIgnoreCase) &&
                     d.Name.Contains(prod, StringComparison.OrdinalIgnoreCase)));
            }
            info ??= disks.Count == 1 ? disks[0] : null;
            if (info == null)
            {
                info = new DiskHealthInfo { Name = CleanInstanceName(instance), Type = "Disco" };
                disks.Add(info);
            }

            if (predict.TryGetValue(instance, out var pf)) info.PredictFailure = pf;

            for (int i = 0; i < 30; i++)
            {
                int off = 2 + i * 12;
                int id = data[off];
                if (id == 0) continue;
                int current = data[off + 3];
                long raw = 0;
                for (int b = 5; b >= 0; b--) raw = (raw << 8) | data[off + 5 + b];

                if (SmartNames.TryGetValue(id, out var label))
                {
                    string value = id switch
                    {
                        194 or 190 => $"{raw & 0xFF} °C",
                        241 or 242 => raw * 512.0 / 1099511627776.0 >= 0.01
                            ? $"{raw * 512.0 / 1099511627776.0:0.00} TB" : "",
                        231 or 233 or 177 => $"{current} %",
                        _ => raw.ToString()
                    };
                    if (value.Length > 0)
                        info.Details.Add($"S.M.A.R.T. {id} — {label}: {value}");
                }

                switch (id)
                {
                    case 5: case 197: case 198: case 187:
                        info.BadSectors += raw;
                        break;
                    case 9:
                        info.PowerOnHours ??= (ulong)Math.Max(0, raw);
                        break;
                    case 194:
                        info.Temperature ??= raw & 0xFF;
                        break;
                    case 231: case 233: case 177:
                        if (!info.HealthPercent.HasValue && current is >= 0 and <= 100)
                            info.HealthPercent = current;
                        break;
                }
            }
        }
    }

    private static string Token(string instance, string prefix)
    {
        int i = instance.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return "";
        string rest = instance[(i + prefix.Length)..];
        int end = rest.IndexOfAny(new[] { '&', '\\', '_' });
        return (end >= 0 ? rest[..end] : rest).Trim();
    }

    private static string CleanInstanceName(string instance)
    {
        var parts = instance.Split('\\');
        return parts.Length > 1 ? parts[1].Replace('&', ' ') : instance;
    }

    public static string FormatReport(List<DiskHealthInfo> disks)
    {
        if (disks.Count == 0)
            return "Nenhum disco foi detectado para leitura de saúde.\r\n" +
                   "Isso pode acontecer com alguns discos externos USB ou controladoras RAID,\r\n" +
                   "que não expõem as informações de saúde ao Windows.";
        var sb = new StringBuilder();
        foreach (var d in disks)
        {
            sb.AppendLine($"💽 {d.Name}");
            var meta = new List<string>();
            if (!string.IsNullOrEmpty(d.Type)) meta.Add(d.Type);
            if (!string.IsNullOrEmpty(d.Bus)) meta.Add(d.Bus);
            if (d.SizeGb.HasValue) meta.Add($"{d.SizeGb:0} GB");
            if (!string.IsNullOrEmpty(d.Firmware)) meta.Add($"firmware {d.Firmware}");
            if (!string.IsNullOrEmpty(d.Serial)) meta.Add($"serial {d.Serial}");
            if (meta.Count > 0) sb.AppendLine("   " + string.Join("  •  ", meta));
            sb.AppendLine($"   Saúde: {(d.HealthPercent.HasValue ? $"{d.HealthPercent:0} % de vida útil" : d.HealthStatus)}" +
                          (d.WearPercent.HasValue ? $"  (desgaste usado: {d.WearPercent:0} %)" : ""));
            if (d.Temperature.HasValue)
                sb.AppendLine($"   Temperatura: {d.Temperature:0} °C" +
                              (d.TemperatureMax.HasValue ? $"  (máxima já registrada: {d.TemperatureMax:0} °C)" : ""));
            if (d.PowerOnHours.HasValue)
                sb.AppendLine($"   Tempo de uso: {d.PowerOnHours} horas ligado ({d.PowerOnHours / 24.0:0} dias)");
            if (d.ReadErrors.HasValue || d.WriteErrors.HasValue)
                sb.AppendLine($"   Erros: {d.ReadErrors ?? 0} de leitura, {d.WriteErrors ?? 0} de escrita");
            if (d.BadSectors > 0)
                sb.AppendLine($"   ⚠ Setores defeituosos: {d.BadSectors}");
            foreach (var line in d.Details)
                sb.AppendLine("   " + line);
            sb.AppendLine("   " + d.Verdict);
            sb.AppendLine();
        }
        sb.AppendLine("Atualiza em tempo real. A % de vida útil vem do contador de desgaste");
        sb.AppendLine("do próprio SSD/NVMe; em HDs mecânicos a saúde é avaliada pelos setores");
        sb.AppendLine("defeituosos e pela previsão de falha do S.M.A.R.T.");
        return sb.ToString();
    }
}
