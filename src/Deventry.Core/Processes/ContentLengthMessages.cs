using System.Globalization;
using System.Text;

namespace Deventry.Core.Processes;

/// <summary>Copilot's SDK uses Content-Length-prefixed UTF-8 JSON, unlike the line-based ACP used by its tabs.</summary>
public static class ContentLengthMessages
{
    public static async ValueTask WriteAsync(Stream stream, string message, CancellationToken token = default)
    {
        var body = Encoding.UTF8.GetBytes(message);
        var header = FormattableString.Invariant($"Content-Length: {body.Length}\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header), token).ConfigureAwait(false);
        await stream.WriteAsync(body, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    public static async ValueTask<string?> ReadAsync(Stream bufferedStream, CancellationToken token = default)
    {
        var header = new byte[4096];
        var used = 0;
        do
        {
            if (used == header.Length)
            {
                throw new InvalidDataException("Oversized message header.");
            }
            if (await bufferedStream.ReadAsync(header.AsMemory(used, 1), token).ConfigureAwait(false) == 0)
            {
                return used == 0 ? null : throw new EndOfStreamException("Incomplete message header.");
            }
            used++;
        } while (!header.AsSpan(0, used).EndsWith("\r\n\r\n"u8));

        var length = Encoding.ASCII.GetString(header, 0, used).Split("\r\n")
            .FirstOrDefault(h => h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        if (length is null || !int.TryParse(length.AsSpan("Content-Length:".Length).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var size)
            || size is < 1 or > 16 * 1024 * 1024)
        {
            throw new InvalidDataException("Invalid Content-Length.");
        }
        var body = new byte[size];
        await bufferedStream.ReadExactlyAsync(body, token).ConfigureAwait(false);
        return Encoding.UTF8.GetString(body);
    }
}
