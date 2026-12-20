using System.Runtime.InteropServices;

namespace AwA.RamMap;

internal static partial class PhysicalPages
{
    // 仅在本次采集中把 Windows 返回的私有页来源与已采集 PID 关联。
    // PF_PRIVSOURCE_QUERY_REQUEST v8，x64 头部 16 字节，PF_PRIVSOURCE_INFO 96 字节。
    private static Dictionary<ulong, ushort> ReadProcessOwners(ProcessMemory[] processes)
    {
        const int header = 2, stride = 12;
        const int lengthMismatch = unchecked((int)0xC0000004);
        const int tooSmall = unchecked((int)0xC0000023);
        var result = new Dictionary<ulong, ushort>();
        for (int capacity = 512; capacity <= 65536; capacity *= 2)
        {
            var buffer = GC.AllocateArray<ulong>(header + capacity * stride, pinned: true);
            try
            {
                buffer[0] = 8;
                var query = CreateQuery(8, buffer); // SuperfetchPrivSourceQuery
                int status = NtQuerySystemInformation(79, ref query, Marshal.SizeOf<SuperfetchInformation>(), 0);
                if (status is lengthMismatch or tooSmall) continue;
                // 不支持该接口时仍可显示页面分类，归属列留空。
                int count = (int)buffer[1];
                if (status != 0 || count <= 0 || count > capacity) break;
                var indices = new Dictionary<int, ushort>();
                for (int i = 0; i < Math.Min(processes.Length, ushort.MaxValue); i++)
                    indices[processes[i].Id] = (ushort)(i + 1);
                for (int i = 0; i < count; i++)
                {
                    int start = header + i * stride;
                    if ((uint)buffer[start] != 2) continue; // PfsPrivateSourceProcess
                    int pid = (int)(buffer[start] >> 32);
                    ulong key = buffer[start + 3] & KeyMask;
                    if (key == 0 || !indices.TryGetValue(pid, out ushort index)) continue;
                    if (!result.TryAdd(key, index)) result[key] = 0;
                }
                break;
            }
            finally
            {
                Array.Clear(buffer);
            }
        }
        return result;
    }
}
