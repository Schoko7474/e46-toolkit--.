using System.Text;
using TrackCore.Core.Profiles;

namespace TrackCore.Tests;

public sealed class ProfileTests
{
    [Fact]
    public void DefaultProfile_LoadsAndIsConsistent()
    {
        var profile = ProfileLoader.LoadDefault();

        Assert.Equal("e46-m47tu", profile.Id);
        Assert.Equal(["DDE", "DSC", "SRS", "GM5", "LSZ", "KOMBI", "EWS", "IHKA", "PDC"], profile.Ecus.Select(e => e.Id));
        Assert.Equal(EcuProtocol.Kwp2000, profile.GetEcu("DDE").Protocol);
        Assert.All(profile.Ecus.Where(e => e.Id != "DDE"), e => Assert.Equal(EcuProtocol.Ds2, e.Protocol));

        foreach (var m in profile.Measurements)
        {
            var block = profile.GetBlock(m);
            Assert.True(m.Offset + ValueCodec.SizeOf(m.Type) <= block.ResponseLength, m.Id);
            Assert.NotNull(m.SimSignal);
        }
    }

    [Fact]
    public void DefaultProfile_ContainsRequiredLiveValues()
    {
        var profile = ProfileLoader.LoadDefault();
        foreach (var id in new[] { "boost_set", "boost_act", "rail_set", "rail_act", "maf_set", "maf_act", "coolant", "rpm", "ubatt" })
        {
            Assert.NotNull(profile.GetMeasurement(id));
        }
    }

    [Fact]
    public void DefaultProfile_MarksVehicleAssumptionsAsUnverified()
    {
        // Solange nichts am echten Fahrzeug bestätigt wurde, darf nichts als "verified" gelten.
        var profile = ProfileLoader.LoadDefault();
        Assert.All(profile.Ecus, e => Assert.False(e.Verified));
        Assert.All(profile.Measurements, m => Assert.False(m.Verified));
    }

    [Fact]
    public void DefaultProfile_LineSettingsMatchProtocols()
    {
        var profile = ProfileLoader.LoadDefault();
        var ds2 = profile.GetLine(profile.GetEcu("GM5"));
        var kwp = profile.GetLine(profile.GetEcu("DDE"));
        Assert.Equal(9600, ds2.BaudRate);
        Assert.Equal(TrackCore.Core.Transport.SerialParity.Even, ds2.Parity);
        Assert.Equal(10400, kwp.BaudRate);
        Assert.Equal(TrackCore.Core.Transport.WakeupMode.FastInit, kwp.Wakeup);
    }

    [Fact]
    public void InvalidProfile_ReportsAllProblems()
    {
        const string json = """
            {
              "schemaVersion": 1,
              "id": "kaputt",
              "name": "Kaputtes Profil",
              "lines": [ { "id": "ds2", "baudRate": 9600, "parity": "Even" } ],
              "ecus": [
                { "id": "A", "protocol": "Ds2", "address": "0x10", "line": "ds2",
                  "ident": { "request": "00", "responseLength": 4, "fields": [] },
                  "blocks": [ { "id": "B", "request": "0B", "responseLength": 2 } ] },
                { "id": "C", "protocol": "Ds2", "address": "0x10", "line": "fehlt",
                  "ident": { "request": "00", "responseLength": 4 } }
              ],
              "measurements": [
                { "id": "x", "name": "X", "unit": "V", "ecu": "A", "block": "B", "offset": 1, "type": "U16BE", "max": 10 },
                { "id": "y", "name": "Y", "unit": "V", "ecu": "A", "block": "FEHLT", "offset": 0, "type": "U8", "max": 10 },
                { "id": "z", "name": "Z", "unit": "V", "ecu": "A", "block": "B", "offset": 0, "type": "U8", "factor": 0, "max": 10 }
              ]
            }
            """;

        var ex = Assert.Throws<ProfileValidationException>(() => ProfileLoader.Load(new MemoryStream(Encoding.UTF8.GetBytes(json))));
        Assert.Contains(ex.Errors, e => e.Contains("unbekannte Leitung", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.Contains("Offset 1", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.Contains("FEHLT", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.Contains("factor", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(RawType.U8, 200)]
    [InlineData(RawType.S8, -40)]
    [InlineData(RawType.U16BE, 54321)]
    [InlineData(RawType.U16LE, 54321)]
    [InlineData(RawType.S16BE, -1234)]
    [InlineData(RawType.S16LE, -1234)]
    [InlineData(RawType.U32BE, 3_000_000_000)]
    [InlineData(RawType.U32LE, 3_000_000_000)]
    public void ValueCodec_RawRoundTrip(RawType type, long raw)
    {
        var data = new byte[6];
        ValueCodec.WriteRaw(data, 1, type, raw);
        Assert.Equal(raw, ValueCodec.ReadRaw(data, 1, type));
    }

    [Fact]
    public void ValueCodec_ClampsOutOfRange()
    {
        var data = new byte[1];
        ValueCodec.WriteRaw(data, 0, RawType.U8, 999);
        Assert.Equal(255, data[0]);
        ValueCodec.WriteRaw(data, 0, RawType.U8, -5);
        Assert.Equal(0, data[0]);
    }

    [Fact]
    public void ValueCodec_AppliesFactorAndOffset()
    {
        var oil = ProfileLoader.LoadDefault().GetMeasurement("oil_temp"); // U8, add -40
        var data = new byte[13];
        ValueCodec.Encode(data, oil, 89.6);
        Assert.Equal(130, data[oil.Offset]);
        Assert.Equal(90, ValueCodec.Decode(data, oil));
    }

    [Fact]
    public void ValueCodec_PhysicalRoundTripWithinResolution()
    {
        var profile = ProfileLoader.LoadDefault();
        var random = new Random(1);
        foreach (var m in profile.Measurements)
        {
            var block = new byte[profile.GetBlock(m).ResponseLength];
            for (var i = 0; i < 50; i++)
            {
                var value = m.Min + (random.NextDouble() * (m.Max - m.Min));
                ValueCodec.Encode(block, m, value);
                Assert.InRange(ValueCodec.Decode(block, m), value - (Math.Abs(m.Factor) / 2) - 1e-9, value + (Math.Abs(m.Factor) / 2) + 1e-9);
            }
        }
    }

    [Fact]
    public void IdentCodec_RoundTripAllEncodings()
    {
        var definition = new IdentDefinition([0x00], 0, 10,
        [
            new IdentField("Text", 0, 4, IdentEncoding.Ascii),
            new IdentField("Datum", 4, 2, IdentEncoding.Bcd),
            new IdentField("Index", 6, 1, IdentEncoding.Hex),
            new IdentField("Zahl", 7, 3, IdentEncoding.UInt),
        ]);
        var values = new Dictionary<string, string> { ["Text"] = "AB1", ["Datum"] = "2203", ["Index"] = "0B", ["Zahl"] = "70000" };

        var bytes = IdentCodec.Encode(definition, values);
        var decoded = IdentCodec.Decode(bytes, definition).ToDictionary(v => v.Name, v => v.Value);

        Assert.Equal("AB1", decoded["Text"]);
        Assert.Equal("2203", decoded["Datum"]);
        Assert.Equal("0B", decoded["Index"]);
        Assert.Equal("70000", decoded["Zahl"]);
    }

    [Fact]
    public void IdentCodec_ShortResponse_MarksMissingFields()
    {
        var definition = new IdentDefinition([0x00], 0, 10, [new IdentField("Hinten", 8, 2, IdentEncoding.Hex)]);
        Assert.Equal(IdentCodec.NotAvailable, IdentCodec.Decode(new byte[4], definition)[0].Value);
    }
}
