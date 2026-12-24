using System.Buffers.Binary;
using Allegiance.ClientCore.MonoGame.Audio;
using NVorbis;

namespace Allegiance.ClientCore.MonoGame.LookPacks;

/// <summary>MA-047 — a pack's sounds as the 16-bit PCM the client's own sounds are: <c>.wav</c> (16-bit PCM) and
/// <c>.ogg</c> (Vorbis), mono or stereo, 8 to 48 kHz. Never more than <see cref="MaxSeconds"/> is decoded, whatever the file claims.</summary>
public static class LookPackSounds
{
    public const int MaxSeconds = 60;

    public static SoundPcm Decode(LookPackFile file)
    {
        byte[] data = file.Read();
        return file.Kind == ".wav" ? Wave(data) : Vorbis(data);
    }

    private static SoundPcm Wave(byte[] data)
    {
        static uint U32(byte[] d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at, 4));
        static ushort U16(byte[] d, int at) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at, 2));
        if (!data.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !data.AsSpan(8, 4).SequenceEqual("WAVE"u8)) throw new InvalidDataException("not a WAVE file");
        int channels = 0, rate = 0;
        for (long at = 12; at + 8 <= data.Length;)
        {
            var id = data.AsSpan((int)at, 4);
            uint size = U32(data, (int)at + 4);
            int body = (int)at + 8;
            if (size > data.Length - body) throw new InvalidDataException("a part is longer than the file");
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || U16(data, body) != 1 || U16(data, body + 14) != 16) throw new InvalidDataException("only 16-bit PCM is supported");
                channels = U16(data, body + 2);
                rate = (int)Math.Min(U32(data, body + 4), int.MaxValue);
            }
            else if (id.SequenceEqual("data"u8))
            {
                int limit = Limit(channels, rate), count = (int)size - (int)(size % (uint)(channels * 2));
                if (count == 0 || count > limit) throw new InvalidDataException("empty or too long");
                return new(data.AsSpan(body, count).ToArray(), rate, channels);
            }
            at = body + size + (size & 1);
        }
        throw new InvalidDataException("no sound in it");
    }

    private static SoundPcm Vorbis(byte[] data)
    {
        using var vorbis = new VorbisReader(new MemoryStream(data, writable: false), closeOnDispose: true);
        int channels = vorbis.Channels, rate = vorbis.SampleRate, limit = Limit(channels, rate);
        using var pcm = new MemoryStream();
        var samples = new float[4096 * channels];
        var bytes = new byte[samples.Length * 2];
        for (int count; (count = vorbis.ReadSamples(samples, 0, samples.Length)) > 0;)
        {
            if (pcm.Length + count * 2 > limit) throw new InvalidDataException("too long");
            for (int i = 0; i < count; i++)
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)Math.Clamp(samples[i] * 32768f, short.MinValue, short.MaxValue));
            pcm.Write(bytes, 0, count * 2);
        }
        if (pcm.Length == 0) throw new InvalidDataException("no sound in it");
        return new(pcm.ToArray(), rate, channels);
    }

    private static int Limit(int channels, int rate)
        => channels is 1 or 2 && rate is >= 8000 and <= 48000 ? MaxSeconds * rate * channels * 2 : throw new InvalidDataException("must be mono or stereo at 8 to 48 kHz");
}
