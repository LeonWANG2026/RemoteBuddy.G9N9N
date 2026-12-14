using RemoteBuddy.G9N9N.Core.Audio;

namespace RemoteBuddy.G9N9N.Core.Tests;

public sealed class ImaAdpcmDecoderTests
{
    [Fact]
    public void DecodesTwoSamplesPerByte()
    {
        var decoder = new ImaAdpcmDecoder();
        short[] output = new short[2];
        decoder.Decode([0x11], output);
        Assert.Equal(2, output.Length);
        Assert.True(output[0] > 0);
        Assert.True(output[1] > output[0]);
    }

    [Fact]
    public void SynchronizeSetsPredictorAndStepIndex()
    {
        var decoder = new ImaAdpcmDecoder();
        decoder.Synchronize(1234, 20);
        Assert.Equal(1234, decoder.Predictor);
        Assert.Equal(20, decoder.StepIndex);
    }

    [Fact]
    public void RejectsInvalidStepIndex()
    {
        var decoder = new ImaAdpcmDecoder();
        Assert.Throws<ArgumentOutOfRangeException>(() => decoder.Synchronize(0, 89));
    }

    [Fact]
    public void RejectsTooSmallOutputBuffer()
    {
        var decoder = new ImaAdpcmDecoder();
        Assert.Throws<ArgumentException>(() => decoder.Decode([0x00], Span<short>.Empty));
    }
}
