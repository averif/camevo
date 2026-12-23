using System.Buffers.Binary;
using WheelConvt.App.Logging;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Native.Sandbox;

namespace WheelConvt.App;

/// <summary>
/// <c>WheelConvt.exe --self-test</c>: proves on a fresh install that the sandboxed worker starts and
/// converts and resizes. Media previews also transcode synthetic audio and video in a temporary folder. Writes PASS/FAIL to the
/// log and returns it as the exit code (0 = pass).
/// </summary>
internal static class SelfTest
{
    // A valid 1×1 red PNG.
    private static readonly byte[] TinyPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
        0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41, 0x54, 0x08, 0xD7, 0x63, 0xF8, 0xCF, 0xC0, 0x00,
        0x00, 0x03, 0x01, 0x01, 0x00, 0x18, 0xDD, 0x8D, 0xB0, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E,
        0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    public static async Task<bool> RunAsync(AppLog log, string workerPath, bool requireMedia, CancellationToken cancellationToken)
    {
        try
        {
            using var pool = new SandboxedWorkerPool(new WorkerPoolOptions { WorkerPath = workerPath, MaxWorkers = 1 });
            var jpg = await ConvertAsync(pool, ImageFormat.Jpeg, cancellationToken);
            var pdf = await ConvertAsync(pool, ImageFormat.Pdf, cancellationToken);
            var resized = await CheckResizeAsync(pool, cancellationToken);
            using var caption = new MemoryStream("1\n00:00:00,000 --> 00:00:01,000\nTest\n"u8.ToArray());
            var vtt = await pool.RunDataAsync(new DataJob(DataFormat.Srt, DataFormat.Vtt), caption, cancellationToken);
            using var sourcePdf = new MemoryStream(pdf, false);
            var deck = await pool.RunDataAsync(new DataJob(DataFormat.Pdf, DataFormat.Pptx), sourcePdf, cancellationToken);
            using var presentation = new MemoryStream(deck, false);
            var slidePdf = await pool.RunDataAsync(new DataJob(DataFormat.Pptx, DataFormat.Pdf), presentation, cancellationToken);
            using var sheet = new MemoryStream("Name,Value\nSample,123"u8.ToArray());
            var textPdf = await pool.RunDataAsync(new DataJob(DataFormat.Csv, DataFormat.Pdf), sheet, cancellationToken);
            using var textSource = new MemoryStream(textPdf, false);
            var text = await pool.RunDataAsync(new DataJob(DataFormat.Pdf, DataFormat.Txt), textSource, cancellationToken);
            var ok = slidePdf.AsSpan().StartsWith("%PDF-"u8) && text.AsSpan().IndexOf("Sample"u8) >= 0 &&
                vtt.AsSpan().StartsWith("WEBVTT"u8) && resized && FormatDetector.Detect(jpg).Format == ImageFormat.Jpeg && pdf.AsSpan().StartsWith("%PDF-"u8);
            if (AppHost.PackagedMediaDirectory is { } directory)
            {
                ok = ok && await CheckMediaAsync(directory, cancellationToken);
            }
            else if (requireMedia)
            {
                ok = false;
            }

            log.Info($"self-test: {(ok ? "PASS" : "FAIL (unexpected output)")}; {Environment.OSVersion.VersionString}; {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
            return ok;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.Error("self-test: FAIL " + AppLog.Describe(ex));
            return false;
        }
    }

    private static async Task<bool> CheckMediaAsync(string directory, CancellationToken ct)
    {
        using var tools = LocalAudioTools.Open(directory);
        var video = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
        var progress = new Progress<ConversionProgress>();
        var temp = Directory.CreateTempSubdirectory("WheelConvt-test-");
        var wave = Path.Combine(temp.FullName, "sample.wav");
        var gif = Path.Combine(temp.FullName, "frame.gif");
        var created = new List<string>();
        try
        {
            // One second of unsigned 8-bit mono PCM at 8 kHz.
            using (var writer = new BinaryWriter(File.Open(wave, FileMode.CreateNew, FileAccess.Write)))
            {
                created.Add(wave);
                writer.Write("RIFF"u8);
                writer.Write(8036);
                writer.Write("WAVEfmt "u8);
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(8000);
                writer.Write(8000);
                writer.Write((short)1);
                writer.Write((short)8);
                writer.Write("data"u8);
                writer.Write(8000);
                writer.Write(new byte[8000]);
            }

            // A single pixel on a 64×48 GIF canvas.
            using (var file = File.Open(gif, FileMode.CreateNew, FileAccess.Write))
            {
                created.Add(gif);
                file.Write(Convert.FromHexString("47494638396140003000800000000000ffffff2c00000000010001000002024401003b"));
            }

            var flac = await tools.Converter.ConvertFileAsync(wave, AudioFormat.Flac, progress, ct);
            created.Add(flac);
            var mp4 = await video.ConvertFileAsync(gif, VideoFormat.Mp4, progress, ct);
            created.Add(mp4);
            using var audio = SourceFile.OpenRead(flac);
            using var movie = SourceFile.OpenRead(mp4);
            var sound = await tools.Converter.Probe.ProbeAsync(audio, ct);
            var picture = await tools.Converter.Probe.ProbeAsync(movie, ct);
            return sound.Streams is [{ Kind: MediaStreamKind.Audio, Codec: "flac" }] &&
                picture.Streams is [{ Kind: MediaStreamKind.Video, Codec: "h264", Width: 64, Height: 48 }];
        }
        finally
        {
            foreach (var path in created)
            {
                File.Delete(path);
            }

            temp.Delete();
        }
    }

    private static async Task<bool> CheckResizeAsync(IToolRunner runner, CancellationToken ct)
    {
        using var input = new MemoryStream(TinyPng, writable: false);
        using var output = new MemoryStream();
        var job = new ToolJob(ResizeParameters.Exact(2, 3), [ImageFormat.Png], ConversionOptions.Default);
        var result = await runner.RunAsync(job, [input], output, new Progress<ConversionProgress>(), ct);

        // Check the PNG header only. Pixel decoding stays inside the sandbox.
        var png = output.ToArray();
        return result.Skipped is null && png.Length >= 33 &&
            FormatDetector.Detect(png).Format == ImageFormat.Png &&
            png.AsSpan(12, 4).SequenceEqual("IHDR"u8) &&
            BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)) == 2 &&
            BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20)) == 3;
    }

    private static async Task<byte[]> ConvertAsync(IConversionRunner runner, ImageFormat to, CancellationToken ct)
    {
        using var input = new MemoryStream(TinyPng, writable: false);
        using var output = new MemoryStream();
        await runner.RunAsync(new ConversionJob(ImageFormat.Png, to, ConversionOptions.Default), input, output, new Progress<ConversionProgress>(), ct);
        return output.ToArray();
    }
}
