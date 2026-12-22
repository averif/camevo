using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using SharpCompress.Readers.Rar;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Worker;

internal sealed record Part(string Name, byte[] Bytes);

internal static class Archives
{
    internal static byte[] Read(Stream stream, int limit)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[65536];
        int n;
        while ((n = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + n > limit)
            {
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }

            buffer.Write(chunk, 0, n);
        }

        return buffer.ToArray();
    }

    internal static bool IsTar(ReadOnlySpan<byte> data) =>
        data.Length >= 512 && data.Slice(257, 5).SequenceEqual("ustar"u8);

    internal static List<Part> Unpack(byte[] data, DataFormat type)
    {
        var parts = new List<Part>();
        int remaining = DataFormats.MaxInput, count = 0;
        void Entry(string? key, long size, Stream content)
        {
            if (size < 0 || size > remaining || ++count > DataFormats.MaxEntries)
            {
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }

            var name = ArchiveNames.Validate(key);
            var bytes = Read(content, remaining);
            if (size != bytes.Length)
            {
                throw new ConversionException(ConversionErrorCode.Truncated);
            }

            remaining -= bytes.Length;
            parts.Add(new Part(name, bytes));
        }

        using var source = new MemoryStream(data, false);
        switch (type)
        {
            case DataFormat.Zip:
                using (var zip = new ZipArchive(source))
                {
                    if (zip.Entries.Count > DataFormats.MaxEntries)
                    {
                        throw new ConversionException(ConversionErrorCode.TooLarge);
                    }

                    foreach (var entry in zip.Entries)
                    {
                        if ((entry.ExternalAttributes >> 16 & 0xf000) == 0xa000 || entry.IsEncrypted)
                        {
                            throw new ConversionException(ConversionErrorCode.UnsafeArchive);
                        }

                        if (entry.FullName.EndsWith('/'))
                        {
                            continue;
                        }

                        using var content = entry.Open();
                        Entry(entry.FullName, entry.Length, content);
                    }
                }

                break;
            case DataFormat.Tar:
                using (var tar = new TarReader(source))
                {
                    while (tar.GetNextEntry() is { } item)
                    {
                        if (item.EntryType == TarEntryType.Directory)
                        {
                            continue;
                        }

                        if (item.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                        {
                            throw new ConversionException(ConversionErrorCode.UnsafeArchive);
                        }

                        var key = item.Name.StartsWith("./", StringComparison.Ordinal) ? item.Name[2..] : item.Name;
                        Entry(key, item.Length, item.DataStream ?? Stream.Null);
                    }
                }

                break;
            case DataFormat.Rar:
                using (var rar = RarReader.OpenReader(source))
                {
                    while (rar.MoveToNextEntry())
                    {
                        var entry = rar.Entry;
                        if (entry.IsEncrypted || entry.LinkTarget is not null || entry.IsSplitAfter)
                        {
                            throw new ConversionException(ConversionErrorCode.UnsafeArchive);
                        }

                        if (!entry.IsDirectory)
                        {
                            using var content = rar.OpenEntryStream();
                            Entry(entry.Key, entry.Size, content);
                        }
                    }
                }

                break;
            case DataFormat.Gzip:
                using (var gzip = new GZipStream(source, CompressionMode.Decompress))
                {
                    var bytes = Read(gzip, remaining);
                    if (IsTar(bytes))
                    {
                        return Unpack(bytes, DataFormat.Tar);
                    }

                    parts.Add(new Part("content", bytes));
                }

                break;
            default:
                throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        return parts.Count == 0 ? throw new ConversionException(ConversionErrorCode.UnsupportedFormat) : parts;
    }

    internal static byte[] Pack(List<Part> parts, DataFormat type, bool extract = false)
    {
        using var result = new MemoryStream();
        if (extract)
        {
            using var writer = new BinaryWriter(result, Encoding.UTF8, true);
            writer.Write(parts.Count);
            foreach (var part in parts)
            {
                var name = Encoding.UTF8.GetBytes(part.Name);
                writer.Write(name.Length);
                writer.Write(name);
                writer.Write(part.Bytes.Length);
                writer.Write(part.Bytes);
            }
        }
        else if (type == DataFormat.Zip)
        {
            using var zip = new ZipArchive(result, ZipArchiveMode.Create, true);
            foreach (var part in parts)
            {
                using var stream = zip.CreateEntry(part.Name, part.Name == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Fastest).Open();
                stream.Write(part.Bytes);
            }
        }
        else
        {
            using var gzip = type == DataFormat.Gzip ? new GZipStream(result, CompressionLevel.Fastest, true) : null;
            using var tar = new TarWriter((Stream?)gzip ?? result, leaveOpen: true);
            foreach (var part in parts)
            {
                using var content = new MemoryStream(part.Bytes, false);
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, part.Name) { DataStream = content });
            }
        }

        return result.ToArray();
    }
}
