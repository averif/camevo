using System.Globalization;

namespace WheelConvt.Core.Pipeline;

/// <summary>One reservation per job. Free batches hold an exclusive lease across processes.
/// Only committed outputs count, so killing the app during a batch may undercount.</summary>
public sealed class MonthlyAllowance(string path, TimeProvider clock) : IAllowanceGate, IDisposable
{
    public const int Limit = 30;
    private readonly object _sync = new();
    private FileStream? _lease;
    private int _month;
    private int _used;
    private int _pending;
    private bool _pro;
    private bool _active;

    public bool IsPro { get; set; }
    public bool StorageError { get; private set; }

    public int? Remaining()
    {
        lock (_sync)
        {
            if (_active)
            {
                return StorageError || _pro ? null : Limit - _used - _pending;
            }
            using var lease = Read();
            return lease == null ? null : Limit - _used;
        }
    }

    private FileStream? Read()
    {
        FileStream? lease = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            lease = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var now = clock.GetUtcNow();
            _month = now.Year * 100 + now.Month;
            _used = 0;
            if (File.Exists(path))
            {
                var fields = File.ReadAllText(path).Split(',');
                if (fields.Length != 2 ||
                    !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int month) ||
                    !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int used) ||
                    month < 101 || month % 100 is < 1 or > 12 || used > Limit)
                {
                    throw new IOException("Invalid allowance data.");
                }
                if (month >= _month)
                {
                    _month = month;
                    _used = used;
                }
            }
            StorageError = false;
            return lease;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            lease?.Dispose();
            StorageError = true;
            return null;
        }
    }

    public void BeginBatch()
    {
        lock (_sync)
        {
            if (_active)
            {
                throw new InvalidOperationException();
            }
            _pro = IsPro;
            StorageError = false;
            _lease = _pro ? null : Read();
            _pending = 0;
            _active = true;
        }
    }

    public ValueTask<bool> TryConsumeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (!_active || _pro)
            {
                return ValueTask.FromResult(_active);
            }
            if (_lease == null || _used + _pending >= Limit)
            {
                return ValueTask.FromResult(false);
            }
            _pending++;
            return ValueTask.FromResult(true);
        }
    }

    public void Finish(BatchSummary summary)
    {
        lock (_sync)
        {
            try
            {
                int count = summary.Created.Select(f => f.Index).Distinct().Count();
                if (_lease != null && count > 0)
                {
                    var temp = path + ".tmp";
                    File.WriteAllText(temp, FormattableString.Invariant($"{_month},{_used + Math.Min(count, _pending)}"));
                    File.Move(temp, path, true);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                StorageError = true;
            }
            finally
            {
                EndBatch();
            }
        }
    }

    public void EndBatch()
    {
        lock (_sync)
        {
            _lease?.Dispose();
            _lease = null;
            _active = false;
        }
    }

    public void Dispose() => EndBatch();
}
