# OpenRFID Middleware - Project Knowledge & Architecture Guide

## Overview
OpenRFID Middleware is an enterprise-grade, high-performance, vendor-neutral RFID middleware built with **.NET 10**. It normalizes raw RFID tag reads across heterogeneous reader protocols, executes filtering/deduplication pipelines, buffers reads offline during network drops, dispatches upstream, and provides a real-time web management interface.

---

## Solution Structure (`OpenRFID.slnx`)

```
OpenRFID Middleware/
├── .codebase-memory/            # Persistent codebase-memory graph database (.codebase-memory/graph.db.zst)
├── src/
│   ├── OpenRFID.Core.Abstractions/  # Core domain contracts, TagReadEvent, IReaderConnection, IReaderHardwareOperations
│   ├── OpenRFID.Core.Engine/        # MiddlewareOrchestrator, ReaderHealthWatchdog, ConfigurationService, Discovery
│   ├── OpenRFID.Core.Pipeline/      # TagPipeline, SlidingWindowFilter, DailyUniqueFilter, ScheduleFilter, MetadataFilter
│   ├── OpenRFID.Core.Dispatch/      # HttpTagDispatcher, batching, Liquid/Handlebars payload formatting
│   ├── OpenRFID.Core.Storage/       # SQLite WAL-mode offline queue buffer (IOfflineQueueStorage)
│   ├── OpenRFID.Simulator/          # Virtual RFID generator & emulator
│   ├── OpenRFID.Management.Api/     # Web API & WebSockets host (/ws/tags, /ws/logs)
│   │   └── wwwroot/                 # Vanilla JS/CSS Dashboard (index.html, app.js, app.css)
│   └── plugins/
│       ├── OpenRFID.Plugins.Identium/  # Identium/IW4A RCP protocol connection & hardware operations
│       ├── OpenRFID.Plugins.LLRP/      # LLRP protocol connection
│       ├── OpenRFID.Plugins.Zebra/     # Zebra FX series SDK/connection
│       ├── OpenRFID.Plugins.Impinj/    # Impinj Octane SDK connection
│       ├── OpenRFID.Plugins.Sockets/   # Raw TCP/UDP socket reader connection
│       ├── OpenRFID.Plugins.Serial/    # RS232 / RS485 COM port reader connection
│       └── OpenRFID.Plugins.MQTT/      # MQTT reader broker listener
└── tests/                              # XUnit integration, unit, E2E, and stress test suites
```

---

## Key Abstractions & Conventions

* **Normalized Tag Event (`TagReadEvent`)**:
  * Properties: `EPC`, `TID`, `UserMemory`, `AntennaPort`, `RSSI`, `ReadCount`, `FirstSeenTime`, `LastSeenTime`, `ReaderId`, `Location`, `ExtraMetadata`.
  * Every reader plugin maps its raw protocol packets into this unified record.

* **Reader Hardware Control (`IReaderHardwareOperations`)**:
  * Extended interface implemented by plugins supporting low-level controls (e.g., `IdentiumReaderConnection`).
  * Capabilities: RF power adjustment (0-33 dBm), frequency region switching, read/write work modes, buzzer/GPIO trigger, single read, EPC memory write, and TID memory toggle.

* **Live Telemetry & Dashboard Table**:
  * In `wwwroot/index.html` & `app.js`:
    * Table columns: `First Scan`, `Last Scan`, `EPC`, `TID`, `Reader ID`, `Antenna`, `RSSI`, `Read Count`, `Status`.
    * **Sorting Rule**: Ordered in **Ascending** order by `First Scan` time (earliest read stays locked at the top, subsequent new reads appended in chronological order).
* **OEM / Identium / IW4A Protocol (RCP & ADSDK)**:
  * Reference guide: `docs/02-guides/REVERSED_OEM_READER_PROTOCOL.md`.
  * Frame format: `[Header: 0xCC/0x7C] [Address: 2B] [Cmd: 1B] [Type: 1B] [PayloadLen: 1B] [Payload: N B] [Checksum: 1B]`.
  * Physical Antenna port is located at `payload[0]` (never use command code `frame[3]`).
  * EPC length is decoded from Gen2 Protocol Control (PC) word at `payload[1..2]`: `((pc >> 3) & 0x1F) * 2` bytes.
  * Real-time dynamic RSSI is calculated from the 4 trailing I/Q ADC transceiver samples (`CalculateTagRssiFromIq` in `RcpPacketHelper.cs`), matching `AdparCommand.CalcTagRssi`.
  * TID is strictly populated **only** when `EnableTidScan` is `true`. When OFF, `TID` must remain `null` (never treat trailing CRC, RSSI or subsequent frame headers as TID).
  * Stream Deframing: `RcpPacketHelper.DeframeRcpStream` handles TCP/Serial stream fragmentation, packet concatenation, and noise synchronization.

---

## Build, Test & Run Commands
* Build solution: `dotnet build`
* Run test suites: `dotnet test --no-build`
* Run management API: `dotnet run --project src/OpenRFID.Management.Api`
