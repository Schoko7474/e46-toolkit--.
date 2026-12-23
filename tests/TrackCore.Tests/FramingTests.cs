using TrackCore.Core;
using TrackCore.Protocols;
using TrackCore.Protocols.Ds2;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Tests;

/// <summary>
/// Telegramm-Aufbau gegen bekannte, von Hand nachgerechnete Telegramme.
/// Diese Tests sind unabhängig vom Simulator – ein symmetrischer Fehler in Encoder und
/// Decoder würde hier auffallen.
/// </summary>
public sealed class FramingTests
{
    [Theory]
    [InlineData(0x80, "00", "80 04 00 84")] // Kombi-Ident
    [InlineData(0x12, "0B 03", "12 05 0B 03 1F")] // DME-Status (DS2, Community-Beispiel)
    [InlineData(0x00, "00", "00 04 00 04")] // GM5-Ident
    [InlineData(0xD0, "00", "D0 04 00 D4")] // LSZ-Ident
    public void Ds2_Encode_MatchesKnownTelegrams(byte address, string data, string expected)
    {
        Assert.Equal(expected, Hex.Format(Ds2Frame.Encode(address, Hex.Parse(data))));
    }

    [Fact]
    public void Ds2_Decode_ReturnsAddressAndData()
    {
        var message = Ds2Frame.Decode(Hex.Parse("80 08 A0 00 0A 0F 2A 07"));
        Assert.Equal(0x80, message.Address);
        Assert.Equal("A0 00 0A 0F 2A", Hex.Format(message.Data));
    }

    [Fact]
    public void Ds2_Decode_RejectsWrongChecksum()
    {
        var ex = Assert.Throws<ChecksumException>(() => Ds2Frame.Decode(Hex.Parse("80 04 00 85")));
        Assert.True(ex.IsTransient);
    }

    [Fact]
    public void Ds2_Decode_RejectsWrongLength()
    {
        Assert.Throws<FrameFormatException>(() => Ds2Frame.Decode(Hex.Parse("80 05 00 85")));
    }

    [Theory]
    [InlineData("81", "81 12 F1 81 05")] // StartCommunication
    [InlineData("3E", "81 12 F1 3E C2")] // TesterPresent
    [InlineData("21 01", "82 12 F1 21 01 A7")] // ReadDataByLocalIdentifier 0x01
    [InlineData("1A 80", "82 12 F1 1A 80 1F")] // ReadEcuIdentification 0x80
    public void Kwp_Encode_MatchesKnownTelegrams(string data, string expected)
    {
        Assert.Equal(expected, Hex.Format(KwpFrame.Encode(0x12, 0xF1, Hex.Parse(data))));
    }

    [Fact]
    public void Kwp_Decode_StartCommunicationResponse()
    {
        var message = KwpFrame.Decode(Hex.Parse("83 F1 12 C1 EF 8F C5"));
        Assert.Equal((byte)0xF1, message.Target);
        Assert.Equal((byte)0x12, message.Source);
        Assert.Equal("C1 EF 8F", Hex.Format(message.Data));
    }

    [Fact]
    public void KwpStar_hat_festes_Formatbyte_Laengenbyte_und_Xor()
    {
        // Anfang des Telegramms wie in den BMW-Diagnosebeschreibungen der DDE 5.0: B8 12 F1 04 2C 10 <Kennung>.
        var frame = KwpFrame.EncodeStar(0x12, 0xF1, Hex.Parse("2C 10 00 0C"));
        Assert.Equal("B8 12 F1 04 2C 10 00 0C 6F", Hex.Format(frame));
        Assert.Equal(0, frame.Aggregate((a, b) => (byte)(a ^ b)));

        var answer = KwpFrame.DecodeStar(KwpFrame.EncodeStar(0xF1, 0x12, Hex.Parse("6C 10 0C 80")));
        Assert.Equal(((byte)0xF1, (byte)0x12, "6C 10 0C 80"), (answer.Target!.Value, answer.Source!.Value, Hex.Format(answer.Data)));
    }

    [Theory]
    [InlineData("B8 12 F1 04 2C 10 00 0C 6E")] // Prüfbyte falsch
    [InlineData("B8 12 F1 05 2C 10 00 0C 6E")] // Länge falsch
    [InlineData("84 12 F1 04 2C 10 00 0C 53")] // anderes Formatbyte
    [InlineData("B8 12 F1 00 5B")] // ohne Daten
    public void KwpStar_lehnt_fehlerhafte_Telegramme_ab(string frame) =>
        Assert.ThrowsAny<DiagnosticException>(() => KwpFrame.DecodeStar(Hex.Parse(frame)));

    [Fact]
    public void Kwp_LongFrame_UsesLengthByte()
    {
        var data = Enumerable.Range(0, 70).Select(i => (byte)i).ToArray();
        var frame = KwpFrame.Encode(0x12, 0xF1, data);
        Assert.Equal(0x80, frame[0]);
        Assert.Equal(70, frame[3]);
        Assert.Equal(frame.Length, KwpFrame.TotalLength(frame.AsSpan(0, 4)));
        Assert.Equal(data, KwpFrame.Decode(frame).Data);
    }

    [Fact]
    public void Kwp_Decode_RejectsWrongChecksum()
    {
        Assert.Throws<ChecksumException>(() => KwpFrame.Decode(Hex.Parse("81 12 F1 3E C3")));
    }

    [Fact]
    public void Kwp_FrameWithoutAddress_IsSupported()
    {
        // Format 0x02: keine Adressen, 2 Datenbytes.
        var frame = new byte[] { 0x02, 0x7E, 0x00, 0x00 };
        frame[^1] = KwpFrame.Checksum(frame.AsSpan(0, 3));
        var message = KwpFrame.Decode(frame);
        Assert.Null(message.Target);
        Assert.Equal("7E 00", Hex.Format(message.Data));
    }

    [Theory]
    [InlineData("21 01", new byte[] { 0x21, 0x01 })]
    [InlineData("0x21 0x01", new byte[] { 0x21, 0x01 })]
    [InlineData("2101", new byte[] { 0x21, 0x01 })]
    public void Hex_Parse_AcceptsCommonNotations(string text, byte[] expected)
    {
        Assert.Equal(expected, Hex.Parse(text));
    }

    [Fact]
    public void Hex_Parse_RejectsGarbage()
    {
        Assert.Throws<FormatException>(() => Hex.Parse("2G"));
        Assert.Throws<FormatException>(() => Hex.Parse("123"));
    }
}
