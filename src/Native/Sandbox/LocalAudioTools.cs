using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WheelConvt.Core.Pipeline;

namespace WheelConvt.Native.Sandbox;

/// <summary>Opt-in local runtime. Keep both verified executables open without write/delete sharing.</summary>
public sealed class LocalAudioTools : IDisposable
{
    private readonly FileStream _probe;
    private readonly FileStream _encoder;

    private LocalAudioTools(FileStream probe, FileStream encoder, SandboxedAudioConverter converter)
    {
        _probe = probe;
        _encoder = encoder;
        Converter = converter;
    }

    public SandboxedAudioConverter Converter { get; }

    /// <summary>Uses the locked tools for local engine calls. Keep this runtime open until conversion finishes.</summary>
    public SandboxedVideoConverter CreateVideoConverter(IAllowanceGate gate)
    {
        ObjectDisposedException.ThrowIf(!_encoder.CanRead, this);
        return new SandboxedVideoConverter(Path.GetDirectoryName(_encoder.Name)!, gate);
    }

    public static LocalAudioTools Open(string directory)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64 || !Path.IsPathFullyQualified(directory) || new Uri(directory).IsUnc)
        {
            throw new NotSupportedException("Expected a local x64 tools directory.");
        }

        var folder = new DirectoryInfo(directory);
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || folder.EnumerateFileSystemInfos().Count() != 2)
        {
            throw new InvalidDataException("Use a dedicated folder for the two media tools.");
        }

        using var pending = new PendingFiles();
        var probe = pending.Verify(directory, "ffprobe.exe", "15BEC270232D737853F3C87667649FA744E7EA6E540F9F7809DBAB6F9264254E");
        var encoder = pending.Verify(directory, "ffmpeg.exe", "61A0111A02BC5F33E3168098B0CBD96DFFC9C612D928F4D81496C0C78983EE10");
        var runtime = new LocalAudioTools(probe, encoder, new SandboxedAudioConverter(directory, AlwaysAllowGate.Instance));
        pending.Files.Clear();
        return runtime;
    }

    private sealed class PendingFiles : IDisposable
    {
        public List<FileStream> Files { get; } = [];

        public FileStream Verify(string directory, string name, string expected)
        {
            var path = Path.Combine(directory, name);
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException("Media tool links are unsupported.");
            }

            var file = File.OpenRead(path);
            Files.Add(file);
            if (Convert.ToHexString(SHA256.HashData(file)) != expected)
            {
                throw new InvalidDataException("Unexpected media tool checksum.");
            }

            return file;
        }

        public void Dispose() => Files.ForEach(file => file.Dispose());
    }

    public void Dispose()
    {
        _encoder.Dispose();
        _probe.Dispose();
    }
}
