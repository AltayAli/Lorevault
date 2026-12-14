using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;

namespace Lorevault.Features.Chat.Conversations;

/// <summary>
/// Keyset position in the conversation list: the last row of a page, as read back from the database (µs precision,
/// so the next page's <c>(updated_at, id) &lt; cursor</c> neither repeats nor skips that row).
/// </summary>
internal readonly record struct ConversationCursor(DateTimeOffset UpdatedAt, Guid Id)
{
    private const int TicksBytes = sizeof(long);
    private const int IdBytes = 16;
    private const int Length = TicksBytes + IdBytes;

    // Far outside any real updated_at, but clear of DateTimeOffset.Min/MaxValue (which Npgsql maps to -infinity/infinity).
    private static readonly long MinTicks = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero).UtcTicks;
    private static readonly long MaxTicks = new DateTimeOffset(3000, 1, 1, 0, 0, 0, TimeSpan.Zero).UtcTicks;

    public string Encode()
    {
        Span<byte> bytes = stackalloc byte[Length];
        BinaryPrimitives.WriteInt64BigEndian(bytes, UpdatedAt.UtcTicks);
        Id.TryWriteBytes(bytes[TicksBytes..], bigEndian: true, out _);
        return Base64Url.EncodeToString(bytes);
    }

    /// <summary>Rejects anything that is not exactly what <see cref="Encode"/> produces.</summary>
    public static bool TryDecode(string? value, [NotNullWhen(true)] out ConversationCursor? cursor)
    {
        cursor = null;
        if (string.IsNullOrEmpty(value) || value.Length > Base64Url.GetEncodedLength(Length))
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[Length];
        // The OperationStatus overload reports bad input; TryDecodeFromChars throws FormatException on it.
        var status = Base64Url.DecodeFromChars(value, bytes, out var consumed, out var written);
        if (status != OperationStatus.Done || consumed != value.Length || written != Length)
        {
            return false;
        }

        var ticks = BinaryPrimitives.ReadInt64BigEndian(bytes);
        if (ticks < MinTicks || ticks > MaxTicks)
        {
            return false;
        }

        cursor = new ConversationCursor(new DateTimeOffset(ticks, TimeSpan.Zero), new Guid(bytes[TicksBytes..], bigEndian: true));
        return true;
    }
}
