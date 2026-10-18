using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace WheelConvt.Native.TestHelper;

/// <summary>Runs INSIDE the sandbox and reports what it can and cannot do, one "key=value" per line.</summary>
internal static partial class SandboxProbe
{
    private const int TokenIsAppContainer = 29;
    private const int TokenCapabilities = 30;

    public static int Run(string forbiddenFile, int port)
    {
        Report("appcontainer", TokenDword(TokenIsAppContainer).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Report("capabilities", TokenDword(TokenCapabilities).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Report("connect", Try(() =>
        {
            using var client = new TcpClient();
            if (!client.ConnectAsync("127.0.0.1", port).Wait(TimeSpan.FromSeconds(3)))
            {
                throw new TimeoutException();
            }
        }));
        Report("read-user-file", Try(() => File.ReadAllBytes(forbiddenFile)));
        Report("temp-path", Path.GetTempPath());
        Report("env-tmp", Environment.GetEnvironmentVariable("TMP") ?? "(null)");
        Report("write-temp", Try(() =>
        {
            var p = Path.Combine(Path.GetTempPath(), "probe.tmp");
            File.WriteAllText(p, "x");
            File.Delete(p);
        }));
        Report("spawn", Try(() => Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { UseShellExecute = false, CreateNoWindow = true })!.WaitForExit()));
        Console.Out.Flush();
        return 0;
    }

    /// <summary>Allocates and touches memory until it fails.</summary>
    public static int Alloc()
    {
        var blocks = new List<byte[]>();
        try
        {
            while (true)
            {
                var b = new byte[64 * 1024 * 1024];
                Array.Fill(b, (byte)1);
                blocks.Add(b);
            }
        }
        catch (OutOfMemoryException)
        {
            Console.WriteLine($"oom-after-mb={blocks.Count * 64}");
            return 3;
        }
    }

    /// <summary>Allocates and touches native (non-GC) memory until it fails, like a native decoder would.</summary>
    public static unsafe int AllocNative()
    {
        long total = 0;
        try
        {
            while (true)
            {
                // NativeMemory.Alloc throws OutOfMemoryException when the OS refuses the commit.
                var p = (byte*)NativeMemory.Alloc(64 * 1024 * 1024);
                new Span<byte>(p, 64 * 1024 * 1024).Fill(1);
                total += 64 * 1024 * 1024;
            }
        }
        catch (OutOfMemoryException)
        {
            Console.WriteLine($"native-null-after-mb={total / (1024 * 1024)}");
            return 4;
        }
    }

    /// <summary>Burns CPU forever.</summary>
    public static int Spin()
    {
        Console.WriteLine("READY");
        Console.Out.Flush();
        var x = 0UL;
        while (true)
        {
            x = (x * 6364136223846793005UL) + 1;
        }
    }

    private static void Report(string key, string value) => Console.WriteLine($"{key}={value}");

    private static string Try(Action action)
    {
        try
        {
            action();
            return "ok";
        }
        catch (Exception ex)
        {
            return "denied:" + (ex.InnerException ?? ex).GetType().Name;
        }
    }

    private static unsafe uint TokenDword(int infoClass)
    {
        uint value = 0;
        var buffer = stackalloc byte[4096];
        if (!GetTokenInformation(-4, infoClass, buffer, 4096, out _))
        {
            return uint.MaxValue;
        }

        value = *(uint*)buffer; // DWORD, or TOKEN_GROUPS.GroupCount for capabilities
        return value;
    }

    // -4 = GetCurrentProcessToken() pseudo-handle.
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetTokenInformation(nint token, int infoClass, void* info, uint length, out uint returnLength);
}
