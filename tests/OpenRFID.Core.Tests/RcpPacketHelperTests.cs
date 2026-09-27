using OpenRFID.Core.Abstractions.Protocol;
using Xunit;

namespace OpenRFID.Core.Tests;

public class RcpPacketHelperTests
{
    [Fact]
    public void CalculateChecksum_MatchesObservedOEMPackets()
    {
        // Test packet 1: 7C FF FF D6 00 01 01 (Expected checksum: 0xAE)
        byte[] pkt1 = new byte[] { 0x7C, 0xFF, 0xFF, 0xD6, 0x00, 0x01, 0x01 };
        byte cs1 = RcpPacketHelper.CalculateChecksum(pkt1);
        Assert.Equal(0xAE, cs1);

        // Test packet 2: CC FF FF D6 00 05 01 00 00 03 00 (Expected checksum: 0x57)
        byte[] pkt2 = new byte[] { 0xCC, 0xFF, 0xFF, 0xD6, 0x00, 0x05, 0x01, 0x00, 0x00, 0x03, 0x00 };
        byte cs2 = RcpPacketHelper.CalculateChecksum(pkt2);
        Assert.Equal(0x57, cs2);

        // Test packet 3: 7C FF FF 87 32 00 (Expected checksum: 0xCD)
        byte[] pkt3 = new byte[] { 0x7C, 0xFF, 0xFF, 0x87, 0x32, 0x00 };
        byte cs3 = RcpPacketHelper.CalculateChecksum(pkt3);
        Assert.Equal(0xCD, cs3);
    }

    [Fact]
    public void BuildInventoryStartCommand_GeneratesValidRCPFrame()
    {
        byte[] cmd = RcpPacketHelper.BuildInventoryStartCommand(0xFFFF);
        Assert.Equal(0x7C, cmd[0]);
        Assert.Equal(0xFF, cmd[1]);
        Assert.Equal(0xFF, cmd[2]);
        Assert.Equal(0xD6, cmd[3]);
        Assert.True(RcpPacketHelper.ValidatePacket(cmd));
    }

    [Fact]
    public void BuildSetPowerCommand_ClampsRangeAndComputesChecksum()
    {
        byte[] cmd = RcpPacketHelper.BuildSetPowerCommand(30, 0xFFFF);
        Assert.Equal(0x7C, cmd[0]);
        Assert.Equal(0xB7, cmd[3]);
        Assert.Equal(30, cmd[6]);
        Assert.True(RcpPacketHelper.ValidatePacket(cmd));
    }

    [Fact]
    public void BuildBuzzerCommand_SetsCorrectDurationAndChecksum()
    {
        byte[] cmd = RcpPacketHelper.BuildBuzzerCommand(100, 0xFFFF);
        Assert.Equal(0x7C, cmd[0]);
        Assert.Equal(0x33, cmd[3]);
        Assert.True(RcpPacketHelper.ValidatePacket(cmd));
    }

    [Fact]
    public void TryParseTagFromRcpResponse_ExtractsNormalizedTag()
    {
        // Build sample response: [0xCC] [Addr: 0xFFFF] [Cmd: 0xD6] [Len: 0x000F] [Ant: 1, RSSI: 45, Len: 12, EPC: 12 bytes...] [CS]
        byte[] epcBytes = Convert.FromHexString("E28011700000020B12345678");
        var payload = new byte[3 + epcBytes.Length];
        payload[0] = 1; // Ant 1
        payload[1] = 45; // RSSI -45 dBm
        payload[2] = (byte)epcBytes.Length; // 12
        Array.Copy(epcBytes, 0, payload, 3, epcBytes.Length);

        byte[] frame = RcpPacketHelper.BuildCommand(0xD6, payload, 0xFFFF);
        frame[0] = RcpPacketHelper.RSP_HEADER; // Change header to response
        frame[^1] = RcpPacketHelper.CalculateChecksum(frame.AsSpan(0, frame.Length - 1));

        var tag = RcpPacketHelper.TryParseTagFromRcpResponse(frame, "Reader-01", "Gate 1");
        Assert.NotNull(tag);
        Assert.Equal("E28011700000020B12345678", tag.EPC);
        Assert.Equal(-45f, tag.RSSI);
        Assert.Equal(1, tag.AntennaPort);
        Assert.Equal("Reader-01", tag.ReaderId);
    }
}
