using OpenRFID.Core.Abstractions.Protocol;
using Xunit;

namespace OpenRFID.Plugins.Tests;

public class IdentiumRcpProtocolTests
{
    [Fact]
    public void CalculateTagRssiFromIq_MatchesReverseEngineeredSdkMath()
    {
        // Vector from captured hardware telemetry
        byte[] iqData = [0x48, 0x8C, 0xA5, 0x99];

        float? rssi = RcpPacketHelper.CalculateTagRssiFromIq(iqData);

        Assert.NotNull(rssi);
        Assert.Equal(-90.7f, rssi.Value);
    }

    [Fact]
    public void TryParseTagFromRcpResponse_ExtractsAntennaPort_AndRealRssi_AndNoFakeTid()
    {
        // Reconstructed response frame:
        // Preamble: 0xCC, Addr: 0xFFFF, Cmd: 0x20, Type: 0x00, Len: 0x12 (18 bytes)
        // Payload: Antenna (0x02), PC (0x00 0x30), EPC (12 bytes: 00 E2 80 69 95 00 00 40 00 FE F8 31), IQ RSSI (48 8C A5 99)
        byte[] packet =
        [
            0xCC, 0xFF, 0xFF, 0x20, 0x00, 0x13,
            0x02, // Antenna 2 (was previously displaying as Port 32)
            0x00, 0x30, // PC Word
            0x00, 0xE2, 0x80, 0x69, 0x95, 0x00, 0x00, 0x40, 0x00, 0xFE, 0xF8, 0x31, // 12-byte EPC
            0x48, 0x8C, 0xA5, 0x99, // 4-byte I/Q ADC telemetry (evaluates to -90.7 dBm)
            0x00 // Checksum placeholder
        ];
        packet[^1] = RcpPacketHelper.CalculateChecksum(packet.AsSpan(0, packet.Length - 1));

        // When TID scan is disabled (default)
        var tag = RcpPacketHelper.TryParseTagFromRcpResponse(packet, "Reader-LAN", "Warehouse Gate", isTidScanEnabled: false);

        Assert.NotNull(tag);
        // Antenna must be physical port 2, NOT command code 32
        Assert.Equal(2, tag.AntennaPort);
        // RSSI must be dynamic calculated value, NOT -255.0 dBm
        Assert.Equal(-90.7f, tag.RSSI);
        // TID must be NULL when TID scan is OFF (NOT trailing CRC/RSSI bytes)
        Assert.Null(tag.TID);
        // EPC must NOT contain prepended antenna or length bytes (02120030...)
        Assert.Equal("00E280699500004000FEF831", tag.EPC);
    }

    [Fact]
    public void DeframeRcpStream_ExtractsMultipleConcatenatedPacketsCleanly()
    {
        // Packet 1: Antenna 1, EPC A1...
        byte[] p1 =
        [
            0xCC, 0xFF, 0xFF, 0x20, 0x00, 0x0F,
            0x01, 0x30, 0x00,
            0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xAA, 0xBB, 0xCC,
            0x00
        ];
        p1[^1] = RcpPacketHelper.CalculateChecksum(p1.AsSpan(0, p1.Length - 1));

        // Packet 2: Antenna 2, EPC B2...
        byte[] p2 =
        [
            0xCC, 0xFF, 0xFF, 0x20, 0x00, 0x0F,
            0x02, 0x30, 0x00,
            0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66,
            0x00
        ];
        p2[^1] = RcpPacketHelper.CalculateChecksum(p2.AsSpan(0, p2.Length - 1));

        // Stream buffer with leading noise and both packets concatenated
        var streamBuffer = new List<byte> { 0x00, 0x12, 0xFA }; // 3 noise bytes
        streamBuffer.AddRange(p1);
        streamBuffer.AddRange(p2);

        var extracted = RcpPacketHelper.DeframeRcpStream(streamBuffer);

        Assert.Equal(2, extracted.Count);
        Assert.Empty(streamBuffer); // Buffer fully consumed

        var tag1 = RcpPacketHelper.TryParseTagFromRcpResponse(extracted[0], "Reader-1");
        var tag2 = RcpPacketHelper.TryParseTagFromRcpResponse(extracted[1], "Reader-1");

        Assert.NotNull(tag1);
        Assert.Equal(1, tag1.AntennaPort);
        Assert.Equal("112233445566778899AABBCC", tag1.EPC);

        Assert.NotNull(tag2);
        Assert.Equal(2, tag2.AntennaPort);
        Assert.Equal("AABBCCDDEEFF112233445566", tag2.EPC);
    }

    [Fact]
    public void TidScan_WhenEnabled_ExtractsTid_AndWhenDisabled_RemainsNull()
    {
        // Packet containing EPC + CRC + 12 bytes of genuine TID bank
        byte[] packet =
        [
            0xCC, 0xFF, 0xFF, 0x20, 0x00, 0x1D,
            0x01, 0x30, 0x00, // Ant 1, PC 0x3000
            0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xAA, 0xBB, 0xCC, // EPC (12B)
            0xAA, 0xBB, // CRC (2B)
            0xE2, 0x80, 0x11, 0x05, 0x20, 0x00, 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, // TID Bank (12B)
            0x00 // Checksum
        ];
        packet[^1] = RcpPacketHelper.CalculateChecksum(packet.AsSpan(0, packet.Length - 1));

        // Case 1: TID Scan is OFF -> TID MUST be null
        var tagTidOff = RcpPacketHelper.TryParseTagFromRcpResponse(packet, "Reader-1", isTidScanEnabled: false);
        Assert.NotNull(tagTidOff);
        Assert.Null(tagTidOff.TID);

        // Case 2: TID Scan is ON -> TID must be extracted
        var tagTidOn = RcpPacketHelper.TryParseTagFromRcpResponse(packet, "Reader-1", isTidScanEnabled: true);
        Assert.NotNull(tagTidOn);
        Assert.Equal("E28011052000123456789ABC", tagTidOn.TID);
    }

    [Fact]
    public void UserConcatenatedTcpStream_ExtractsAllTagsCorrectly()
    {
        // Raw hex stream directly from hardware (5 complete packets + 1 trailing partial)
        string hexStream = "CCFFFF200212003000E280699500005000FEF809481A119F11CCFFFF200212003000E280699500004000FEF831488CA9A3EBCCFFFF200212003000E28069150000400FE07171495739AB5DCCFFFF200212003400E28011704000021C5BEDA0D90A8EA78DCCFFFF200212003000E2806915000050331AC639221F59A913";
        var bytes = new List<byte>();
        for (int i = 0; i < hexStream.Length; i += 2)
        {
            bytes.Add(Convert.ToByte(hexStream.Substring(i, 2), 16));
        }

        var frames = RcpPacketHelper.DeframeRcpStream(bytes);

        // 5 complete frames must be deframed
        Assert.Equal(5, frames.Count);

        var tag1 = RcpPacketHelper.TryParseTagFromRcpResponse(frames[0], "Reader-LAN");
        Assert.NotNull(tag1);
        Assert.Equal(2, tag1.AntennaPort);
        Assert.Equal("00E280699500005000FEF809", tag1.EPC);
        Assert.Equal(-45.0f, tag1.RSSI);
        Assert.Null(tag1.TID);

        var tag2 = RcpPacketHelper.TryParseTagFromRcpResponse(frames[1], "Reader-LAN");
        Assert.NotNull(tag2);
        Assert.Equal(2, tag2.AntennaPort);
        Assert.Equal("00E280699500004000FEF831", tag2.EPC);
        Assert.Equal(-90.4f, tag2.RSSI);

        var tag3 = RcpPacketHelper.TryParseTagFromRcpResponse(frames[2], "Reader-LAN");
        Assert.NotNull(tag3);
        Assert.Equal(2, tag3.AntennaPort);
        Assert.Equal("00E28069150000400FE07171", tag3.EPC);
        Assert.Equal(-99.6f, tag3.RSSI);

        var tag4 = RcpPacketHelper.TryParseTagFromRcpResponse(frames[3], "Reader-LAN");
        Assert.NotNull(tag4);
        Assert.Equal(2, tag4.AntennaPort);
        Assert.Equal("00E28011704000021C5BEDA0", tag4.EPC);
        Assert.Equal(-28.5f, tag4.RSSI);

        var tag5 = RcpPacketHelper.TryParseTagFromRcpResponse(frames[4], "Reader-LAN");
        Assert.NotNull(tag5);
        Assert.Equal(2, tag5.AntennaPort);
        Assert.Equal("00E2806915000050331AC639", tag5.EPC);
        Assert.Equal(-48.9f, tag5.RSSI);
    }
}
