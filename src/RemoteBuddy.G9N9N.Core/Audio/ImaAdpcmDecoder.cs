namespace RemoteBuddy.G9N9N.Core.Audio;

/// <summary>Stateful IMA ADPCM decoder. State can be resynchronized from ATVV AUDIO_SYNC packets.</summary>
public sealed class ImaAdpcmDecoder
{
    private static readonly int[] StepTable =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31,
        34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130,
        143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449,
        494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411,
        1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026,
        4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442,
        11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623,
        27086, 29794, 32767
    ];

    private static readonly int[] IndexTable = [-1, -1, -1, -1, 2, 4, 6, 8];
    private int _predictor;
    private int _stepIndex;

    public short Predictor => (short)_predictor;
    public int StepIndex => _stepIndex;

    public void Reset()
    {
        _predictor = 0;
        _stepIndex = 0;
    }

    public void Synchronize(short predictor, byte stepIndex)
    {
        if (stepIndex > 88)
            throw new ArgumentOutOfRangeException(nameof(stepIndex), "IMA ADPCM step index must be in [0, 88].");

        _predictor = predictor;
        _stepIndex = stepIndex;
    }

    /// <summary>
    /// Decodes one byte into two samples, high nibble first and then low nibble.
    /// </summary>
    public void Decode(ReadOnlySpan<byte> input, Span<short> output)
    {
        if (output.Length < input.Length * 2)
            throw new ArgumentException("Output span must hold two samples per input byte.", nameof(output));

        int outputIndex = 0;
        foreach (byte value in input)
        {
            output[outputIndex++] = DecodeNibble((byte)(value >> 4));
            output[outputIndex++] = DecodeNibble((byte)(value & 0x0F));
        }
    }

    private short DecodeNibble(byte nibble)
    {
        int step = StepTable[_stepIndex];
        int difference = step >> 3;

        if ((nibble & 0x04) != 0) difference += step;
        if ((nibble & 0x02) != 0) difference += step >> 1;
        if ((nibble & 0x01) != 0) difference += step >> 2;

        _predictor += (nibble & 0x08) != 0 ? -difference : difference;
        _predictor = Math.Clamp(_predictor, short.MinValue, short.MaxValue);
        _stepIndex = Math.Clamp(_stepIndex + IndexTable[nibble & 0x07], 0, 88);
        return (short)_predictor;
    }
}
