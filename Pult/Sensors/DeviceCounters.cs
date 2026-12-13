namespace Pult;

sealed class Counter : IDisposable
{
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? file, IntPtr user, out IntPtr query);
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern uint PdhAddCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh")] static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format,
        ref uint size, out uint count, IntPtr data);

    IntPtr query, counter;
    public Counter(string path)
    {
        // Local counters only. A UNC prefix would select a remote machine.
        if (path.Length < 3 || path[0] != '\\' || path[1] == '\\' || path.Contains('\0')) return;
        if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return;
        if (PdhAddEnglishCounter(query, path, IntPtr.Zero, out counter) != 0 &&
            PdhAddCounter(query, path, IntPtr.Zero, out counter) != 0) Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Item { public IntPtr Name; public uint Status; public double Value; }

    public Dictionary<string, double> Collect()
    {
        const uint format = 0x200 | 0x8000; // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100
        Dictionary<string, double> result = [];
        if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0) return result;
        uint bytes = 0;
        PdhGetFormattedCounterArray(counter, format, ref bytes, out _, IntPtr.Zero);
        if (bytes is 0 or > 8_388_608) return result;
        var buffer = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (PdhGetFormattedCounterArray(counter, format, ref bytes, out var count, buffer) == 0)
                for (int i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<Item>(buffer + i * Marshal.SizeOf<Item>());
                    if (item.Status <= 1 && double.IsFinite(item.Value))
                        result[Marshal.PtrToStringUni(item.Name) ?? ""] = item.Value;
                }
            return result;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public void Dispose()
    {
        if (query != IntPtr.Zero) PdhCloseQuery(query);
        query = IntPtr.Zero;
    }
}

sealed class Nvidia : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] struct Memory { public ulong Total, Free, Used; }
    const string Dll = "nvml.dll";
    [DllImport(Dll)] static extern int nvmlInit_v2();
    [DllImport(Dll)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Dll)] static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization util);
    [DllImport(Dll)] static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint temp);
    [DllImport(Dll)] static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Memory info);
    [DllImport(Dll)] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
    [DllImport(Dll)] static extern int nvmlDeviceGetClockInfo(IntPtr device, uint clock, out uint mhz);
    [DllImport(Dll)] static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint percent);
    [DllImport(Dll)] static extern int nvmlDeviceGetEncoderUtilization(IntPtr device, out uint percent, out uint period);
    [DllImport(Dll)] static extern int nvmlDeviceGetDecoderUtilization(IntPtr device, out uint percent, out uint period);
    [DllImport(Dll)] static extern int nvmlShutdown();
    readonly IntPtr device;
    readonly bool initialized;
    public Nvidia()
    {
        try
        {
            if (!File.Exists(Path.Combine(Environment.SystemDirectory, Dll))) return;
            initialized = nvmlInit_v2() == 0;
            if (initialized) nvmlDeviceGetHandleByIndex_v2(0, out device);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
    }
    public void Read(Dictionary<string, Reading> values, Func<Source,bool> needs)
    {
        if (device == IntPtr.Zero) return;
        void ReadOptional(Action sample)
        {
            try { sample(); }
            catch (EntryPointNotFoundException) { } // Older drivers may omit individual sensors.
        }
        if (needs(Source.Gpu) || needs(Source.MemoryBus)) ReadOptional(() =>
        {
            if (nvmlDeviceGetUtilizationRates(device, out var load) != 0) return;
            values["Gpu"] = new(load.Gpu);
            values["MemoryBus"] = new(load.Memory);
        });
        if (needs(Source.Vram) || needs(Source.VramPercent) || needs(Source.VramFree)) ReadOptional(() =>
        {
            if (nvmlDeviceGetMemoryInfo(device, out var mem) != 0 || mem.Total == 0) return;
            values["Vram"] = new(mem.Used / 1073741824d);
            values["VramFree"] = new(mem.Free / 1073741824d);
            values["VramPercent"] = new(100d * mem.Used / mem.Total);
        });
        if (needs(Source.Temperature)) ReadOptional(() =>
        {
            if (nvmlDeviceGetTemperature(device, 0, out var t) == 0) values["Temperature"] = new(t);
        });
        if (needs(Source.Power)) ReadOptional(() =>
        {
            if (nvmlDeviceGetPowerUsage(device, out var power) == 0) values["Power"] = new(power / 1000d);
        });
        if (needs(Source.GpuClock)) ReadOptional(() =>
        {
            if (nvmlDeviceGetClockInfo(device, 0, out var clock) == 0) values["GpuClock"] = new(clock);
        });
        if (needs(Source.MemoryClock)) ReadOptional(() =>
        {
            if (nvmlDeviceGetClockInfo(device, 2, out var clock) == 0) values["MemoryClock"] = new(clock);
        });
        if (needs(Source.Fan)) ReadOptional(() =>
        {
            if (nvmlDeviceGetFanSpeed(device, out var fan) == 0) values["Fan"] = new(fan);
        });
        if (needs(Source.Encode)) ReadOptional(() =>
        {
            if (nvmlDeviceGetEncoderUtilization(device, out var rate, out _) == 0) values["Encode"] = new(rate);
        });
        if (needs(Source.Decode)) ReadOptional(() =>
        {
            if (nvmlDeviceGetDecoderUtilization(device, out var rate, out _) == 0) values["Decode"] = new(rate);
        });
    }
    public void Dispose() { if (initialized) nvmlShutdown(); }
}
