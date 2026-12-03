namespace OnePdf.Html;

/// <summary>
/// Limits how many pixels of pictures are being decoded and re-encoded at once. Pages convert in parallel, and a page with a large picture holds
/// the decoded samples, a converted copy, the pixel buffer and the encoder's working memory for it at the same time, some thirty times the size of its
/// pixels; four such pages at once took more than a gigabyte. A picture that does not fit waits for the others to finish, and one larger than the
/// whole budget runs alone. The order in which pictures are done changes no output: each is converted the same way whatever runs beside it.
/// </summary>
internal sealed class ImageBudget(long capacity)
{
    private readonly object _lock = new();
    private long _used;

    /// <summary>Waits until <paramref name="pixels"/> more pixels fit (or nothing else is running) and takes them; dispose the lease to give them back.</summary>
    /// <exception cref="OperationCanceledException">The token was cancelled while waiting.</exception>
    internal Lease Enter(long pixels, CancellationToken cancellationToken)
    {
        long weight = Math.Clamp(pixels, 1, capacity);
        lock (_lock)
        {
            while (_used > 0 && _used + weight > capacity)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Monitor.Wait(_lock, 50);
            }

            _used += weight;
        }

        return new Lease(this, weight);
    }

    private void Leave(long weight)
    {
        lock (_lock)
        {
            _used -= weight;
            Monitor.PulseAll(_lock);
        }
    }

    internal readonly struct Lease(ImageBudget owner, long weight) : IDisposable
    {
        public void Dispose() => owner?.Leave(weight);
    }
}
