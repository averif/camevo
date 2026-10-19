using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using WheelConvt.Native.Sandbox;

namespace WheelConvt.Native.Tests;

/// <summary>Proves the worker sandbox on this machine: AppContainer with no capabilities inside a
/// job object. SPEC section 6 (worker limits) and AC4 (no network).</summary>
public class SandboxTests
{
    internal static readonly string Helper = Path.Combine(AppContext.BaseDirectory, "WheelConvt.Native.TestHelper.exe");

    internal static AppContainerProfile Container()
    {
        var c = AppContainerProfile.CreateOrOpen(AppContainerProfile.DefaultName + ".Tests");
        c.GrantReadExecute(AppContext.BaseDirectory);
        return c;
    }

    private static async Task<Dictionary<string, string>> ReadReport(SandboxedProcess p)
    {
        using var reader = new StreamReader(p.StandardOutput);
        var text = await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(60));
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('=', 2))
            .Where(kv => kv.Length == 2)
            .ToDictionary(kv => kv[0], kv => kv[1]);
    }

    [Fact]
    public async Task Dotnet_runs_in_appcontainer_with_no_capabilities_no_network_no_user_files_no_children()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var accept = listener.AcceptTcpClientAsync();
        using var dir = new TempDir();
        var secret = Path.Combine(dir.Path, "user-secret.txt");
        File.WriteAllText(secret, "private");

        using var p = SandboxedProcess.Start(Container(), Helper, ["probe", secret, ((IPEndPoint)listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture)], SandboxLimits.Default);
        var report = await ReadReport(p);

        Assert.Equal("1", report.GetValueOrDefault("appcontainer"));
        Assert.Equal("0", report.GetValueOrDefault("capabilities"));
        Assert.StartsWith("denied", report.GetValueOrDefault("connect"), StringComparison.Ordinal);
        Assert.StartsWith("denied", report.GetValueOrDefault("read-user-file"), StringComparison.Ordinal);
        Assert.StartsWith("denied", report.GetValueOrDefault("spawn"), StringComparison.Ordinal);
        Assert.True("ok" == report.GetValueOrDefault("write-temp"), $"write-temp={report.GetValueOrDefault("write-temp")} temp-path={report.GetValueOrDefault("temp-path")} env-tmp={report.GetValueOrDefault("env-tmp")}");
        await Task.Delay(200);
        Assert.False(accept.IsCompleted, "sandboxed process reached the network");
    }

    [Fact]
    public async Task Memory_cap_stops_managed_allocation_below_the_limit()
    {
        // .NET reads the job's memory limit and caps its own GC heap below it, so managed
        // allocation fails with OutOfMemoryException before the OS limit is reached.
        var limits = SandboxLimits.Default with { MemoryBytes = 512UL * 1024 * 1024 };
        using var p = SandboxedProcess.Start(Container(), Helper, ["alloc"], limits);
        var report = await ReadReport(p);
        await WaitExit(p);
        Assert.True(report.TryGetValue("oom-after-mb", out var mb), "allocation was never stopped");
        Assert.InRange(int.Parse(mb, System.Globalization.CultureInfo.InvariantCulture), 0, 512);
    }

    [Fact]
    public async Task Memory_cap_stops_native_allocation_and_is_reported_by_the_job()
    {
        // Native decoders (ImageMagick) allocate outside the GC; the job object is what stops them.
        var limits = SandboxLimits.Default with { MemoryBytes = 512UL * 1024 * 1024 };
        using var p = SandboxedProcess.Start(Container(), Helper, ["alloc-native"], limits);
        var report = await ReadReport(p);
        await WaitExit(p);
        Assert.True(report.TryGetValue("native-null-after-mb", out var mb), "native allocation was never stopped");
        Assert.InRange(int.Parse(mb, System.Globalization.CultureInfo.InvariantCulture), 0, 512);
        var c = p.Classify();
        Assert.True(c == SandboxExit.MemoryLimit, $"{c}; messages [{string.Join(",", p.ReceivedMessages)}]");
    }

    [Fact]
    public async Task Cpu_cap_kills_a_spinning_process()
    {
        var limits = SandboxLimits.Default with { CpuTime = TimeSpan.FromSeconds(2) };
        var sw = Stopwatch.StartNew();
        using var p = SandboxedProcess.Start(Container(), Helper, ["spin"], limits);
        await WaitExit(p, TimeSpan.FromSeconds(30));
        var c = p.Classify();
        Assert.True(c == SandboxExit.CpuLimit, $"{c}; exit code 0x{p.ExitCode:X}; messages [{string.Join(",", p.ReceivedMessages)}]");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Kill_terminates_promptly()
    {
        using var p = SandboxedProcess.Start(Container(), Helper, ["spin"], SandboxLimits.Default);
        using (var r = new StreamReader(p.StandardOutput, leaveOpen: true))
        {
            Assert.Equal("READY", await r.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)));
        }

        p.Kill();
        await WaitExit(p, TimeSpan.FromSeconds(5));
        Assert.Equal(SandboxExit.Killed, p.Classify());
    }

    internal static async Task WaitExit(SandboxedProcess p, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(60));
        while (!p.HasExited)
        {
            Assert.True(DateTime.UtcNow < deadline, "sandboxed process did not exit");
            await Task.Delay(50);
        }
    }
}

public class SandboxCpuBudgetTests
{
    [Fact]
    public async Task Cpu_budget_is_per_conversion_not_per_lifetime()
    {
        // A reused worker that already burned CPU must get a fresh budget for the next job.
        var limits = SandboxLimits.Default with { CpuTime = TimeSpan.FromSeconds(1) };
        using var p = SandboxedProcess.Start(SandboxTests.Container(), SandboxTests.Helper, ["spin"], limits);
        using var r = new StreamReader(p.StandardOutput, leaveOpen: true);
        Assert.Equal("READY", await r.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)));

        // Keep extending the budget: the process must outlive its original 1 s lifetime cap.
        for (var i = 0; i < 6; i++)
        {
            p.SetCpuBudget(TimeSpan.FromSeconds(1));
            await Task.Delay(500);
        }

        Assert.False(p.HasExited, "budget reset did not take effect");

        // Stop extending: the cap fires within about a second.
        await SandboxTests.WaitExit(p, TimeSpan.FromSeconds(15));
        Assert.Equal(SandboxExit.CpuLimit, p.Classify());
    }
}

public class SandboxStartFailureTests
{
    [Fact]
    public void Failed_job_assignment_never_leaves_a_suspended_child_behind()
    {
        uint pid = 0;
        Assert.Throws<System.ComponentModel.Win32Exception>(() => SandboxedProcess.Start(
            SandboxTests.Container(), SandboxTests.Helper, ["spin"], SandboxLimits.Default, failJobAssignmentForTest: true, onCreatedForTest: id => pid = id));
        Assert.NotEqual(0u, pid);

        // The suspended child must be gone (it was never in the job, so it has to be terminated directly).
        System.Diagnostics.Process? child = null;
        try
        {
            child = System.Diagnostics.Process.GetProcessById((int)pid);
        }
        catch (ArgumentException)
        {
            return; // already gone
        }

        using (child)
        {
            Assert.True(child.WaitForExit(5000), "suspended child leaked");
        }
    }
}

public class AppContainerProfileRaceTests
{
    [Fact]
    public async Task Concurrent_create_or_open_of_a_new_profile_never_fails()
    {
        // Regression: parallel first-time creation (tests on .NET 10; also the app and --self-test
        // starting together on a fresh PC) made CreateAppContainerProfile fail with an unexpected error.
        var name = "WheelConvt.RaceTest." + Guid.NewGuid().ToString("N")[..12];
        try
        {
            var tasks = Enumerable.Range(0, 16).Select(_ => Task.Run(() => AppContainerProfile.CreateOrOpen(name))).ToArray();
            var profiles = await Task.WhenAll(tasks);
            Assert.Single(profiles.Select(p => p.Sid).Distinct());
        }
        finally
        {
            _ = DeleteAppContainerProfile(name);
        }
    }

    [System.Runtime.InteropServices.DllImport("userenv.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
#pragma warning disable SYSLIB1054 // test-only cleanup call
    private static extern int DeleteAppContainerProfile(string name);
#pragma warning restore SYSLIB1054
}
