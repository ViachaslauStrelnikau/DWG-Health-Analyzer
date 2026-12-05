using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DwgHealthAnalyzer.App;

internal static class WorkerJob
{
    private const uint LimitJobMemory = 0x200;
    private const uint KillOnJobClose = 0x2000;
    private const int ExtendedLimitInformation = 9;

    public static SafeFileHandle Create(ulong memoryBytes)
    {
        var job = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
        if (!job.IsInvalid)
        {
            var limits = new ExtendedLimits
            {
                Basic = new BasicLimits { Flags = LimitJobMemory | KillOnJobClose },
                JobMemory = checked((nuint)memoryBytes)
            };
            if (SetInformationJobObject(job, ExtendedLimitInformation, in limits,
                    (uint)Marshal.SizeOf<ExtendedLimits>()))
                return job;
        }
        int error = Marshal.GetLastPInvokeError();
        job.Dispose();
        throw new Win32Exception(error);
    }

    public static void Assign(SafeFileHandle job, SafeProcessHandle process)
    {
        if (!AssignProcessToJobObject(job, process))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, IntPtr name);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int informationClass,
        in ExtendedLimits limits, uint length);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
}
