namespace RemoteBuddy.G9N9N.Core.Audio;

/// <summary>Receives decoded PCM samples. Implementations may write WAV or stream to an approved audio endpoint.</summary>
public interface IAudioOutputSink : IAsyncDisposable
{
    ValueTask WriteAsync(ReadOnlyMemory<short> samples, CancellationToken cancellationToken = default);
    ValueTask CompleteAsync(CancellationToken cancellationToken = default);
}
