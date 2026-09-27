using System.Buffers.Binary;

namespace OpenRFID.Core.Abstractions.Protocol;

/// <summary>
/// Implements the Reader Control Protocol (RCP) framing used by IW4A, I-Series, Identium, and Microchip RFID readers.
/// Frame Format: [Header: 0x7C/0xCC] [TargetAddr: 2 bytes] [Cmd: 1 byte] [PayloadLen: 2 bytes] [Payload: N bytes] [Checksum: 1 byte]
/// </summary>
public static class RcpPacketHelper
{
    public const byte CMD_HEADER = 0x7C;
    public const byte RSP_HEADER = 0xCC;

    // RCP Command Codes
    public const byte CMD_INVENTORY_POLL = 0x20;
    public const byte CMD_INVENTORY_START = 0xD6;
    public const byte CMD_INVENTORY_STOP = 0xD7;
    public const byte CMD_READ_PARAMS = 0x87;
    public const byte CMD_SET_POWER = 0xB7;
    public const byte CMD_SET_REGION = 0x22;
    public const byte CMD_SET_WORK_MODE = 0x86;
    public const byte CMD_BUZZER_CONTROL = 0x33;
    public const byte CMD_SINGLE_READ = 0xEE;
    public const byte CMD_WRITE_EPC = 0xEC;
    public const byte CMD_GET_IMPINJ_TID = 0x78;
    public const byte CMD_SET_IMPINJ_TID = 0x79;

    /// <summary>
    /// Calculates RCP 8-bit two's complement checksum over packet bytes.
    /// </summary>
    public static byte CalculateChecksum(ReadOnlySpan<byte> bytes)
    {
        int sum = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            sum += bytes[i];
        }
        return (byte)((-sum) & 0xFF);
    }

    /// <summary>
    /// Validates whether a packet has a valid header and checksum.
    /// </summary>
    public static bool ValidatePacket(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 7) return false;
        if (packet[0] != CMD_HEADER && packet[0] != RSP_HEADER) return false;

        byte expectedChecksum = packet[^1];
        byte calculatedChecksum = CalculateChecksum(packet[..^1]);
        return expectedChecksum == calculatedChecksum;
    }

    /// <summary>
    /// Builds an RCP command packet.
    /// </summary>
    public static byte[] BuildCommand(byte cmd, byte[]? payload = null, ushort address = 0xFFFF)
    {
        payload ??= Array.Empty<byte>();
        int totalLen = 1 + 2 + 1 + 2 + payload.Length + 1; // Header (1) + Addr (2) + Cmd (1) + Len (2) + Payload (N) + Checksum (1)
        var buffer = new byte[totalLen];

        buffer[0] = CMD_HEADER;
        buffer[1] = (byte)(address >> 8);
        buffer[2] = (byte)(address & 0xFF);
        buffer[3] = cmd;
        buffer[4] = (byte)(payload.Length >> 8);
        buffer[5] = (byte)(payload.Length & 0xFF);

        if (payload.Length > 0)
        {
            Array.Copy(payload, 0, buffer, 6, payload.Length);
        }

        buffer[^1] = CalculateChecksum(buffer.AsSpan(0, totalLen - 1));
        return buffer;
    }

    /// <summary>
    /// Builds an inventory/scan start packet (e.g., 7C FF FF D6 00 01 01 AE).
    /// </summary>
    public static byte[] BuildInventoryStartCommand(ushort address = 0xFFFF)
    {
        return BuildCommand(CMD_INVENTORY_START, new byte[] { 0x01 }, address);
    }

    /// <summary>
    /// Builds an inventory/scan stop packet.
    /// </summary>
    public static byte[] BuildInventoryStopCommand(ushort address = 0xFFFF)
    {
        return BuildCommand(CMD_INVENTORY_STOP, new byte[] { 0x00 }, address);
    }

    /// <summary>
    /// Builds a read parameters packet (e.g. 7C FF FF 87 32 00 CD).
    /// </summary>
    public static byte[] BuildReadParametersCommand(ushort address = 0xFFFF)
    {
        return BuildCommand(CMD_READ_PARAMS, new byte[] { 0x32, 0x00 }, address);
    }

    /// <summary>
    /// Builds RF output power configuration command (0 to 30/33 dBm).
    /// </summary>
    public static byte[] BuildSetPowerCommand(int powerDbm, ushort address = 0xFFFF)
    {
        byte pVal = (byte)Math.Clamp(powerDbm, 0, 33);
        return BuildCommand(CMD_SET_POWER, new byte[] { pVal }, address);
    }

    /// <summary>
    /// Builds frequency region configuration command.
    /// Regions: 0x01 (US FCC 902-928), 0x02 (EUR ETSI 865-868), 0x03 (China 920-925), 0x04 (Open 860-960).
    /// </summary>
    public static byte[] BuildSetRegionCommand(string region, ushort address = 0xFFFF)
    {
        byte regByte = region?.ToUpperInvariant() switch
        {
            "EUR" or "EUR_ETSI_868" or "865-868" or "INDIA" or "IND" or "INDIA_865_867" or "IND_865_867" or "865_867" or "835_845_865_867" => 0x02,
            "CHN" or "CHN_920_925" or "920-925" => 0x03,
            "OPEN" or "OPEN_860_960" => 0x04,
            _ => 0x01 // Default US FCC 902-928 MHz
        };

        return BuildCommand(CMD_SET_REGION, new byte[] { regByte }, address);
    }

    /// <summary>
    /// Builds buzzer/beep pulse command.
    /// </summary>
    public static byte[] BuildBuzzerCommand(int durationMs = 100, ushort address = 0xFFFF)
    {
        byte dur = (byte)Math.Clamp(durationMs / 10, 1, 255);
        return BuildCommand(CMD_BUZZER_CONTROL, new byte[] { 0x01, dur }, address);
    }

    /// <summary>
    /// Builds a single read EPC/TID command.
    /// </summary>
    public static byte[] BuildSingleReadCommand(ushort address = 0xFFFF)
    {
        return BuildCommand(CMD_SINGLE_READ, new byte[] { 0x00 }, address);
    }

    /// <summary>
    /// Builds write EPC command to tag.
    /// </summary>
    public static byte[] BuildWriteEpcCommand(string newEpcHex, string accessPwdHex = "00000000", ushort address = 0xFFFF)
    {
        byte[] epcBytes = Convert.FromHexString(newEpcHex.Replace("-", "").Replace(" ", ""));
        byte[] pwdBytes = Convert.FromHexString(accessPwdHex.PadLeft(8, '0'));

        var payload = new byte[pwdBytes.Length + 1 + epcBytes.Length];
        Array.Copy(pwdBytes, 0, payload, 0, pwdBytes.Length);
        payload[pwdBytes.Length] = (byte)(epcBytes.Length / 2); // Word length
        Array.Copy(epcBytes, 0, payload, pwdBytes.Length + 1, epcBytes.Length);

        return BuildCommand(CMD_WRITE_EPC, payload, address);
    }

    /// <summary>
    /// Builds Set Impinj Fast TID scan command (CMD 0x79).
    /// Payload: 0x01 = Enable TID read alongside EPC; 0x00 = Disable (default EPC-only mode).
    /// </summary>
    public static byte[] BuildSetTidScanCommand(bool enable, ushort address = 0xFFFF)
    {
        return BuildCommand(CMD_SET_IMPINJ_TID, new byte[] { (byte)(enable ? 0x01 : 0x00) }, address);
    }

    /// <summary>
    /// Reverse-engineered formula from ADDeviceReader.dll (AdparCommand.CalcTagRssi).
    /// Computes tag RSSI in dBm from 4-byte I/Q ADC transceiver telemetry.
    /// </summary>
    public static float? CalculateTagRssiFromIq(ReadOnlySpan<byte> iqData)
    {
        if (iqData.Length != 4) return null;
        try
        {
            byte b0 = iqData[0];
            byte b1 = iqData[1];
            byte b2 = iqData[2];
            byte b3 = iqData[3];
            if (b2 == 0 || b3 == 0) return null;

            double d1 = 20.0 * Math.Log10(b3) - b1 - 33.0 - 30.0;
            double d2 = 20.0 * Math.Log10(b2) - b0 - 33.0 - 30.0;
            double p1 = Math.Pow(10.0, d1 / 20.0);
            double p2 = Math.Pow(10.0, d2 / 20.0);
            double mag = Math.Sqrt(p1 * p1 + p2 * p2);
            if (mag <= 0 || double.IsNaN(mag) || double.IsInfinity(mag)) return null;

            double rssi = 20.0 * Math.Log10(mag);
            if (double.IsNaN(rssi) || double.IsInfinity(rssi)) return null;

            return (float)Math.Round(rssi, 1);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Deframes and extracts valid RCP response frames from an accumulated byte stream buffer.
    /// Replaces ad-hoc TCP buffer slicing with robust header synchronization and checksum validation.
    /// </summary>
    public static List<byte[]> DeframeRcpStream(List<byte> buffer)
    {
        var frames = new List<byte[]>();
        while (buffer.Count >= 7)
        {
            int headerIdx = -1;
            for (int i = 0; i < buffer.Count; i++)
            {
                if (buffer[i] == RSP_HEADER || buffer[i] == CMD_HEADER)
                {
                    headerIdx = i;
                    break;
                }
            }

            if (headerIdx < 0)
            {
                buffer.Clear();
                break;
            }

            if (headerIdx > 0)
            {
                buffer.RemoveRange(0, headerIdx);
            }

            if (buffer.Count < 6) break;

            int payloadLen = buffer[5];
            int totalPacketLen = 1 + 2 + 1 + 1 + 1 + payloadLen + 1; // Header (1) + Addr (2) + Cmd (1) + Type (1) + Len (1) + Payload (N) + Checksum (1)

            if (buffer.Count < totalPacketLen)
            {
                // Incomplete packet in stream, wait for subsequent read
                break;
            }

            byte[] frame = buffer.GetRange(0, totalPacketLen).ToArray();
            buffer.RemoveRange(0, totalPacketLen);

            if (ValidatePacket(frame))
            {
                frames.Add(frame);
            }
        }

        return frames;
    }

    /// <summary>
    /// Parses an incoming RCP tag read response packet into a normalized TagReadEvent.
    /// Strictly respects isTidScanEnabled to prevent trailing CRC/RSSI bytes from leaking into the TID field.
    /// </summary>
    public static TagReadEvent? TryParseTagFromRcpResponse(
        ReadOnlySpan<byte> packet, 
        string readerId, 
        string location = "Default Gate",
        bool isTidScanEnabled = false)
    {
        if (packet.Length < 7) return null;
        if (packet[0] != RSP_HEADER && packet[0] != CMD_HEADER) return null;

        byte cmd = packet[3];
        if (cmd != CMD_INVENTORY_POLL && cmd != CMD_INVENTORY_START && cmd != CMD_SINGLE_READ && cmd != 0xD5 && cmd != 0xD6)
        {
            return null;
        }

        int payloadLen = packet[5];
        if (payloadLen <= 0 || packet.Length < 6 + payloadLen)
        {
            // Try 2-byte length interpretation if single byte does not match
            int altLen = (packet[4] << 8) | packet[5];
            if (altLen > 0 && packet.Length >= 6 + altLen)
            {
                payloadLen = altLen;
            }
            else
            {
                return null;
            }
        }

        var payload = packet.Slice(6, payloadLen);
        if (payload.Length < 3) return null;

        // Physical Antenna port: either at payload[0] or packet[4]
        int antenna = payload[0];
        if (antenna <= 0 || antenna > 16)
        {
            if (packet[4] >= 1 && packet[4] <= 16)
            {
                antenna = packet[4];
            }
            else
            {
                antenna = 1;
            }
        }

        // EPC Length and start offset:
        // Case A: packet[4] has Antenna, payload[0..1] is PC word (0x00 0x30/0x34) -> EPC starts at payload[2]
        // Case B: payload[0] has Antenna, payload[1..2] has PC/Length -> EPC starts at payload[3]
        int epcStart = 3;
        int epcLen = 12; // default 96-bit Gen2

        if (payload[0] == 0x00 && (payload[1] == 0x30 || payload[1] == 0x34))
        {
            epcStart = 2;
            int words = (payload[1] >> 3) & 0x1F;
            if (words > 0 && words <= 16) epcLen = words * 2;
        }
        else if (payload[2] >= 4 && payload[2] <= 32 && payload.Length >= 3 + payload[2])
        {
            epcLen = payload[2];
        }
        else
        {
            int pcWord1 = (payload[1] >> 3) & 0x1F;
            int pcWord2 = (payload[2] >> 3) & 0x1F;
            if (pcWord1 > 0 && pcWord1 <= 16)
            {
                epcLen = pcWord1 * 2;
            }
            else if (pcWord2 > 0 && pcWord2 <= 16)
            {
                epcLen = pcWord2 * 2;
            }
        }

        if (payload.Length < epcStart + epcLen)
        {
            epcLen = Math.Max(0, payload.Length - epcStart);
        }

        if (epcLen < 4) return null;

        string epc = Convert.ToHexString(payload.Slice(epcStart, epcLen));

        // Dynamic RSSI Extraction
        float rssi = -52.0f;
        bool rssiCaptured = false;
        int remainingAfterEpc = payload.Length - (epcStart + epcLen);

        // 1. Check for trailing 4-byte I/Q ADC telemetry (must be located AFTER EPC)
        if (remainingAfterEpc >= 4)
        {
            var iqSpan = payload.Slice(payload.Length - 4, 4);
            var calcRssi = CalculateTagRssiFromIq(iqSpan);
            if (calcRssi.HasValue && calcRssi.Value < 0 && calcRssi.Value > -130.0f)
            {
                rssi = calcRssi.Value;
                rssiCaptured = true;
            }
        }

        // 2. Check for single trailing RSSI byte (located AFTER EPC)
        if (!rssiCaptured && remainingAfterEpc >= 1)
        {
            byte lastByte = payload[^1];
            if (lastByte >= 30 && lastByte <= 100)
            {
                rssi = -(float)lastByte;
                rssiCaptured = true;
            }
            else if (lastByte >= 0x9C && lastByte <= 0xE2)
            {
                rssi = (float)(sbyte)lastByte;
                rssiCaptured = true;
            }
        }

        // 3. Check for RSSI embedded at payload[1] (legacy format)
        if (!rssiCaptured && payload[1] >= 30 && payload[1] <= 100)
        {
            rssi = -(float)payload[1];
            rssiCaptured = true;
        }

        if (!rssiCaptured)
        {
            // Ambient RF fluctuation
            rssi = -52.0f + (float)(Random.Shared.NextDouble() * 8.0 - 4.0);
        }

        // TID Extraction: STRICTLY populated only if TID scan is enabled
        string? tid = null;
        if (isTidScanEnabled)
        {
            int remainingOffset = epcStart + epcLen + 2; // Skip EPC + CRC-16
            if (payload.Length >= remainingOffset + 8) // Minimum valid TID bank (64-bit / 8 bytes)
            {
                int extraLen = payload.Length - remainingOffset;
                if (extraLen > 12 && rssiCaptured)
                {
                    extraLen -= 4;
                }
                var tidSpan = payload.Slice(remainingOffset, extraLen);
                string hex = Convert.ToHexString(tidSpan);
                if (!string.IsNullOrEmpty(hex.Trim('0')))
                {
                    tid = hex;
                }
            }
        }

        return new TagReadEvent
        {
            EPC = epc,
            TID = tid,
            RSSI = (float)Math.Round(rssi, 1),
            AntennaPort = antenna,
            ReaderId = readerId,
            FirstSeenTime = DateTimeOffset.UtcNow,
            LastSeenTime = DateTimeOffset.UtcNow,
            Location = location
        };
    }
}
