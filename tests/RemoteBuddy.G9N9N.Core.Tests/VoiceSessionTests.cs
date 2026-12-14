using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.Core.Tests;

public sealed class VoiceSessionTests
{
    [Fact]
    public void AudioStartTransitionsToStreamingAndCapturesSession()
    {
        var session = new AtvvVoiceSession();
        session.MarkOpenRequested();
        Assert.Equal(VoiceSessionState.Opening, session.State);

        Assert.True(session.HandleControl([0x04, 0x01, 0x02, 0x42]));
        Assert.Equal(VoiceSessionState.Streaming, session.State);
        Assert.Equal((byte)0x42, session.SessionId);
    }


    [Fact]
    public void CapturesAudioStartInteractionCodecAndSessionId()
    {
        var session = new AtvvVoiceSession();
        session.HandleControl([0x0B, 0x01, 0x00, 0x02, 0x03, 0x00, 0x78]);
        session.MarkOpenRequested();

        Assert.True(session.HandleControl([0x04, 0x03, 0x02, 0x21]));
        Assert.Equal((byte)0x03, session.Interaction);
        Assert.Equal((byte)0x02, session.Codec);
        Assert.Equal((byte)0x21, session.SessionId);
    }

    [Fact]
    public void RejectsAudioStartCodecThatWasNotNegotiated()
    {
        var session = new AtvvVoiceSession();
        session.HandleControl([0x0B, 0x01, 0x00, 0x01, 0x03, 0x00, 0x78]);
        session.MarkOpenRequested();

        Assert.True(session.HandleControl([0x04, 0x01, 0x02, 0x21]));
        Assert.Equal(VoiceSessionState.Faulted, session.State);
    }

    [Fact]
    public void AudioStopReturnsToIdle()
    {
        var session = new AtvvVoiceSession();
        session.MarkOpenRequested();
        session.HandleControl([0x04, 0x01, 0x02, 0x42]);
        Assert.True(session.HandleControl([0x00]));
        Assert.Equal(VoiceSessionState.Idle, session.State);
        Assert.Null(session.SessionId);
    }

    [Fact]
    public void CloseRequiresSessionId()
    {
        var session = new AtvvVoiceSession();
        session.MarkOpenRequested();
        Assert.Throws<InvalidOperationException>(() => session.BuildCloseCommand());
    }

    [Fact]
    public void ButtonMapContainsAllSeventeenKnownIndices()
    {
        Assert.Equal(17, G9N9NButtonMap.ByIndex.Count);
        Assert.Equal("Home", G9N9NButtonMap.ByIndex[0x0A].Name);
    }
}
