using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Serilog;

namespace Bishop.Flow.Infrastructure;

/// <summary>
/// Probes the CPU topology for the number of performance ("P") cores. On a hybrid Intel chip the
/// P-cores are the fast, high-throughput cores; the E-cores are slow. Whisper's CPU inference scales
/// with fast physical cores, so the P-core count is the right thread target — half the logical count
/// under-utilises and all-cores over-subscribes onto the E-cores. On a non-hybrid CPU every core
/// shares one efficiency class, so this returns the full physical-core count.
/// </summary>
// OS-bound Win32 topology probe (GetLogicalProcessorInformationEx) with hand-parsed variable-length
// records: the result depends on the host CPU rather than test inputs. Excluded from coverage like
// the app's other platform/interop shells; the pure thread-resolution seam that consumes it is tested.
[ExcludeFromCodeCoverage]
internal static class ProcessorTopology
{
    // RelationProcessorCore = 0: enumerate one record per physical core, each carrying an
    // EfficiencyClass byte. The highest efficiency class marks the performance cores.
    private const int RelationProcessorCore = 0;

    // Offsets into a SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX record: Relationship (DWORD) at 0,
    // Size (DWORD) at 4, then a PROCESSOR_RELATIONSHIP whose EfficiencyClass byte sits at 9.
    private const int RelationshipOffset = 0;
    private const int SizeOffset = 4;
    private const int EfficiencyClassOffset = 9;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(
        int relationshipType, IntPtr buffer, ref uint returnedLength);

    /// <summary>
    /// Returns the number of performance cores, or <c>null</c> if the topology could not be read.
    /// A <c>null</c> result signals the caller to fall back to a logical-processor-count default.
    /// </summary>
    internal static int? PerformanceCoreCount()
    {
        try
        {
            // A first call with a null buffer reports the required length (returning false with
            // ERROR_INSUFFICIENT_BUFFER), then a second call fills the allocated buffer.
            uint length = 0;
            GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
            if (length == 0)
            {
                return null;
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)length);
            try
            {
                if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length))
                {
                    return null;
                }

                return CountHighestEfficiencyClassCores(buffer, length);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception ex)
        {
            // P/Invoke or marshalling failure — treat the topology as unknown so the caller falls
            // back to a sane default rather than crashing startup over a thread-count optimisation.
            Log.Warning(ex, "Failed to read CPU topology for performance-core detection");
            return null;
        }
    }

    /// <summary>
    /// Walks the variable-length core records in <paramref name="buffer"/>, tallying cores by
    /// efficiency class, and returns the count at the highest class — the performance cores. Returns
    /// <c>null</c> when no core records were found.
    /// </summary>
    private static int? CountHighestEfficiencyClassCores(IntPtr buffer, uint length)
    {
        var coresByEfficiencyClass = new Dictionary<byte, int>();

        int offset = 0;
        while (offset + SizeOffset + sizeof(int) <= length)
        {
            int relationship = Marshal.ReadInt32(buffer, offset + RelationshipOffset);
            int size = Marshal.ReadInt32(buffer, offset + SizeOffset);
            if (size <= 0)
            {
                break;
            }

            if (relationship == RelationProcessorCore)
            {
                byte efficiencyClass = Marshal.ReadByte(buffer, offset + EfficiencyClassOffset);
                coresByEfficiencyClass[efficiencyClass] =
                    coresByEfficiencyClass.GetValueOrDefault(efficiencyClass) + 1;
            }

            offset += size;
        }

        if (coresByEfficiencyClass.Count == 0)
        {
            return null;
        }

        byte highestClass = coresByEfficiencyClass.Keys.Max();
        return coresByEfficiencyClass[highestClass];
    }
}
