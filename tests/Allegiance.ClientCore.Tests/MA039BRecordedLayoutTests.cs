using System.Buffers.Binary;
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Allegiance.ClientCore.Replay;
using Allegiance.Core.Wire;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// MA-039b — the guard that keeps players' recordings readable. For every message a recording holds,
/// <c>Fixtures/recordings/message-layouts.txt</c> has real bytes and a sum over how this code reads and writes them:
/// all values of each sample, of the sample with every single byte changed, and of longer and shorter ones. Move, widen,
/// add or re-interpret a field and the sum of that message differs.
/// </summary>
public sealed class MA039BRecordedLayoutTests(ITestOutputHelper output)
{
    private const string Fixture = "tests/Allegiance.ClientCore.Tests/Fixtures/recordings/message-layouts.txt";
    private const string WhatToDo = """

        Recordings on players' computers hold these messages, and they must never be read with another layout. For each:
         1. Did its bytes change, or what they mean (a field moved, added, removed, resized, another unit or enum order)?
            Raise its number in src/Allegiance.ClientCore/Replay/MatchRecordingLayout.cs: [Message.Fmid] = the number below + 1
            (2 for the first change). Older recordings that hold it are then refused with a clear sentence, the others still play.
            Better, when you can: leave the message alone and send a new one. That costs nobody a recording.
         2. Is it only C# (a renamed or new property, a tidier decoder)? Leave the number.
         3. Then put the new line into {0}. Keep the samples; add one if the message has a new shape.
         New message: add its line and the bytes of a filled-in one, number 1. Retired message: do step 1 and leave its line.
        """;

    private sealed record Line(ushort Id, string Name, byte Number, string Sum, List<byte[]> Samples);

    private static List<Line> Read()
    {
        var lines = new List<Line>();
        foreach (string text in File.ReadLines(MA039MatchRecordingTests.Find(Fixture)))
        {
            if (text.Length == 0 || text[0] == '#') continue;
            if (text[0] == ' ') { lines[^1].Samples.Add(Convert.FromHexString(text.Trim())); continue; }
            var part = text.Split(' ');
            lines.Add(new(ushort.Parse(part[0], CultureInfo.InvariantCulture), part[1], byte.Parse(part[2], CultureInfo.InvariantCulture), part[3], []));
        }
        return lines;
    }

    private delegate object Decoder(ReadOnlySpan<byte> bytes);

    /// <summary>EXPORT(26) is eight messages in one; each decoder refuses the other kinds.</summary>
    private static readonly Dictionary<ushort, List<Decoder>> Decoders = typeof(FedPacket).Assembly.GetTypes()
        .Where(t => t.Namespace == typeof(FedPacket).Namespace && t.IsClass && typeof(IFedMessage).IsAssignableFrom(t))
        .Select(t => (Id: t.GetField("Fmid")?.GetRawConstantValue() as ushort?, Decode: t.GetMethod("Decode", [typeof(ReadOnlySpan<byte>)]), t.Name))
        .Where(t => t.Id is not null && t.Decode is not null).OrderBy(t => t.Name, StringComparer.Ordinal)
        .GroupBy(t => t.Id!.Value).ToDictionary(g => g.Key, g => g.Select(t => t.Decode!.CreateDelegate<Decoder>()).ToList());

    private static readonly Dictionary<Type, Func<object, object?>[]> Members = [];

    /// <summary>All values below an object as text. A wire type shows its public side, computed values included; for any
    /// other type (vectors) its fields are enough.</summary>
    private static void Show(object? value, StringBuilder text, int depth = 0)
    {
        switch (value)
        {
            case null: text.Append('-'); return;
            case string s: text.Append('"').Append(s).Append('"'); return;
            case float f: text.Append(f.ToString("G6", CultureInfo.InvariantCulture)).Append(' '); return;
            case double d: text.Append(d.ToString("G6", CultureInfo.InvariantCulture)).Append(' '); return;
            case Enum e: text.Append(Convert.ToInt64(e, CultureInfo.InvariantCulture)).Append(' '); return;
            case IFormattable n when value.GetType().IsPrimitive: text.Append(n.ToString(null, CultureInfo.InvariantCulture)).Append(' '); return;
            case bool or char: text.Append(value).Append(' '); return;
            case IEnumerable many:
                text.Append('[');
                foreach (var one in many) { Show(one, text, depth + 1); text.Append(','); }
                text.Append(']');
                return;
        }
        if (depth > 8) return;
        text.Append('{');
        foreach (var member in MembersOf(value.GetType()))
        {
            try { Show(member(value), text, depth + 1); }
            catch (TargetInvocationException) { text.Append('!'); }
            text.Append(';');
        }
        text.Append('}');
    }

    private static Func<object, object?>[] MembersOf(Type type)
    {
        if (Members.TryGetValue(type, out var known)) return known;
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public;
        bool wire = type.Namespace?.StartsWith("Allegiance", StringComparison.Ordinal) == true;
        var fields = type.GetFields(wire ? all : all | BindingFlags.NonPublic).Select(f => (f.Name, Get: (Func<object, object?>)f.GetValue));
        var properties = !wire ? [] : type.GetProperties(all)
            .Where(p => p.GetIndexParameters().Length == 0 && !p.PropertyType.IsByRefLike && p.PropertyType != type && p.CanRead)
            .Select(p => (p.Name, Get: (Func<object, object?>)p.GetValue));
        return Members[type] = [.. fields.Concat(properties).OrderBy(m => m.Name, StringComparer.Ordinal).Select(m => m.Get)];
    }

    private static readonly byte[] Flips = [0x01, 0x90];

    /// <summary>One message is 4 KB of mostly empty tables; every fifth byte of it is enough.</summary>
    private static int Step(byte[] sample) => 1 + sample.Length / 1000;

    private static string Sum(Line line)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var text = new StringBuilder();
        // Two briefings are packed text; what a packer writes may differ between .NET versions.
        bool packed = line.Id is MissionBriefingInfo.Fmid or ResearchBriefing.Fmid;
        void Add(byte[] bytes, bool rewrite)
        {
            text.Clear();
            foreach (var decode in Decoders[line.Id])
            {
                try
                {
                    object message = decode(bytes);
                    Show(message, text);
                    if (rewrite && !packed) text.Append(Convert.ToHexString(((IFedMessage)message).Encode()));
                }
                catch (Exception) { text.Append('!'); }
                text.Append('\n');
            }
            hash.AppendData(Encoding.UTF8.GetBytes(text.ToString()));
        }
        foreach (var sample in line.Samples)
        {
            Add(sample, rewrite: true);
            for (int at = FedMessageHeader.HeaderSize; at < sample.Length; at += Step(sample))
                foreach (byte flip in Flips)
                {
                    sample[at] ^= flip;
                    Add(sample, rewrite: false);
                    sample[at] ^= flip;
                }
            foreach (int change in (ReadOnlySpan<int>)[-4, -2, -1, 1, 2, 4])
            {
                if (sample.Length + change < FedMessageHeader.HeaderSize) continue;
                var other = new byte[sample.Length + change];
                other.AsSpan().Fill(0x5A);   // not zero, or a new field at the end would read as "nothing"
                sample.AsSpan(0, Math.Min(sample.Length, other.Length)).CopyTo(other);
                BinaryPrimitives.WriteUInt16LittleEndian(other, (ushort)other.Length);
                Add(other, rewrite: false);
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset(), 0, 8);
    }

    [Fact]
    public void Every_recorded_message_is_still_read_and_written_as_in_the_recordings_of_players()
    {
        var wrong = new List<string>();
        var lines = Read();
        foreach (var line in lines.Where(l => MatchRecordingPrivacy.Recorded.Contains(l.Id)))
        {
            Assert.NotEmpty(line.Samples);
            byte number = MatchRecordingLayout.Of(line.Id);
            string now = $"{line.Id} {line.Name} {number} {Sum(line)}", then = $"{line.Id} {line.Name} {line.Number} {line.Sum}";
            if (now != then) wrong.Add($"  was  {then}\n  now  {now}");
        }
        foreach (ushort id in MatchRecordingPrivacy.Recorded.Except(lines.Select(l => l.Id))) wrong.Add($"  new  {id}: it has no line yet");
        foreach (var line in lines.Where(l => !MatchRecordingPrivacy.Recorded.Contains(l.Id) && MatchRecordingLayout.Of(l.Id) <= l.Number))
            wrong.Add($"  gone {line.Id} {line.Name}: no longer recorded, and its number in MatchRecordingLayout is still {line.Number}");
        if (wrong.Count > 0) Assert.Fail("The layout of recorded messages changed:\n" + string.Join('\n', wrong) + string.Format(CultureInfo.InvariantCulture, WhatToDo, Fixture));
    }

    [Fact]
    public void The_sum_notices_every_kind_of_change()
    {
        // A sum that never moves would guard nothing: each sample must be read, and each of its bytes must matter to the
        // sum or be one the client ignores (padding, a server-only field).
        int read = 0, bytes = 0, felt = 0;
        foreach (var line in Read())
        {
            int mine = felt;
            foreach (var sample in line.Samples)
            {
                string Text(byte[] b)
                {
                    var text = new StringBuilder();
                    foreach (var decode in Decoders[line.Id])
                        try { Show(decode(b), text); } catch (Exception) { text.Append('!'); }
                    return text.ToString();
                }
                string plain = Text(sample);
                Assert.True(plain.Trim('!').Length > 0, $"{line.Id} {line.Name}: a sample is not readable");
                read++;
                for (int at = FedMessageHeader.HeaderSize; at < sample.Length; at += Step(sample), bytes++)
                {
                    bool noticed = false;
                    foreach (byte flip in Flips)
                    {
                        sample[at] ^= flip;
                        noticed |= Text(sample) != plain;
                        sample[at] ^= flip;
                    }
                    if (noticed) felt++;
                }
            }
            Assert.True(felt > mine || line.Samples.All(s => s.Length == FedMessageHeader.HeaderSize), $"{line.Id} {line.Name}: nothing in its samples is read");
        }
        output.WriteLine($"{read} samples, {felt} of {bytes} bytes change what is read");
        Assert.True(felt > bytes * 0.7, $"{felt} of {bytes}");
    }

    [Fact]
    public void The_head_of_a_file_has_room_for_every_id_and_number()
    {
        Assert.All(MatchRecordingPrivacy.Recorded, id => Assert.InRange(id, 1, MatchRecordingLayout.MaxMessageId));
        Assert.InRange(MatchRecordingLayout.Changed.Count, 0, MatchRecordingLayout.MaxChanged);
        Assert.All(MatchRecordingLayout.Changed.Values, number => Assert.True(number > 1));
    }
}
