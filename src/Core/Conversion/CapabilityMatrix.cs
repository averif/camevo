using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Conversion;

/// <summary>The single source of truth for what converts to what. Built from converter
/// declarations; the wheel, the docs and the tests all read it.</summary>
public sealed class CapabilityMatrix
{
    private readonly Dictionary<(ImageFormat From, ImageFormat To), (ConversionPair Pair, IConverter Converter)> _pairs;

    private CapabilityMatrix(Dictionary<(ImageFormat, ImageFormat), (ConversionPair, IConverter)> pairs)
    {
        _pairs = pairs;
        Pairs = [.. pairs.Values.Select(v => v.Item1)
            .OrderBy(p => Rank(p.From))
            .ThenBy(p => Rank(p.To))];
        Inputs = [.. Pairs.Select(p => p.From).Distinct()];
        Outputs = [.. Pairs.Select(p => p.To).Distinct().OrderBy(Rank)];
    }

    /// <summary>All declared pairs (enabled and disabled), in canonical order.</summary>
    public IReadOnlyList<ConversionPair> Pairs { get; }

    public IReadOnlyList<ImageFormat> Inputs { get; }

    public IReadOnlyList<ImageFormat> Outputs { get; }

    public int EnabledCount => Pairs.Count(p => p.IsEnabled);

    public static CapabilityMatrix Build(IEnumerable<IConverter> converters)
    {
        ArgumentNullException.ThrowIfNull(converters);
        var map = new Dictionary<(ImageFormat, ImageFormat), (ConversionPair, IConverter)>();
        foreach (var converter in converters)
        {
            foreach (var pair in converter.Pairs)
            {
                if (pair.From == pair.To)
                {
                    throw new InvalidOperationException($"Converter '{converter.Id}' declares identity pair {pair.From}->{pair.To}.");
                }

                if (!map.TryAdd((pair.From, pair.To), (pair, converter)))
                {
                    throw new InvalidOperationException($"Pair {pair.From}->{pair.To} is declared by more than one converter.");
                }
            }
        }

        return new CapabilityMatrix(map);
    }

    public bool IsEnabled(ImageFormat from, ImageFormat to) =>
        _pairs.TryGetValue((from, to), out var v) && v.Pair.IsEnabled;

    /// <summary>True if at least one enabled conversion starts from this format.</summary>
    public bool IsInput(ImageFormat format) => Pairs.Any(p => p.From == format && p.IsEnabled);

    public IConverter? ConverterFor(ImageFormat from, ImageFormat to) =>
        _pairs.TryGetValue((from, to), out var v) && v.Pair.IsEnabled ? v.Converter : null;

    public ConversionPair? Find(ImageFormat from, ImageFormat to) =>
        _pairs.TryGetValue((from, to), out var v) ? v.Pair : null;

    private static int Rank(ImageFormat f)
    {
        var i = -1;
        for (var k = 0; k < ImageFormatInfo.CanonicalOrder.Count; k++)
        {
            if (ImageFormatInfo.CanonicalOrder[k] == f)
            {
                i = k;
                break;
            }
        }

        return i < 0 ? int.MaxValue : i;
    }
}
