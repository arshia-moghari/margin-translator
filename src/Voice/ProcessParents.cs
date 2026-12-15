using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Margin.Voice;

internal static class ProcessParents
{
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Entry
    {
        public uint Size, Usage;
        public int Id;
        public nuint Heap;
        public uint Module, Threads;
        public int Parent, Priority;
        public uint Flags;
        public fixed char FileName[260];
    }

    [DllImport("kernel32.dll")]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll")]
    private static extern bool Process32FirstW(SafeFileHandle snapshot, ref Entry entry);
    [DllImport("kernel32.dll")]
    private static extern bool Process32NextW(SafeFileHandle snapshot, ref Entry entry);

    internal static Dictionary<int,int> Read()
    {
        const uint snapshotProcesses = 2;
        using var snapshot = CreateToolhelp32Snapshot(snapshotProcesses, 0);
        var result = new Dictionary<int,int>();
        var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
        if (!snapshot.IsInvalid && Process32FirstW(snapshot, ref entry))
        {
            do { result[entry.Id] = entry.Parent; }
            while (Process32NextW(snapshot, ref entry));
        }
        return result;
    }
}
