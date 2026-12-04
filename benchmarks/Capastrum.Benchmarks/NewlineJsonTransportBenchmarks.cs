using System.Text.Json;
using BenchmarkDotNet.Attributes;
using Capastrum.JsonRpc;
using Capastrum.JsonRpc.Serialization;
using Capastrum.JsonRpc.Transports;

namespace Capastrum.Benchmarks;

/// <summary>
/// Measures serialization allocations on the newline-delimited stdio transport.
/// </summary>
[MemoryDiagnoser]
public class NewlineJsonTransportBenchmarks : IAsyncDisposable
{
    private readonly JsonRpcRequest _request = new()
    {
        Id = new JsonRpcId(1),
        Method = "tools/call",
        Params = JsonSerializer.SerializeToElement(
            new { name = "echo", arguments = new { value = 42 } }),
    };

    private NewlineJsonTransport? _transport;

    /// <summary>Creates the transport used by every iteration.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _transport = new NewlineJsonTransport(new MemoryStream(), new NullStream());
    }

    /// <summary>Disposes the transport.</summary>
    [GlobalCleanup]
    public async Task Cleanup()
    {
        if (_transport is not null)
        {
            await _transport.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_transport is not null)
        {
            await _transport.DisposeAsync().ConfigureAwait(false);
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>Serializes an envelope into a new byte array.</summary>
    [Benchmark(Baseline = true)]
    public byte[] SerializeEnvelope() =>
        JsonSerializer.SerializeToUtf8Bytes<JsonRpcMessage>(
            _request,
            JsonRpcJsonContext.Default.JsonRpcMessage);

    /// <summary>Serializes and writes an envelope through the newline transport.</summary>
    [Benchmark]
    public ValueTask SendEnvelope() => _transport!.SendAsync(_request);

    private sealed class NullStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }
}
