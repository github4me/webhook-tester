using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WebhookTester.Core.Tunnel;

/// <summary>
/// Ties child processes to this app on Windows. The job object is closed by the operating
/// system when the app ends for any reason, including a crash or a kill from Task Manager,
/// and closing it ends every process assigned to it. This is what stops cloudflared from
/// being left behind with a live public URL.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class ChildProcessJob
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    // Created once and deliberately never closed: its lifetime is the app's lifetime.
    private static readonly Lazy<nint> Job = new(Create);

    /// <summary>Returns false if the process could not be tied to the app. The caller carries on either way.</summary>
    public static bool TryAssign(Process process)
    {
        try
        {
            var job = Job.Value;
            return job != 0 && AssignProcessToJobObject(job, process.Handle);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The process already exited.
            return false;
        }
    }

    private static nint Create()
    {
        var job = CreateJobObject(0, null);
        if (job == 0)
        {
            return 0;
        }

        var info = new JobObjectExtendedLimitInfo();
        info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;

        return SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, (uint)Marshal.SizeOf<JobObjectExtendedLimitInfo>())
            ? job
            : 0;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateJobObject(nint jobAttributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(nint job, int infoClass, ref JobObjectExtendedLimitInfo info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    // These mirror the Win32 structures. Most fields exist only to give the right layout.
#pragma warning disable CS0649, CS0169
    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInfo
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInfo
    {
        public JobObjectBasicLimitInfo BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }
#pragma warning restore CS0649, CS0169
}
