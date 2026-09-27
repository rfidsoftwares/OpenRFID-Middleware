# Reverse-Engineered OEM Reader Protocol (RCP / ADSDK / IW4A) Specification

## Executive Summary
This document provides the permanent, canonical technical specification for the OEM Reader Control Protocol (RCP) implemented by **Identium**, **IW4A**, **Microchip**, and **ADSDK (ADDeviceReader.dll)** RFID readers.

It explains the frame layout, stream framing, antenna port identification, EPC length decoding, the mathematical algorithm for computing real-time RSSI from transceiver ADC samples, and tag identification bank (TID) handling.

---

## 1. Physical & Transport Framing

All communications follow the binary packet framing below:

```
+-----------+--------------+-----------+----------+---------------+----------------+----------------+
| Preamble  | Address      | Code      | Type     | PayloadLength | Payload        | Checksum       |
| (1 byte)  | (2 bytes)    | (1 byte)  | (1 byte) | (1 byte)      | (N bytes)      | (1 byte)       |
+-----------+--------------+-----------+----------+---------------+----------------+----------------+
```

### Byte Field Definitions:
1. **Preamble (Byte 0)**:
   - Host to Reader (Command): `0x7C`
   - Reader to Host (Response): `0xCC`
2. **Address (Bytes 1-2)**:
   - 16-bit reader address, big-endian (typically `0xFF 0xFF` for broadcast).
3. **Command Code (Byte 3)**:
   - `0x20`: Inventory Poll / Active scan response (`CMD_INVENTORY_POLL`)
   - `0xD6`: Inventory Continuous Start (`CMD_INVENTORY_START`)
   - `0xD7`: Inventory Stop (`CMD_INVENTORY_STOP`)
   - `0xEE`: Single Tag Read (`CMD_SINGLE_READ`)
   - `0x87`: Read Hardware Parameters (`CMD_READ_PARAMS`)
   - `0xB7`: Set RF Power (`CMD_SET_POWER`)
   - `0x22`: Set Frequency Region (`CMD_SET_REGION`)
   - `0x79`: Impinj FastTID Scan (`CMD_SET_IMPINJ_TID`)
   - `0x33`: Buzzer / GPIO Trigger (`CMD_BUZZER_CONTROL`)
   - `0xEC`: Write EPC Memory (`CMD_WRITE_EPC`)
4. **Type / Sub-command (Byte 4)**:
   - Status or sub-command code (typically `0x00`).
5. **Payload Length (Byte 5)**:
   - Single-byte unsigned length $N$ representing the number of payload bytes following.
   - Total packet length = $7 + N$ bytes.
6. **Payload (Bytes 6 to $6 + N - 1$)**:
   - Tag telemetry data (detailed below).
7. **Checksum (Last Byte)**:
   - 8-bit two's complement checksum calculated over all preceding bytes:
     $$\text{Checksum} = (-\sum_{i=0}^{K-1} \text{Byte}[i]) \pmod{256}$$
   - Validation passes when:
     $$(\sum_{i=0}^{K-1} \text{Byte}[i] + \text{Checksum}) \pmod{256} == 0$$

---

## 2. Inventory Response Payload Anatomy

For standard Gen2 inventory responses (`Code == 0x20` or `0xD6`):

```
+---------------+----------------+-------------------+-----------------+------------------------+
| Antenna Port  | PC Word        | EPC Data          | CRC-16          | RSSI Telemetry (IQ)    |
| (1 byte)      | (2 bytes)      | (2 * WordCount B) | (2 bytes)       | (4 bytes or 1 byte)    |
+---------------+----------------+-------------------+-----------------+------------------------+
| payload[0]    | payload[1..2]  | payload[3..3+len] | payload[...]    | payload[N-4 .. N-1]    |
+---------------+----------------+-------------------+-----------------+------------------------+
```

### 2.1 Antenna Port (`payload[0]`)
- Contains the physical antenna port index (e.g. `0x01` for Port 1, `0x02` for Port 2, etc.).
- **Prior Bug Resolution**: Previously, the parser mistakenly read `frame[3]` (which is Command Code `0x20` = 32 decimal or `0xD7` = 215 decimal) as the Antenna, causing the UI to falsely display `Port 32` or `Port 215`. The true physical antenna is located at `payload[0]`.

### 2.2 Protocol Control (PC) Word & EPC Length (`payload[1..2]`)
- In ISO18000-6C Gen2, bits 15–11 of the PC word define the EPC length in 16-bit words:
  $$\text{WordCount} = (\text{PC}_{\text{MSB}} \gg 3) \ \& \ 0x1F$$
  $$\text{EpcByteLength} = \text{WordCount} \times 2$$
- For standard 96-bit Gen2 tags, $\text{WordCount} = 6$, resulting in a 12-byte EPC.
- **Prior Bug Resolution**: Previously, the parser read `payload[2]` as a literal byte length. In little-endian representations where `payload[2]` was `0x30` (48 in decimal), the parser expected a 48-byte EPC. Because `payload.Length` was only 18, it fell back to slicing from index 0, corrupting the EPC with the antenna and PC bytes (e.g. `02120030...`).

### 2.3 Tag Identification (TID) Rules
- Standard inventory packets (`0x20`) **do not contain a TID bank** unless Silicon FastTID mode (`0x79`) or a specific multi-bank read command is enabled on hardware.
- When `EnableTidScan` is `false`, `TID` must remain strictly `null`.
- **Prior Bug Resolution**: Previously, the reader connection sliced `frame[16..28]`. Because the buffer contained trailing CRC, RSSI transceiver samples, and the preamble of the subsequent frame (`F5 CC FF FF`), non-zero bytes were falsely populated into the TID column as `00FEF831488CA599F5CCFFFF`.

---

## 3. Reverse-Engineered RSSI Algorithm

Disassembly of `ADSDK.Device.Reader.Adpar.AdparCommand.CalcTagRssi` revealed the exact mathematical transformation used to derive dynamic RF signal strength (dBm) from the 4-byte In-phase / Quadrature (I/Q) ADC telemetry (`b0, b1, b2, b3`):

### Mathematical Formulation
Given the 4 trailing bytes:
- $b_0 = \text{iqData}[0]$
- $b_1 = \text{iqData}[1]$
- $b_2 = \text{iqData}[2]$
- $b_3 = \text{iqData}[3]$

1. **Calculate Intermediate Decibel Powers**:
   $$d_1 = 20 \log_{10}(b_3) - b_1 - 33.0 - 30.0$$
   $$d_2 = 20 \log_{10}(b_2) - b_0 - 33.0 - 30.0$$

2. **Convert to Linear Power Ratios**:
   $$p_1 = 10^{d_1 / 20.0}$$
   $$p_2 = 10^{d_2 / 20.0}$$

3. **Compute Composite Magnitude**:
   $$\text{mag} = \sqrt{p_1^2 + p_2^2}$$

4. **Derive Received Signal Strength (dBm)**:
   $$\text{RSSI} = 20 \log_{10}(\text{mag})$$

### Verification Vector:
- **Input Bytes**: `[0x48, 0x8C, 0xA5, 0x99]`
- $b_0 = 72$, $b_1 = 140$, $b_2 = 165$, $b_3 = 153$
- $d_1 = 20 \log_{10}(153) - 140 - 63 = 43.69 - 203 = -159.31$
- $d_2 = 20 \log_{10}(165) - 72 - 63 = 44.35 - 135 = -90.65$
- $p_1 \approx 0$
- $p_2 = 10^{-4.5325} = 2.934 \times 10^{-5}$
- $\text{mag} = 2.934 \times 10^{-5}$
- $\text{RSSI} = 20 \log_{10}(2.934 \times 10^{-5}) = \mathbf{-90.7\text{ dBm}}$
- **Prior Bug Resolution**: Previously, the connection evaluated `-(float)frame[2]`. Because `frame[2]` was `0xFF` (255 decimal, broadcast address), RSSI was permanently locked at `-(float)255 = -255.0 dBm`.

---

## 4. TCP / Serial Stream Deframing

TCP is a streaming protocol without packet boundaries. Sockets deliver variable chunks that can contain:
1. Leading noise / fragmented frames.
2. Multiple concatenated complete frames in one read.
3. Partial frames needing accumulation.

### Implementation:
The middleware uses `RcpPacketHelper.DeframeRcpStream(List<byte> buffer)` which:
1. Scans for the response preamble `0xCC` or `0x7C`.
2. Discards any unaligned bytes preceding the preamble.
3. Reads `payloadLen = buffer[5]`.
4. Calculates expected packet size $K = 7 + \text{payloadLen}$.
5. If $\text{buffer.Count} < K$, halts until more bytes arrive.
6. Validates the 8-bit checksum; if valid, emits the frame and trims the buffer.
7. Iterates until all full packets in the batch are extracted.
