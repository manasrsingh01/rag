using System.Runtime.InteropServices;
using LocalRag.Application;
using Microsoft.Extensions.Options;

namespace LocalRag.Infrastructure;

/// <summary>Asks macOS about disk space and memory. Answering questions goes on in either case. Only imports wait.</summary>
public sealed class Machine(IOptions<RagOptions> options) : IMachine
{
    private const int Critical = 4; // 1 is normal and 2 is a warning, at which macOS still copes by compressing memory

    public bool MemoryLow => MemoryPressure() >= Critical;

    public string? Shortage() => Disk.Free(options.Value.Home) < Disk.Reserve ? "disk_full" : MemoryLow ? "memory_low" : null;

    internal static int MemoryPressure()
    {
        var level = 0;
        nint size = sizeof(int);
        return Read("kern.memorystatus_vm_pressure_level", ref level, ref size, 0, 0) == 0 ? level : 0;
    }

    [DllImport("libSystem.dylib", EntryPoint = "sysctlbyname")]
    private static extern int Read([MarshalAs(UnmanagedType.LPUTF8Str)] string name, ref int value, ref nint size, nint newValue, nint newSize);
}
