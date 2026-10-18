using WheelConvt.Native.Files;

// Test-only child process. Usage:
//   write-then-hang <directory>   create a safe output file, write 4 MB, print READY, hang until killed
//   write-then-throw <directory>  same, then crash with an unhandled exception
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
