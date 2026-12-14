namespace RemoteBuddy.G9N9N.Core.Protocols;

public enum VoiceSessionState
{
    Idle,
    Opening,
    Streaming,
    Stopping,
    Faulted
}

/// <summary>Small deterministic ATVV session state machine; transport and packet framing remain separate.</summary>
public sealed class AtvvVoiceSession
{
    private int _state;
    public VoiceSessionState State => (VoiceSessionState)Volatile.Read(ref _state);
    public AtvvCapabilities? Capabilities { get; private set; }
    public byte? SessionId { get; private set; }
    public byte? Interaction { get; private set; }
    public byte? Codec { get; private set; }
    public event EventHandler<VoiceSessionState>? StateChanged;
    public event EventHandler<byte[]>? AudioPacketReceived;
    public event EventHandler<string>? Diagnostic;

    public void BeginOpen()
    {
        if (State is VoiceSessionState.Opening or VoiceSessionState.Streaming)
            throw new InvalidOperationException("A voice session is already active.");
        SessionId = null;
        Interaction = null;
        Codec = null;
        SetState(VoiceSessionState.Opening);
    }

    public bool HandleControl(ReadOnlySpan<byte> packet)
    {
        if (packet.IsEmpty) return false;

        if (AtvvProtocol.TryParseAudioStart(packet, out byte interaction, out byte codec, out byte sessionId))
        {
            if (!AtvvProtocol.IsSupportedAudioStartCodec(codec, Capabilities))
            {
                Diagnostic?.Invoke(this, $"AudioStart codec 0x{codec:X2} is not supported by the negotiated capabilities.");
                SetState(VoiceSessionState.Faulted);
                return true;
            }

            Interaction = interaction;
            Codec = codec;
            SessionId = packet.Length >= 4 ? sessionId : null;
            SetState(VoiceSessionState.Streaming);
            Diagnostic?.Invoke(this, SessionId.HasValue
                ? $"AudioStart accepted; interaction=0x{interaction:X2}, codec=0x{codec:X2}, session={SessionId.Value:X2}."
                : $"Legacy AudioStart accepted; interaction=0x{interaction:X2}, codec=0x{codec:X2}, no session ID.");
            return true;
        }

        if (packet[0] == AtvvProtocol.AudioStop)
        {
            SessionId = null;
            Interaction = null;
            Codec = null;
            SetState(VoiceSessionState.Idle);
            Diagnostic?.Invoke(this, "AudioStop received.");
            return true;
        }

        if (packet[0] == AtvvProtocol.StartSearch)
        {
            Diagnostic?.Invoke(this, "StartSearch received from remote. Host MIC_OPEN is required.");
            return true;
        }

        if (packet[0] == AtvvProtocol.MicrophoneOpen)
        {
            Diagnostic?.Invoke(this, "Remote reported MIC_OPEN refusal/status.");
            SetState(VoiceSessionState.Faulted);
            return true;
        }

        if (packet[0] == AtvvProtocol.CapabilitiesResponse)
        {
            var capabilities = AtvvProtocol.ParseCapabilities(packet);
            bool accepted = AtvvProtocol.AcceptsCapabilities(capabilities);
            Capabilities = accepted ? capabilities : null;
            Diagnostic?.Invoke(this, capabilities is null
                ? "Capabilities response could not be parsed; preserve packet for protocol review."
                : accepted
                    ? $"Capabilities accepted: version={capabilities.Version:X4}, codecs={capabilities.Codecs:X2}, sampleRate={capabilities.SampleRate}, frame={capabilities.FrameSize}."
                    : $"Capabilities are outside the supported ATVV profile: version={capabilities.Version:X4}, codecs={capabilities.Codecs:X2}.");
            return true;
        }

        return false;
    }

    public void HandleAudio(ReadOnlySpan<byte> packet)
    {
        if (State != VoiceSessionState.Streaming)
        {
            Diagnostic?.Invoke(this, "Audio notification ignored because no active AudioStart session exists.");
            return;
        }
        AudioPacketReceived?.Invoke(this, packet.ToArray());
    }

    public byte[] BuildOpenCommand(byte mode = 0x00) =>
        AtvvProtocol.BuildMicrophoneOpen(mode, Capabilities?.SelectedCodec ?? (byte)0x02, Capabilities?.Version ?? 0x0100);

    public byte[] BuildCloseCommand()
    {
        ushort version = Capabilities?.Version ?? 0x0100;
        if (version < 0x0100 || SessionId is null)
        {
            SetState(VoiceSessionState.Stopping);
            return AtvvProtocol.BuildMicrophoneClose(0, version < 0x0100 ? version : (ushort)0x0004);
        }
        if (SessionId is not byte id)
            throw new InvalidOperationException("This firmware did not provide a session ID; close command is not sent blindly.");
        SetState(VoiceSessionState.Stopping);
        return AtvvProtocol.BuildMicrophoneClose(id, version);
    }

    public byte[] BuildKeepAliveCommand()
    {
        if (SessionId is not byte id)
            throw new InvalidOperationException("No active session ID.");
        return AtvvProtocol.BuildMicrophoneExtend(id);
    }

    public void MarkOpenRequested() => BeginOpen();

    public void MarkTransportFailure(string reason)
    {
        Diagnostic?.Invoke(this, reason);
        SessionId = null;
        Interaction = null;
        Codec = null;
        SetState(VoiceSessionState.Faulted);
    }

    public void ResetForDisconnect(string reason)
    {
        Diagnostic?.Invoke(this, reason);
        SessionId = null;
        Interaction = null;
        Codec = null;
        Capabilities = null;
        SetState(VoiceSessionState.Faulted);
    }

    private void SetState(VoiceSessionState next)
    {
        Volatile.Write(ref _state, (int)next);
        StateChanged?.Invoke(this, next);
    }
}
