using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace WinMon.Contracts.Ipc;

public static class PipeFraming
{
    private const int MaxFrameBytes = 16 * 1024 * 1024;

    public static async Task WriteMessageAsync<T>(
        Stream stream,
        T value,
        JsonTypeInfo<T> typeInfo,
        CancellationToken ct = default)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<T?> ReadMessageAsync<T>(
        Stream stream,
        JsonTypeInfo<T> typeInfo,
        CancellationToken ct = default)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false))
        {
            return default;
        }

        var len = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (len <= 0 || len > MaxFrameBytes)
        {
            throw new InvalidDataException($"Invalid IPC frame length: {len}");
        }

        var payload = new byte[len];
        if (!await ReadExactAsync(stream, payload, ct).ConfigureAwait(false))
        {
            throw new EndOfStreamException("Unexpected EOF while reading IPC frame payload.");
        }

        return JsonSerializer.Deserialize(payload, typeInfo);
    }

    public static async Task<IpcResponse> SendRequestAsync(
        string pipeName,
        IpcRequest request,
        int connectTimeoutMs = IpcConstants.PipeConnectTimeoutMs,
        CancellationToken ct = default)
    {
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(connectTimeoutMs, ct).ConfigureAwait(false);
        await WriteMessageAsync(client, request, WinMonJsonContext.Default.IpcRequest, ct).ConfigureAwait(false);
        var resp = await ReadMessageAsync(client, WinMonJsonContext.Default.IpcResponse, ct).ConfigureAwait(false);
        return resp ?? IpcResponse.Fail("Empty response from pipe.");
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return offset == 0 ? false : throw new EndOfStreamException();
            }
            offset += read;
        }
        return true;
    }
}
