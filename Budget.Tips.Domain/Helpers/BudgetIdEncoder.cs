namespace Budget.Tips.Domain.Helpers;

/// <summary>
/// Converts Oracle REQUEST_ID (long / 64-bit) to a deterministic Guid and back.
/// Encoding: id occupies bytes 8-15 of the Guid (big-endian).
/// </summary>
public static class BudgetIdEncoder
{
    public static Guid ToGuid(long requestId) =>
        new(0, 0, 0,
            (byte)(requestId >> 56), (byte)(requestId >> 48),
            (byte)(requestId >> 40), (byte)(requestId >> 32),
            (byte)(requestId >> 24), (byte)(requestId >> 16),
            (byte)(requestId >> 8),  (byte)requestId);

    public static long ToRequestId(Guid guid)
    {
        var b = guid.ToByteArray();
        return ((long)b[8]  << 56) | ((long)b[9]  << 48)
             | ((long)b[10] << 40) | ((long)b[11] << 32)
             | ((long)b[12] << 24) | ((long)b[13] << 16)
             | ((long)b[14] << 8)  |  (long)b[15];
    }
}
