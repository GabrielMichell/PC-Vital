using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace PcVital;

public sealed record SensorRow(string Hardware, string Sensor, string Type, string Current, string Min, string Max)
{
    public string Key => Hardware + "|" + Sensor + "|" + Type;
}

public sealed record ProcessRow(string Name, int Pid, double CpuPercent, double RamMb, int Threads);

public sealed record NetAdapterRow(string Name, string Description, double DownBps, double UpBps,
    double ReceivedMb, double SentMb, double LinkMbps);

public sealed record GpuProcessRow(string Name, int Pid, double GpuPercent, double VramMb);

public sealed record SystemCard(string Icon, string Title, string Headline, List<string> Lines);

public sealed class Snapshot
{
    public DateTime Time = DateTime.Now;
    public string CpuName = "Processador";
    public string GpuName = "Placa de vídeo";
    public double? CpuLoad, CpuTemp, CpuClockMhz, CpuPowerW;
    public double? GpuLoad, GpuTemp, GpuClockMhz, GpuPowerW, VramUsedMb, VramTotalMb, GpuFanRpm;
    public double? RamPercent, RamUsedGb, RamTotalGb;
    public double? StorageTemp, StorageUsedPercent;
    public string StorageName = "";
    public double? MaxFanRpm, BatteryPercent, BatteryPowerW;
    public double NetDownBps, NetUpBps;
    public List<DiskHealthInfo> Disks = new();
    public List<NetAdapterRow> NetAdapters = new();
    public Dictionary<string, double> StorageTemps = new();
    public List<string> StorageLifeSensors = new();
    public List<SensorRow> Sensors = new();
    public List<ProcessRow> Processes = new();
}

public sealed class HardwareMonitor : IDisposable
{
    public static bool Fahrenheit;

    public static string TempText(double? celsius)
        => !celsius.HasValue ? "—"
            : Fahrenheit ? $"{celsius.Value * 9 / 5 + 32:0.0} °F" : $"{celsius.Value:0.0} °C";

    private readonly Computer _computer;
    private readonly Dictionary<string, (long recv, long sent, DateTime time)> _netPrev = new();
    private readonly Dictionary<int, (TimeSpan cpu, DateTime time)> _procPrev = new();

    public HardwareMonitor()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsNetworkEnabled = true,
            IsStorageEnabled = true,
            IsBatteryEnabled = true,
            IsPsuEnabled = true
        };
        _computer.Open();
    }

    public void Dispose()
    {
        try { _computer.Close(); } catch { }
    }

    private static IEnumerable<IHardware> All(IHardware hw)
    {
        yield return hw;
        foreach (var sub in hw.SubHardware)
            foreach (var s in All(sub))
                yield return s;
    }

    private static double? Val(ISensor s)
    {
        if (!s.Value.HasValue || float.IsNaN(s.Value.Value)) return null;
        double v = s.Value.Value;
        if (s.SensorType == SensorType.Temperature && (v <= 0 || v > 130)) return null;
        return v;
    }

    private static string FriendlySensor(string name) => name switch
    {
        "CPU Total" => "Uso total do processador",
        "CPU Package" => "Processador (geral)",
        "Core (Tctl/Tdie)" => "Processador (núcleos)",
        "GPU Core" => "Placa de vídeo",
        "GPU Memory Used" => "Memória da placa de vídeo usada",
        "GPU Memory Total" => "Memória total da placa de vídeo",
        "GPU Memory" => "Memória da placa de vídeo",
        "Memory" => "Memória RAM",
        "Memory Used" => "Memória RAM usada",
        "Memory Available" => "Memória RAM livre",
        "Virtual Memory" => "Memória virtual",
        "Used Space" => "Espaço usado",
        "Temperature" => "Temperatura",
        "Download Speed" => "Baixando",
        "Upload Speed" => "Enviando",
        "Data Downloaded" => "Total baixado",
        "Data Uploaded" => "Total enviado",
        _ => name
    };

    private static ISensor? Find(IHardware hw, SensorType type, params string[] names)
    {
        foreach (var n in names)
        {
            var s = hw.Sensors.FirstOrDefault(x => x.SensorType == type &&
                x.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (s != null) return s;
        }
        foreach (var n in names)
        {
            var s = hw.Sensors.FirstOrDefault(x => x.SensorType == type &&
                x.Name.Contains(n, StringComparison.OrdinalIgnoreCase));
            if (s != null) return s;
        }
        return null;
    }

    private static double? MaxOf(IHardware hw, SensorType type)
    {
        var vals = hw.Sensors.Where(s => s.SensorType == type).Select(Val).Where(v => v.HasValue)
            .Select(v => v!.Value).ToList();
        return vals.Count > 0 ? vals.Max() : null;
    }

    public Snapshot Collect(bool includeProcesses)
    {
        var snap = new Snapshot();
        var all = new List<IHardware>();
        foreach (var hw in _computer.Hardware)
        {
            foreach (var h in All(hw))
            {
                try { h.Update(); } catch { }
                all.Add(h);
            }
        }

        foreach (var hw in all)
        {
            foreach (var s in hw.Sensors)
            {
                snap.Sensors.Add(new SensorRow(
                    hw.Name, FriendlySensor(s.Name), TypeName(s.SensorType),
                    Format(s.SensorType, Val(s)),
                    Format(s.SensorType, CleanMinMax(s, s.Min)),
                    Format(s.SensorType, CleanMinMax(s, s.Max))));
            }
        }
        snap.Sensors = snap.Sensors.OrderBy(r => r.Hardware).ThenBy(r => r.Type).ThenBy(r => r.Sensor).ToList();

        var cpu = all.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        if (cpu != null)
        {
            snap.CpuName = cpu.Name;
            snap.CpuLoad = ValOr(Find(cpu, SensorType.Load, "CPU Total", "Total"));
            snap.CpuTemp = ValOr(Find(cpu, SensorType.Temperature, "CPU Package", "Core (Tctl/Tdie)", "Package"))
                           ?? MaxOf(cpu, SensorType.Temperature);
            snap.CpuClockMhz = MaxOf(cpu, SensorType.Clock);
            snap.CpuPowerW = ValOr(Find(cpu, SensorType.Power, "CPU Package", "Package")) ?? MaxOf(cpu, SensorType.Power);
        }

        var gpu = all.FirstOrDefault(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel);
        if (gpu != null)
        {
            snap.GpuName = gpu.Name;
            snap.GpuLoad = ValOr(Find(gpu, SensorType.Load, "GPU Core", "D3D 3D", "GPU"));
            snap.GpuTemp = ValOr(Find(gpu, SensorType.Temperature, "GPU Core", "GPU")) ?? MaxOf(gpu, SensorType.Temperature);
            snap.GpuClockMhz = ValOr(Find(gpu, SensorType.Clock, "GPU Core")) ?? MaxOf(gpu, SensorType.Clock);
            snap.GpuPowerW = ValOr(Find(gpu, SensorType.Power, "GPU Package", "GPU Power", "GPU")) ?? MaxOf(gpu, SensorType.Power);
            snap.VramUsedMb = ValOr(Find(gpu, SensorType.SmallData, "GPU Memory Used", "Memory Used"));
            snap.VramTotalMb = ValOr(Find(gpu, SensorType.SmallData, "GPU Memory Total", "Memory Total"));
            snap.GpuFanRpm = MaxOf(gpu, SensorType.Fan);
        }

        var mem = all.FirstOrDefault(h => h.HardwareType == HardwareType.Memory);
        if (mem != null)
        {
            snap.RamPercent = ValOr(Find(mem, SensorType.Load, "Memory"));
            snap.RamUsedGb = ValOr(Find(mem, SensorType.Data, "Memory Used"));
            var avail = ValOr(Find(mem, SensorType.Data, "Memory Available"));
            if (snap.RamUsedGb.HasValue && avail.HasValue) snap.RamTotalGb = snap.RamUsedGb + avail;
        }
        if (snap.RamTotalGb == null && TryGetMemory(out var usedGb, out var totalGb))
        {
            snap.RamUsedGb = usedGb;
            snap.RamTotalGb = totalGb;
            snap.RamPercent = totalGb > 0 ? usedGb / totalGb * 100 : null;
        }

        var storages = all.Where(h => h.HardwareType == HardwareType.Storage).ToList();
        if (storages.Count > 0)
        {
            var hottest = storages
                .Select(h => (hw: h, temp: MaxOf(h, SensorType.Temperature)))
                .OrderByDescending(x => x.temp ?? -1).First();
            snap.StorageName = hottest.hw.Name;
            snap.StorageTemp = hottest.temp;
            snap.StorageUsedPercent = ValOr(Find(hottest.hw, SensorType.Load, "Used Space"));
            foreach (var h in storages)
            {
                var t = MaxOf(h, SensorType.Temperature);
                if (t.HasValue) snap.StorageTemps[h.Name] = t.Value;
            }
            foreach (var h in storages)
                foreach (var s in h.Sensors.Where(x => x.SensorType == SensorType.Level))
                    snap.StorageLifeSensors.Add($"{h.Name} — {s.Name}: {Format(s.SensorType, Val(s))}");
        }
        snap.Disks = DiskHealthReader.ReadCached();

        snap.MaxFanRpm = all.Select(h => MaxOf(h, SensorType.Fan)).Where(v => v.HasValue)
            .Select(v => v!.Value).DefaultIfEmpty().Max();
        if (snap.MaxFanRpm == 0) snap.MaxFanRpm = null;

        var battery = all.FirstOrDefault(h => h.HardwareType == HardwareType.Battery);
        if (battery != null)
        {
            snap.BatteryPercent = ValOr(Find(battery, SensorType.Level, "Charge Level", "Level")) ?? MaxOf(battery, SensorType.Level);
            snap.BatteryPowerW = MaxOf(battery, SensorType.Power);
        }

        (snap.NetDownBps, snap.NetUpBps, snap.NetAdapters) = NetworkSpeed();

        if (includeProcesses) snap.Processes = TopProcesses();
        return snap;
    }

    private static double? ValOr(ISensor? s) => s == null ? null : Val(s);

    private static double? CleanMinMax(ISensor s, float? v)
    {
        if (!v.HasValue || float.IsNaN(v.Value)) return null;
        if (s.SensorType == SensorType.Temperature && (v.Value <= 0 || v.Value > 130)) return null;
        return v.Value;
    }

    private (double down, double up, List<NetAdapterRow> adapters) NetworkSpeed()
    {
        double down = 0, up = 0;
        var adapters = new List<NetAdapterRow>();
        var now = DateTime.Now;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var stats = ni.GetIPStatistics();
                long recv = stats.BytesReceived, sent = stats.BytesSent;
                double aDown = 0, aUp = 0;
                if (_netPrev.TryGetValue(ni.Id, out var prev))
                {
                    double secs = (now - prev.time).TotalSeconds;
                    if (secs > 0.1)
                    {
                        aDown = Math.Max(0, recv - prev.recv) / secs;
                        aUp = Math.Max(0, sent - prev.sent) / secs;
                        down += aDown;
                        up += aUp;
                    }
                }
                _netPrev[ni.Id] = (recv, sent, now);
                adapters.Add(new NetAdapterRow(ni.Name, ni.Description, aDown, aUp,
                    recv / 1048576.0, sent / 1048576.0, ni.Speed / 1_000_000.0));
            }
        }
        catch { }
        return (down, up, adapters.OrderByDescending(a => a.DownBps + a.UpBps).ToList());
    }

    private List<ProcessRow> TopProcesses()
    {
        var now = DateTime.Now;
        var rows = new List<ProcessRow>();
        int cores = Math.Max(1, Environment.ProcessorCount);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                double cpuPct = 0;
                var total = p.TotalProcessorTime;
                if (_procPrev.TryGetValue(p.Id, out var prev))
                {
                    double secs = (now - prev.time).TotalSeconds;
                    if (secs > 0.1)
                        cpuPct = Math.Clamp((total - prev.cpu).TotalSeconds / secs / cores * 100, 0, 100);
                }
                _procPrev[p.Id] = (total, now);
                rows.Add(new ProcessRow(p.ProcessName, p.Id, cpuPct, p.WorkingSet64 / 1048576.0, p.Threads.Count));
            }
            catch { }
            finally { p.Dispose(); }
        }
        // limpa PIDs mortos do histórico
        var alive = rows.Select(r => r.Pid).ToHashSet();
        foreach (var pid in _procPrev.Keys.Where(k => !alive.Contains(k)).ToList())
            _procPrev.Remove(pid);
        // união dos maiores em CPU e dos maiores em RAM (para os detalhes dos cartões)
        var top = rows.OrderByDescending(r => r.CpuPercent).Take(40)
            .Concat(rows.OrderByDescending(r => r.RamMb).Take(40))
            .GroupBy(r => r.Pid).Select(g => g.First())
            .OrderByDescending(r => r.CpuPercent).ThenByDescending(r => r.RamMb)
            .ToList();
        return top;
    }

    // ---------- uso de GPU por processo (contadores do Windows) ----------
    private static readonly Dictionary<string, PerformanceCounter> _gpuCounters = new();
    private static readonly Dictionary<int, string> _procNames = new();

    public static List<GpuProcessRow> GpuProcesses()
    {
        var usage = new Dictionary<int, double>();
        var vram = new Dictionary<int, double>();
        try
        {
            ReadGpuCategory("GPU Engine", "Utilization Percentage", usage, v => v);
            ReadGpuCategory("GPU Process Memory", "Dedicated Usage", vram, v => v / 1048576.0);
        }
        catch { }
        var rows = new List<GpuProcessRow>();
        foreach (var pid in usage.Keys.Union(vram.Keys))
        {
            double pct = Math.Min(100, usage.GetValueOrDefault(pid));
            double mb = vram.GetValueOrDefault(pid);
            if (pct < 0.1 && mb < 1) continue;
            if (!_procNames.TryGetValue(pid, out var name))
            {
                try { using var p = Process.GetProcessById(pid); name = p.ProcessName; }
                catch { name = "processo"; }
                _procNames[pid] = name;
            }
            rows.Add(new GpuProcessRow(name, pid, pct, mb));
        }
        return rows.OrderByDescending(r => r.GpuPercent).ThenByDescending(r => r.VramMb).Take(40).ToList();
    }

    private static void ReadGpuCategory(string category, string counterName,
        Dictionary<int, double> target, Func<double, double> convert)
    {
        if (!PerformanceCounterCategory.Exists(category)) return;
        var cat = new PerformanceCounterCategory(category);
        foreach (var instance in cat.GetInstanceNames())
        {
            var m = System.Text.RegularExpressions.Regex.Match(instance, @"pid_(\d+)");
            if (!m.Success) continue;
            int pid = int.Parse(m.Groups[1].Value);
            string key = category + "|" + instance;
            try
            {
                if (!_gpuCounters.TryGetValue(key, out var counter))
                {
                    counter = new PerformanceCounter(category, counterName, instance, true);
                    counter.NextValue(); // primeira leitura só prepara o contador
                    _gpuCounters[key] = counter;
                    continue;
                }
                double v = convert(counter.NextValue());
                if (v > 0) target[pid] = target.GetValueOrDefault(pid) + v;
            }
            catch
            {
                if (_gpuCounters.Remove(key, out var dead)) dead.Dispose();
            }
        }
    }

    // ---------- formatação ----------
    public static string TypeName(SensorType t) => t switch
    {
        SensorType.Voltage => "Voltagem",
        SensorType.Current => "Corrente",
        SensorType.Power => "Energia",
        SensorType.Clock => "Clock",
        SensorType.Temperature => "Temperatura",
        SensorType.Load => "Uso",
        SensorType.Frequency => "Frequência",
        SensorType.Fan => "Ventoinha",
        SensorType.Flow => "Fluxo",
        SensorType.Control => "Controle",
        SensorType.Level => "Nível",
        SensorType.Factor => "Fator",
        SensorType.Data => "Dados",
        SensorType.SmallData => "Dados",
        SensorType.Throughput => "Taxa",
        SensorType.TimeSpan => "Tempo",
        SensorType.Energy => "Energia acumulada",
        SensorType.Noise => "Ruído",
        SensorType.Conductivity => "Condutividade",
        SensorType.Humidity => "Umidade",
        _ => t.ToString()
    };

    public static string Format(SensorType t, double? v)
    {
        if (!v.HasValue) return "—";
        double x = v.Value;
        return t switch
        {
            SensorType.Temperature => Fahrenheit ? $"{x * 9 / 5 + 32:0.0} °F" : $"{x:0.0} °C",
            SensorType.Load or SensorType.Level or SensorType.Control or SensorType.Humidity => $"{x:0.0} %",
            SensorType.Clock => x >= 1000 ? $"{x / 1000:0.00} GHz" : $"{x:0} MHz",
            SensorType.Power => $"{x:0.0} W",
            SensorType.Voltage => $"{x:0.000} V",
            SensorType.Current => $"{x:0.00} A",
            SensorType.Fan => $"{x:0} RPM",
            SensorType.Data => $"{x:0.00} GB",
            SensorType.SmallData => x >= 1024 ? $"{x / 1024:0.00} GB" : $"{x:0} MB",
            SensorType.Throughput => FormatRate(x),
            SensorType.Frequency => $"{x:0.0} Hz",
            SensorType.Energy => $"{x:0.0} Wh",
            SensorType.Noise => $"{x:0.0} dBA",
            _ => $"{x:0.##}"
        };
    }

    public static string FormatRate(double bps)
    {
        if (bps >= 1_000_000_000) return $"{bps / 1_000_000_000:0.00} GB/s";
        if (bps >= 1_000_000) return $"{bps / 1_000_000:0.00} MB/s";
        if (bps >= 1000) return $"{bps / 1000:0.0} KB/s";
        return $"{bps:0} B/s";
    }

    public static string Fmt(double? v, string format, string suffix = "")
        => v.HasValue ? v.Value.ToString(format) + suffix : "—";

    // ---------- memória via Windows ----------
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    private static bool TryGetMemory(out double usedGb, out double totalGb)
    {
        usedGb = totalGb = 0;
        var st = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref st)) return false;
        totalGb = st.ullTotalPhys / 1073741824.0;
        usedGb = (st.ullTotalPhys - st.ullAvailPhys) / 1073741824.0;
        return totalGb > 0;
    }

    // ---------- informações do sistema (WMI) ----------
    public static string SystemInfo()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Computador: {Environment.MachineName}");
        sb.AppendLine($"Usuário: {Environment.UserName}");
        sb.AppendLine($"Sistema: {Environment.OSVersion}  ({(Environment.Is64BitOperatingSystem ? "64 bits" : "32 bits")})");
        sb.AppendLine($"Processadores lógicos: {Environment.ProcessorCount}");
        sb.AppendLine($"Tempo ligado: {TimeSpan.FromMilliseconds(Environment.TickCount64):d\\d\\ h\\:mm\\:ss}");
        sb.AppendLine();

        Query(sb, "Sistema operacional", "Win32_OperatingSystem",
            ("Caption", "Nome"), ("Version", "Versão"), ("BuildNumber", "Build"), ("OSArchitecture", "Arquitetura"));
        Query(sb, "Processador", "Win32_Processor",
            ("Name", "Modelo"), ("NumberOfCores", "Núcleos"), ("NumberOfLogicalProcessors", "Threads"),
            ("MaxClockSpeed", "Clock máximo (MHz)"), ("L3CacheSize", "Cache L3 (KB)"), ("SocketDesignation", "Soquete"));
        Query(sb, "Placa-mãe", "Win32_BaseBoard",
            ("Manufacturer", "Fabricante"), ("Product", "Modelo"), ("Version", "Versão"));
        Query(sb, "BIOS", "Win32_BIOS",
            ("Manufacturer", "Fabricante"), ("SMBIOSBIOSVersion", "Versão"), ("ReleaseDate", "Data"));
        Query(sb, "Placa de vídeo", "Win32_VideoController",
            ("Name", "Modelo"), ("DriverVersion", "Driver"), ("CurrentHorizontalResolution", "Largura atual"),
            ("CurrentVerticalResolution", "Altura atual"), ("CurrentRefreshRate", "Taxa de atualização (Hz)"));
        Query(sb, "Memória RAM (pentes)", "Win32_PhysicalMemory",
            ("DeviceLocator", "Slot"), ("Manufacturer", "Fabricante"), ("PartNumber", "Modelo"),
            ("Capacity", "Capacidade (bytes)"), ("Speed", "Velocidade (MHz)"), ("ConfiguredClockSpeed", "Velocidade atual (MHz)"));
        Query(sb, "Discos físicos", "Win32_DiskDrive",
            ("Model", "Modelo"), ("Size", "Tamanho (bytes)"), ("InterfaceType", "Interface"), ("SerialNumber", "Serial"));
        Query(sb, "Rede", "Win32_NetworkAdapterConfiguration",
            ("Description", "Adaptador"), ("MACAddress", "MAC"));
        return sb.ToString();
    }

    private static List<Dictionary<string, string>> QueryRows(string cls, params string[] props)
    {
        var rows = new List<Dictionary<string, string>>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT {string.Join(",", props)} FROM {cls}");
            foreach (ManagementObject obj in searcher.Get())
            {
                var row = new Dictionary<string, string>();
                foreach (var prop in props)
                {
                    try { row[prop] = obj[prop]?.ToString()?.Trim() ?? ""; }
                    catch { row[prop] = ""; }
                }
                rows.Add(row);
            }
        }
        catch { }
        return rows;
    }

    /// <summary>Peças do PC em cartões simples, para leigos.</summary>
    public static List<SystemCard> SystemCards()
    {
        var cards = new List<SystemCard>();
        string G(Dictionary<string, string> r, string k) => r.GetValueOrDefault(k, "");

        var os = QueryRows("Win32_OperatingSystem", "Caption", "BuildNumber", "OSArchitecture").FirstOrDefault();
        if (os != null)
            cards.Add(new SystemCard("🪟", "Windows", G(os, "Caption"),
                new() { $"Versão (build {G(os, "BuildNumber")})  •  {G(os, "OSArchitecture")}",
                        $"Computador: {Environment.MachineName}" }));

        var cpu = QueryRows("Win32_Processor", "Name", "NumberOfCores", "NumberOfLogicalProcessors", "MaxClockSpeed").FirstOrDefault();
        if (cpu != null)
            cards.Add(new SystemCard("🖥️", "Processador", G(cpu, "Name").Replace("Eight-Core Processor", "").Trim(),
                new() { $"{G(cpu, "NumberOfCores")} núcleos  •  {G(cpu, "NumberOfLogicalProcessors")} threads",
                        $"Velocidade: até {(double.TryParse(G(cpu, "MaxClockSpeed"), out var mhz) ? mhz / 1000 : 0):0.0} GHz" }));

        var gpu = QueryRows("Win32_VideoController", "Name", "CurrentHorizontalResolution",
            "CurrentVerticalResolution", "CurrentRefreshRate", "DriverVersion").FirstOrDefault();
        if (gpu != null)
            cards.Add(new SystemCard("🎮", "Placa de vídeo", G(gpu, "Name"),
                new() { $"Tela: {G(gpu, "CurrentHorizontalResolution")}x{G(gpu, "CurrentVerticalResolution")} a {G(gpu, "CurrentRefreshRate")} Hz",
                        $"Driver: {G(gpu, "DriverVersion")}" }));

        var ram = QueryRows("Win32_PhysicalMemory", "Capacity", "Speed", "ConfiguredClockSpeed",
            "Manufacturer", "SMBIOSMemoryType", "DeviceLocator");
        if (ram.Count > 0)
        {
            double totalGb = ram.Sum(r => ulong.TryParse(G(r, "Capacity"), out var b) ? b / 1073741824.0 : 0);
            string ddr = G(ram[0], "SMBIOSMemoryType") switch { "26" => "DDR4", "34" => "DDR5", "24" => "DDR3", _ => "" };
            var lines = new List<string>
            {
                $"{ram.Count} pente(s) de {totalGb / ram.Count:0} GB  •  {ddr} {G(ram[0], "ConfiguredClockSpeed")} MHz"
            };
            for (int i = 0; i < ram.Count; i++)
                lines.Add($"Pente {i + 1}: {G(ram[i], "Manufacturer")} " +
                          $"{(ulong.TryParse(G(ram[i], "Capacity"), out var b) ? b / 1073741824.0 : 0):0} GB");
            cards.Add(new SystemCard("🧠", "Memória RAM", $"{totalGb:0} GB", lines));
        }

        var board = QueryRows("Win32_BaseBoard", "Manufacturer", "Product").FirstOrDefault();
        var bios = QueryRows("Win32_BIOS", "SMBIOSBIOSVersion").FirstOrDefault();
        if (board != null)
            cards.Add(new SystemCard("🔌", "Placa-mãe", $"{G(board, "Manufacturer")} {G(board, "Product")}",
                new() { bios != null ? $"BIOS versão {G(bios, "SMBIOSBIOSVersion")}" : "" }));

        var monitor = QueryRows("Win32_DesktopMonitor", "Name", "ScreenWidth", "ScreenHeight").FirstOrDefault();
        if (monitor != null && G(monitor, "Name").Length > 0)
            cards.Add(new SystemCard("🖥️", "Tela", G(monitor, "Name"),
                new() { gpu != null
                    ? $"Resolução: {G(gpu, "CurrentHorizontalResolution")}x{G(gpu, "CurrentVerticalResolution")} a {G(gpu, "CurrentRefreshRate")} Hz"
                    : "" }));

        var sound = QueryRows("Win32_SoundDevice", "Name", "Status")
            .Where(r => G(r, "Status") == "OK").ToList();
        if (sound.Count > 0)
            cards.Add(new SystemCard("🔊", "Som", G(sound[0], "Name"),
                sound.Skip(1).Take(3).Select(r => G(r, "Name")).ToList()));

        var usb = QueryRows("Win32_PnPEntity", "Name", "PNPClass", "Status")
            .Where(r => G(r, "Status") == "OK" &&
                        G(r, "PNPClass") is "USB" or "HIDClass" or "Keyboard" or "Mouse" or "Media")
            .Select(r => G(r, "Name"))
            .Where(n => n.Length > 0 &&
                        !n.Contains("Root Hub", StringComparison.OrdinalIgnoreCase) &&
                        !n.Contains("Host Controller", StringComparison.OrdinalIgnoreCase) &&
                        !n.Contains("Composite Device", StringComparison.OrdinalIgnoreCase))
            .Distinct().Take(10).ToList();
        if (usb.Count > 0)
            cards.Add(new SystemCard("🔌", "Dispositivos conectados",
                $"{usb.Count} dispositivo(s)", usb.Select(n => "• " + n).ToList()));

        var osFull = QueryRows("Win32_OperatingSystem", "InstallDate").FirstOrDefault();
        if (osFull != null && G(osFull, "InstallDate").Length >= 8)
        {
            string d = G(osFull, "InstallDate");
            if (DateTime.TryParseExact(d[..8], "yyyyMMdd", null,
                    System.Globalization.DateTimeStyles.None, out var installed))
                cards.Add(new SystemCard("🕰️", "Idade do Windows",
                    $"{(DateTime.Now - installed).TotalDays:0} dias",
                    new() { $"Instalado em {installed:dd/MM/yyyy}" }));
        }

        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        cards.Add(new SystemCard("⏱️", "Tempo ligado", $"{(int)up.TotalDays} dia(s) e {up.Hours}h",
            new() { $"Ligou em {DateTime.Now - up:dd/MM/yyyy 'às' HH:mm}",
                    up.TotalDays >= 7 ? "Dica: reiniciar de vez em quando deixa o PC mais leve." : "Tudo certo por aqui." }));
        return cards;
    }

    private static void Query(StringBuilder sb, string title, string cls, params (string prop, string label)[] props)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT {string.Join(",", props.Select(p => p.prop))} FROM {cls}");
            bool any = false;
            foreach (ManagementObject obj in searcher.Get())
            {
                if (!any) { sb.AppendLine($"== {title} =="); any = true; }
                foreach (var (prop, label) in props)
                {
                    var v = obj[prop];
                    if (v == null || string.IsNullOrWhiteSpace(v.ToString())) continue;
                    string text = v.ToString()!.Trim();
                    if (prop is "Capacity" or "Size" && ulong.TryParse(text, out var bytes))
                        text = $"{bytes / 1073741824.0:0.0} GB";
                    if (prop == "ReleaseDate" && text.Length >= 8)
                        text = $"{text[6..8]}/{text[4..6]}/{text[..4]}";
                    sb.AppendLine($"  {label}: {text}");
                }
                sb.AppendLine();
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"== {title} == (não foi possível ler: {ex.Message})");
            sb.AppendLine();
        }
    }
}
