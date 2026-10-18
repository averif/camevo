namespace WheelConvt.Core.Output;

public interface ISafeOutputFile : IDisposable
{
    /// <summary>Write the converted bytes here.</summary>
    Stream Stream { get; }

    /// <summary>Flushes, then claims the first free name from <paramref name="candidates"/> atomically
    /// (rename without replace) and returns it. Throws <see cref="Conversion.ConversionException"/> with
    /// <see cref="Conversion.ConversionErrorCode.CannotWriteOutput"/> if no name can be claimed.</summary>
    string Commit(IEnumerable<string> candidates);
}

public interface IOutputFileFactory
{
    /// <summary>Creates a hidden temp file in <paramref name="directory"/> that Windows deletes
    /// automatically if we crash or are killed before <see cref="ISafeOutputFile.Commit"/>.</summary>
    ISafeOutputFile Create(string directory);
}
