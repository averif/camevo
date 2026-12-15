using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WheelConvt.Core.Tools;
using static WheelConvt.Native.Sandbox.SandboxMethods;

namespace WheelConvt.Native.Sandbox;

public sealed record SandboxLimits
{
    public static SandboxLimits Default { get; } = new();

    /// <summary>Committed-memory cap per worker (SPEC section 6 default: 2 GB).</summary>
    public ulong MemoryBytes { get; init; } = 2UL * 1024 * 1024 * 1024;

    /// <summary>User-mode CPU time cap per worker process (the OS kills it when exceeded).</summary>
    public TimeSpan CpuTime { get; init; } = TimeSpan.FromSeconds(60);
}

public enum SandboxExit
{
    Running,
    Exited,
    Killed,
    MemoryLimit,
    CpuLimit,
}

/// <summary>
/// A child process in an AppContainer with no capabilities, inside a job object that caps memory and
/// CPU time, allows no child processes, blocks UI access and kills the child when this object (or our
/// whole process) goes away. Only standard input/output and explicitly listed read-only media inputs are
/// inherited. Created suspended and resumed only after it is inside the job.
/// </summary>
public sealed unsafe class SandboxedProcess : IDisposable
{
    private const uint JOB_OBJECT_MSG_END_OF_PROCESS_TIME = 2; // winnt.h: 1 END_OF_JOB_TIME, 2 END_OF_PROCESS_TIME, 9 PROCESS_MEMORY_LIMIT
    private const uint JOB_OBJECT_MSG_PROCESS_MEMORY_LIMIT = 9;

    private readonly SafeJobHandle _job;
    private readonly SafeJobHandle _port;
    private readonly SafeProcessHandle2 _process;
    private readonly object _portGate = new();
    private int _killed;
    private bool _memoryLimitHit;
    private bool _cpuLimitHit;

    private SandboxedProcess(SafeJobHandle job, SafeJobHandle port, SafeProcessHandle2 process, uint pid, Stream stdin, Stream stdout)
    {
        _job = job;
        _port = port;
        _process = process;
        ProcessId = pid;
        StandardInput = stdin;
        StandardOutput = stdout;
    }

    public uint ProcessId { get; }

    /// <summary>Write side of the child's stdin.</summary>
    public Stream StandardInput { get; }

    /// <summary>Read side of the child's stdout. Treat everything read from here as untrusted.</summary>
    public Stream StandardOutput { get; }

    public static SandboxedProcess Start(AppContainerProfile container, string exePath, IReadOnlyList<string> arguments, SandboxLimits limits) =>
        Start(container, exePath, arguments, limits, failJobAssignmentForTest: false, onCreatedForTest: null);

    private static SafeFileHandle OpenInput(FileStream source)
    {
        const uint genericRead = 0x80000000;
        var input = ReOpenFile(source.SafeFileHandle, genericRead, (uint)FileShare.Read, 0);
        if (input.IsInvalid || !SetHandleInformation(input, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT))
        {
            var error = Marshal.GetLastPInvokeError();
            input.Dispose();
            throw new Win32Exception(error);
        }

        return input;
    }

    internal static SandboxedProcess StartMedia(AppContainerProfile container, string exePath, IReadOnlyList<string> arguments,
        SandboxLimits limits, FileStream source, SafeFileHandle? destination = null, IReadOnlyList<FileStream>? additional = null)
    {
        // The CRT needs synchronous descriptors. Reopen the locked file object with its own
        // cursor, so seeking in the child never changes the caller's position.
        using var input = OpenInput(source);
        if (destination is null)
        {
            return Start(container, exePath, arguments, limits, false, null, input);
        }

        // Keep DELETE and rename rights on the parent side of the pending output.
        const uint genericWrite = 0x40000000;
        const uint readAttributes = 0x80; // ffmpeg checks whether stdout is a regular file.
        var current = GetCurrentProcess();
        if (!DuplicateHandle(current, destination, current, out var output, genericWrite | readAttributes, true, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        using (output)
        {
            var extra = new List<SafeFileHandle>();
            try
            {
                if (additional is not null)
                {
                    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(additional.Count, VideoTools.MaxMergeClips);
                    foreach (var file in additional)
                    {
                        extra.Add(OpenInput(file));
                    }
                }

                return Start(container, exePath, arguments, limits, false, null, input, output, extra);
            }
            finally
            {
                extra.ForEach(h => h.Dispose());
            }
        }
    }

    /// <summary>Test seam: optionally force the job assignment to fail and report the child's PID.</summary>
    internal static SandboxedProcess Start(AppContainerProfile container, string exePath, IReadOnlyList<string> arguments, SandboxLimits limits,
        bool failJobAssignmentForTest, Action<uint>? onCreatedForTest, SafeFileHandle? mediaInput = null, SafeFileHandle? mediaOutput = null,
        IReadOnlyList<SafeFileHandle>? extra = null)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(extra?.Count ?? 0, VideoTools.MaxMergeClips);
        ArgumentException.ThrowIfNullOrEmpty(exePath);
        ArgumentNullException.ThrowIfNull(limits);

        var sa = new SECURITY_ATTRIBUTES { nLength = sizeof(SECURITY_ATTRIBUTES), bInheritHandle = 1 };
        if (!CreatePipe(out var childStdin, out var parentStdin, ref sa, 0) || !CreatePipe(out var parentStdout, out var childStdout, ref sa, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        // Our ends must never leak into the child.
        SetHandleInformation(parentStdin, HANDLE_FLAG_INHERIT, 0);
        SetHandleInformation(parentStdout, HANDLE_FLAG_INHERIT, 0);

        var job = CreateJob(limits);
        var port = AssociateCompletionPort(job);
        PROCESS_INFORMATION pi = default;
        nint attributes = 0;
        var assigned = false;
        try
        {
            nint size = 0;
            InitializeProcThreadAttributeList(0, 2, 0, ref size);
            attributes = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(attributes, 2, 0, ref size))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            Marshal.ThrowExceptionForHR(DeriveAppContainerSidFromAppContainerName(container.Name, out var sidPtr));
            try
            {
                var caps = new SECURITY_CAPABILITIES { AppContainerSid = sidPtr, Capabilities = 0, CapabilityCount = 0 };
                var handleCount = 2 + (extra?.Count ?? 0);
                var handles = stackalloc nint[handleCount];
                handles[0] = (mediaInput ?? childStdin).DangerousGetHandle();
                handles[1] = (mediaOutput ?? childStdout).DangerousGetHandle();
                for (var i = 2; i < handleCount; i++)
                {
                    handles[i] = extra![i - 2].DangerousGetHandle();
                }

                if (!UpdateProcThreadAttribute(attributes, 0, PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES, &caps, sizeof(SECURITY_CAPABILITIES), 0, 0)
                    || !UpdateProcThreadAttribute(attributes, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handles, handleCount * sizeof(nint), 0, 0))
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }

                var si = new STARTUPINFOEXW
                {
                    StartupInfo = new STARTUPINFOW
                    {
                        cb = sizeof(STARTUPINFOEXW),
                        dwFlags = STARTF_USESTDHANDLES,
                        hStdInput = handles[0],
                        hStdOutput = handles[1],
                        hStdError = 0,
                    },
                    lpAttributeList = attributes,
                };

                // Windows CRT descriptor inheritance: count, open flags, unaligned native handles.
                // Leave descriptor 2 (stderr) closed. Additional read-only inputs start at fd 3.
                var count = handleCount + 1;
                var tableSize = sizeof(int) + count * (1 + sizeof(nint));
                byte* descriptors = stackalloc byte[tableSize];
                if (handleCount > 2)
                {
                    var table = new Span<byte>(descriptors, tableSize);
                    MemoryMarshal.Write(table, in count);
                    for (var fd = 0; fd < count; fd++)
                    {
                        var handle = fd == 2 ? (nint)(-1) : handles[fd < 2 ? fd : fd - 1];
                        table[sizeof(int) + fd] = fd == 2 ? (byte)0 : (byte)1;
                        MemoryMarshal.Write(table[(sizeof(int) + count + fd * sizeof(nint))..], in handle);
                    }

                    si.StartupInfo.cbReserved2 = checked((ushort)tableSize);
                    si.StartupInfo.lpReserved2 = (nint)descriptors;
                }

                var commandLine = BuildCommandLine(exePath, arguments);
                var environment = BuildEnvironment(container);
                fixed (char* cmd = commandLine)
                fixed (char* env = environment)
                {
                    if (!CreateProcess(exePath, cmd, 0, 0, true, EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED | CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT, env, Path.GetDirectoryName(exePath), &si, out pi))
                    {
                        throw new Win32Exception(Marshal.GetLastPInvokeError());
                    }
                }
            }
            finally
            {
                FreeSid(sidPtr);
            }

            var process = new SafeProcessHandle2(pi.hProcess);
            onCreatedForTest?.Invoke(pi.dwProcessId);
            if (failJobAssignmentForTest || !AssignProcessToJobObject(job, pi.hProcess))
            {
                var error = failJobAssignmentForTest ? 5 : Marshal.GetLastPInvokeError();

                // The child is NOT in the job, so closing the job would not kill it: it would stay
                // suspended forever. Terminate it directly.
                TerminateProcess(pi.hProcess, 1);
                process.Dispose();
                pi.hProcess = 0;
                throw new Win32Exception(error);
            }

            assigned = true;
            ResumeThread(pi.hThread);
            CloseHandle(pi.hThread);
            pi.hThread = 0;

            return new SandboxedProcess(
                job,
                port,
                process,
                pi.dwProcessId,
                new FileStream(parentStdin, FileAccess.Write, 0, isAsync: false),
                new FileStream(parentStdout, FileAccess.Read, 0, isAsync: false));
        }
        catch
        {
            if (pi.hProcess != 0 && !assigned)
            {
                TerminateProcess(pi.hProcess, 1);
            }

            job.Dispose(); // kill-on-close takes an assigned child with it
            port.Dispose();
            parentStdin.Dispose();
            parentStdout.Dispose();
            throw;
        }
        finally
        {
            if (pi.hThread != 0)
            {
                CloseHandle(pi.hThread);
            }

            if (attributes != 0)
            {
                DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
            }

            // The child owns its ends now; close ours so EOF propagates when either side exits.
            childStdin.Dispose();
            childStdout.Dispose();
        }
    }

    public bool HasExited => WaitForSingleObject(_process.DangerousGetHandle(), 0) == WAIT_OBJECT_0;

    /// <summary>Terminates the child (idempotent).</summary>
    public void Kill()
    {
        if (Interlocked.Exchange(ref _killed, 1) == 0)
        {
            TerminateJobObject(_job, 1);
        }
    }

    internal List<uint> ReceivedMessages { get; } = [];

    /// <summary>True once the job reported that the child hit its memory cap (it may still be alive).</summary>
    public bool MemoryLimitHit
    {
        get
        {
            DrainJobMessages();
            return _memoryLimitHit;
        }
    }

    /// <summary>Why the child is gone, from the job's own notifications (never from the child).</summary>
    public SandboxExit Classify()
    {
        if (!HasExited)
        {
            return SandboxExit.Running;
        }

        DrainJobMessages();
        if (_cpuLimitHit)
        {
            return SandboxExit.CpuLimit;
        }

        if (_memoryLimitHit)
        {
            return SandboxExit.MemoryLimit;
        }

        return Volatile.Read(ref _killed) == 1 ? SandboxExit.Killed : SandboxExit.Exited;
    }

    private void DrainJobMessages()
    {
        lock (_portGate)
        {
            if (_port.IsClosed)
            {
                return;
            }

            while (GetQueuedCompletionStatus(_port, out var message, out _, out _, 0))
            {
                ReceivedMessages.Add(message);
                if (message == JOB_OBJECT_MSG_PROCESS_MEMORY_LIMIT)
                {
                    _memoryLimitHit = true;
                }
                else if (message == JOB_OBJECT_MSG_END_OF_PROCESS_TIME)
                {
                    _cpuLimitHit = true;
                }
            }
        }
    }

    private static SafeJobHandle AssociateCompletionPort(SafeJobHandle job)
    {
        var port = CreateIoCompletionPort(-1, 0, 0, 1);
        if (port.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        var assoc = new JOBOBJECT_ASSOCIATE_COMPLETION_PORT { CompletionKey = 0, CompletionPort = port.DangerousGetHandle() };
        if (!SetInformationJobObject(job, JobObjectAssociateCompletionPortInformation, &assoc, (uint)sizeof(JOBOBJECT_ASSOCIATE_COMPLETION_PORT)))
        {
            var error = Marshal.GetLastPInvokeError();
            port.Dispose();
            throw new Win32Exception(error);
        }

        return port;
    }

    /// <summary>
    /// The job's per-process CPU limit counts the process's whole lifetime, and workers are reused.
    /// Before each conversion, move the limit to "CPU used so far + <paramref name="budget"/>" so it
    /// caps this conversion only.
    /// </summary>
    public void SetCpuBudget(TimeSpan budget)
    {
        if (!GetProcessTimes(_process.DangerousGetHandle(), out _, out _, out _, out var used))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        JOBOBJECT_EXTENDED_LIMIT_INFORMATION info;
        if (!QueryInformationJobObject(_job, JobObjectExtendedLimitInformation, &info, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION), out _))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        info.BasicLimitInformation.PerProcessUserTimeLimit = used + budget.Ticks;
        if (!SetInformationJobObject(_job, JobObjectExtendedLimitInformation, &info, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    public uint ExitCode => GetExitCodeProcess(_process.DangerousGetHandle(), out var code) ? code : uint.MaxValue;

    public void Dispose()
    {
        Kill();
        StandardInput.Dispose();
        StandardOutput.Dispose();
        _process.Dispose();
        _job.Dispose();
        lock (_portGate)
        {
            _port.Dispose();
        }
    }

    private static SafeJobHandle CreateJob(SandboxLimits limits)
    {
        var job = CreateJobObject(0, null);
        if (job.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = JOB_OBJECT_LIMIT_PROCESS_MEMORY | JOB_OBJECT_LIMIT_PROCESS_TIME | JOB_OBJECT_LIMIT_ACTIVE_PROCESS
                    | JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION | JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE,
                PerProcessUserTimeLimit = limits.CpuTime.Ticks, // 100-ns units
                ActiveProcessLimit = 1,
            },
            ProcessMemoryLimit = (nuint)limits.MemoryBytes,
        };
        var ui = new JOBOBJECT_BASIC_UI_RESTRICTIONS { UIRestrictionsClass = JOB_OBJECT_UILIMIT_ALL };
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, &info, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION))
            || !SetInformationJobObject(job, JobObjectBasicUIRestrictions, &ui, (uint)sizeof(JOBOBJECT_BASIC_UI_RESTRICTIONS)))
        {
            var error = Marshal.GetLastPInvokeError();
            job.Dispose();
            throw new Win32Exception(error);
        }

        return job;
    }

    private static string BuildCommandLine(string exe, IReadOnlyList<string> args)
    {
        var sb = new StringBuilder().Append('"').Append(exe).Append('"');
        foreach (var a in args)
        {
            if (a.Contains('"', StringComparison.Ordinal))
            {
                throw new ArgumentException("Arguments must not contain quotes.", nameof(args));
            }

            sb.Append(" \"").Append(a).Append('"');
        }

        return sb.Append('\0').ToString();
    }

    // A minimal, clean environment: nothing from the user's environment (e.g. MAGICK_* variables
    // that could point ImageMagick at another policy) reaches the worker. For AppContainer processes
    // Windows derives TEMP/TMP/LOCALAPPDATA from the real LOCALAPPDATA and redirects them into the
    // container's own folder, the only place it may write.
    private static string BuildEnvironment(AppContainerProfile container)
    {
        Directory.CreateDirectory(Path.Combine(container.FolderPath, "Temp"));
        var vars = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows",
            ["windir"] = Environment.GetEnvironmentVariable("windir") ?? @"C:\Windows",
            ["SystemDrive"] = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:",
            ["NUMBER_OF_PROCESSORS"] = Environment.ProcessorCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PROCESSOR_ARCHITECTURE"] = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? string.Empty,
            ["LOCALAPPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
        };
        var programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
        if (programFiles is not null)
        {
            vars["ProgramFiles"] = programFiles;
        }

        var sb = new StringBuilder();
        foreach (var (k, v) in vars)
        {
            sb.Append(k).Append('=').Append(v).Append('\0');
        }

        return sb.Append('\0').ToString();
    }
}
