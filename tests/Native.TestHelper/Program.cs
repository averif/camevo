using WheelConvt.Core.Output;
using WheelConvt.Native.Files;
using WheelConvt.Native.TestHelper;

// Test-only child process. Usage:
//   write-then-hang <directory>   create a safe output file, write 4 MB, print READY, hang until killed
//   write-then-throw <directory>  same, then crash with an unhandled exception
//   probe <forbidden file> <port>  (run inside the sandbox) report what the process may do
//   alloc                          (inside the sandbox) allocate until memory runs out
//   spin                           (inside the sandbox) burn CPU forever
//   hold-hotkey <Ctrl+Alt+F23>     register a global hotkey, print REGISTERED (or the status), hang until killed
switch (args.FirstOrDefault())
{
    case "probe-hang":
        Thread.Sleep(Timeout.Infinite);
        return 0;
    case "probe-flood":
        Console.OpenStandardOutput().Write(new byte[WheelConvt.Core.Formats.MediaInfo.MaxReportBytes + 1]);
        Thread.Sleep(Timeout.Infinite);
        return 0;
    case "probe-failure":
        Console.WriteLine("""{"streams":[{"index":0,"codec_type":"audio","codec_name":"mp3"}]}""");
        return 1;
    case "hold-hotkey" when args.Length == 2 && WheelConvt.Core.Interaction.Hotkey.TryParse(args[1], out var hotkey):
        var held = WheelConvt.Native.Shell.GlobalHotkey.Register(hotkey, static () => { });
        Console.WriteLine(held.Status == WheelConvt.Native.Shell.HotkeyRegistration.Registered ? "REGISTERED" : held.Status.ToString());
        Console.Out.Flush();
        Thread.Sleep(Timeout.Infinite);
        return 0;
    case "probe" when args.Length == 3:
        return SandboxProbe.Run(args[1], int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture));
    case "alloc":
        return SandboxProbe.Alloc();
    case "alloc-native":
        return SandboxProbe.AllocNative();
    case "spin":
        return SandboxProbe.Spin();
}

if (args.Length != 2)
{
    Console.Error.WriteLine("usage: <mode> <directory>");
    return 2;
}

var output = new SafeOutputFileFactory().Create(args[1]);
var block = new byte[1024 * 1024];
Array.Fill(block, (byte)0xAB);
for (var i = 0; i < 4; i++)
{
    output.Stream.Write(block);
}

output.Stream.Flush();
Console.WriteLine("READY");
Console.Out.Flush();

switch (args[0])
{
    case "write-then-hang":
        Thread.Sleep(Timeout.Infinite);
        return 0;
    case "write-then-throw":
        throw new InvalidOperationException("Simulated crash in the middle of a conversion.");
    default:
        return 2;
}
