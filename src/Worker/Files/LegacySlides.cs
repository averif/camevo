using System.Text;
using OpenMcdf;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using static WheelConvt.Worker.Packages;

namespace WheelConvt.Worker;

// MS-PPT 2.3. Follow the current edit's persist map rather than scanning old
// revisions, notes or deleted slides for arbitrary strings.
internal sealed class LegacySlides(byte[] data)
{
    private readonly record struct Record(int Type, int Flags, int Start, int End);
    private int _records;
    private int Int(int p) => BitConverter.ToInt32(data, p);

    private Record At(int p)
    {
        Limit(++_records > 300000);
        var length = Int(p + 4);
        if (length < 0 || length > data.Length - p - 8)
        {
            throw new InvalidDataException();
        }

        return new Record(BitConverter.ToUInt16(data, p + 2), BitConverter.ToUInt16(data, p), p + 8, p + 8 + length);
    }

    private IEnumerable<Record> Children(Record r)
    {
        for (int p = r.Start; p + 8 <= r.End;)
        {
            var child = At(p);
            if (child.End > r.End)
            {
                throw new InvalidDataException();
            }

            yield return child;
            p = child.End;
        }
    }

    private void Text(Record r, List<string> lines, int depth = 0)
    {
        Limit(depth > 32);
        if (r.Type is 4000 or 4008)
        {
            Limit(r.End - r.Start > 200000);
            lines.Add((r.Type == 4000 ? Encoding.Unicode : Encoding.Latin1).GetString(data, r.Start, r.End - r.Start).TrimEnd('\0'));
        }
        else if ((r.Flags & 15) == 15 || r.Type == 0xf00d)
        {
            foreach (var child in Children(r))
            {
                Text(child, lines, depth + 1);
            }
        }
    }

    private List<string> Slides(int offset)
    {
        var map = new Dictionary<int, int>();
        int doc = 0;
        var visited = new HashSet<int>();
        while (offset != 0)
        {
            if (!visited.Add(offset))
            {
                throw new InvalidDataException();
            }

            var edit = At(offset);
            if (edit.Type != 4085 || edit.End - edit.Start < 28)
            {
                throw new InvalidDataException();
            }

            if (doc == 0)
            {
                doc = Int(edit.Start + 16);
            }

            var directory = At(Int(edit.Start + 12));
            if (directory.Type != 6002)
            {
                throw new InvalidDataException();
            }

            for (var p = directory.Start; p < directory.End;)
            {
                var entry = Int(p);
                p += 4;
                int count = entry >>> 20;
                Limit(count == 0 || p + count * 4 > directory.End || map.Count > 100000);
                for (int i = 0; i < count; i++, p += 4)
                {
                    map.TryAdd((entry & 0xfffff) + i, Int(p));
                }
            }
            offset = Int(edit.Start + 8);
        }
        var list = Children(At(map[doc])).First(r => r.Type == 4080 && (r.Flags >> 4) == 0);
        var slides = new List<string>();
        var lines = new List<string>();
        var id = 0;
        void Finish()
        {
            if (id == 0)
            {
                return;
            }

            Limit(slides.Count >= DataFormats.MaxEntries);
            var slide = At(map[id]);
            if (slide.Type != 1006)
            {
                throw new InvalidDataException();
            }

            Text(slide, lines);
            slides.Add(string.Join("\n", lines));
            lines.Clear();
        }
        foreach (var item in Children(list))
        {
            if (item.Type == 1011)
            {
                Finish();
                id = Int(item.Start);
            }
            else if (item.Type is 4000 or 4008)
            {
                Text(item, lines);
            }
        }
        Finish();
        if (slides.All(string.IsNullOrWhiteSpace))
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        return slides;
    }

    internal static List<string> Read(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using var root = RootStorage.Open(input);
        using var current = root.OpenStream("Current User");
        var head = Archives.Read(current, 4096);
        if (BitConverter.ToUInt32(head, 12) != 0xe391c05f)
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        using var doc = root.OpenStream("PowerPoint Document");
        return new LegacySlides(Archives.Read(doc, DataFormats.MaxInput)).Slides(BitConverter.ToInt32(head, 16));
    }
}
