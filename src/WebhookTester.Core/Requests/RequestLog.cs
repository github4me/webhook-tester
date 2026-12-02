namespace WebhookTester.Core.Requests;

/// <summary>
/// Decides which captured requests are kept. Holds the most recent requests up to a
/// count limit and a total body size limit. Not thread-safe: use from one thread.
/// </summary>
public sealed class RequestLog
{
    public const int MaxCount = 1000;
    public const long MaxTotalBodyBytes = 200L * 1024 * 1024;

    private readonly List<CapturedRequest> _items = [];
    private long _totalBodyBytes;

    public IReadOnlyList<CapturedRequest> OldestFirst => _items;

    /// <summary>Adds a request and returns any older requests dropped to stay within the limits, oldest first.</summary>
    public IReadOnlyList<CapturedRequest> Add(CapturedRequest request)
    {
        _items.Add(request);
        _totalBodyBytes += request.Body.Length;

        List<CapturedRequest>? evicted = null;

        // The request just added is never evicted, even if it alone exceeds the size limit.
        while (_items.Count > 1 && (_items.Count > MaxCount || _totalBodyBytes > MaxTotalBodyBytes))
        {
            var oldest = _items[0];
            _items.RemoveAt(0);
            _totalBodyBytes -= oldest.Body.Length;
            (evicted ??= []).Add(oldest);
        }

        return evicted ?? (IReadOnlyList<CapturedRequest>)[];
    }

    public void Clear()
    {
        _items.Clear();
        _totalBodyBytes = 0;
    }
}
