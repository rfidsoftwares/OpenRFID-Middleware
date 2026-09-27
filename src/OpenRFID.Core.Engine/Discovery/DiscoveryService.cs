using System.Diagnostics;
using System.IO.Ports;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using OpenRFID.Core.Abstractions.Discovery;

namespace OpenRFID.Core.Engine.Discovery;

public sealed class DiscoveryService : IDiscoveryService
{
    private static readonly int[] DefaultRfidPorts = [6000, 5084, 5000, 4001, 8088];

    public Task<IReadOnlyList<DiscoveredUsbDevice>> GetAvailableUsbDevicesAsync(CancellationToken ct = default)
    {
        var devices = new List<DiscoveredUsbDevice>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Enumerate standard Virtual COM ports (e.g. COM1, COM3, /dev/ttyUSB0)
        try
        {
            string[] portNames = SerialPort.GetPortNames();
            foreach (var name in portNames.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p))
            {
                bool isAvailable = false;
                try
                {
                    using var testPort = new SerialPort(name);
                    testPort.Open();
                    isAvailable = testPort.IsOpen;
                    testPort.Close();
                }
                catch
                {
                    isAvailable = false;
                }

                devices.Add(new DiscoveredUsbDevice
                {
                    DeviceName = $"Serial / Virtual COM Port ({name})",
                    ConnectionType = "Virtual COM Port",
                    PortOrPath = name,
                    HardwareId = name,
                    Manufacturer = "Standard COM Port",
                    IsAvailable = isAvailable,
                    SuggestedProvider = "Serial",
                    SupportedBaudRates = [9600, 19200, 38400, 57600, 115200]
                });
                seenKeys.Add(name);
            }
        }
        catch
        {
            // Ignore serial port scan exceptions
        }

        // 2. On Windows, scan Registry for USB HID and Direct USB RFID / Scanner devices
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                ScanWindowsRegistryUsbDevices(devices, seenKeys);
            }
            catch
            {
                // Fallback if registry access is limited
            }
        }

        return Task.FromResult<IReadOnlyList<DiscoveredUsbDevice>>(devices);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void ScanWindowsRegistryUsbDevices(List<DiscoveredUsbDevice> devices, HashSet<string> seenKeys)
    {
        string[] enumPaths = [@"SYSTEM\CurrentControlSet\Enum\USB", @"SYSTEM\CurrentControlSet\Enum\HID"];

        foreach (var basePath in enumPaths)
        {
            using var baseKey = Registry.LocalMachine.OpenSubKey(basePath);
            if (baseKey == null) continue;

            foreach (var subKeyName in baseKey.GetSubKeyNames())
            {
                using var subKey = baseKey.OpenSubKey(subKeyName);
                if (subKey == null) continue;

                foreach (var instanceName in subKey.GetSubKeyNames())
                {
                    using var instanceKey = subKey.OpenSubKey(instanceName);
                    if (instanceKey == null) continue;

                    string deviceGroupKey = subKeyName.ToUpperInvariant();
                    if (!seenKeys.Add(deviceGroupKey)) continue;

                    string deviceDesc = instanceKey.GetValue("DeviceDesc")?.ToString() ?? "";
                    string friendlyName = instanceKey.GetValue("FriendlyName")?.ToString() ?? "";
                    string mfg = instanceKey.GetValue("Mfg")?.ToString() ?? "";
                    string locationInfo = instanceKey.GetValue("LocationInformation")?.ToString() ?? "";

                    // Clean up device descriptor strings like "@input.inf,%hid.devicedesc%;USB Input Device"
                    if (deviceDesc.Contains(';'))
                    {
                        deviceDesc = deviceDesc[(deviceDesc.IndexOf(';') + 1)..];
                    }

                    string combined = $"{subKeyName}\\{instanceName} {deviceDesc} {friendlyName} {mfg} {locationInfo}".ToUpperInvariant();

                    // Identify RFID Readers, USB Scanners, Microchip, FTDI, CH340, CP210, etc.
                    bool isTargetDevice = combined.Contains("04D8") || // Microchip Technology (AD-IW0A / HID_300)
                                          combined.Contains("1A86") || // CH340
                                          combined.Contains("10C4") || // Silicon Labs CP210x
                                          combined.Contains("0403") || // FTDI
                                          combined.Contains("067B") || // Prolific
                                          combined.Contains("RFID") ||
                                          combined.Contains("READER") ||
                                          combined.Contains("SCANNER") ||
                                          combined.Contains("AD-IW0A") ||
                                          combined.Contains("HID_300") ||
                                          combined.Contains("UHF");

                    if (isTargetDevice)
                    {
                        string displayName = friendlyName;
                        if (string.IsNullOrWhiteSpace(displayName))
                        {
                            if (combined.Contains("04D8") && combined.Contains("033F"))
                                displayName = "Microchip AD-IW0A / HID_300 USB RFID Reader";
                            else if (combined.Contains("04D8"))
                                displayName = "Microchip USB RFID Scanner (HID)";
                            else if (combined.Contains("1A86"))
                                displayName = "CH340 USB-to-Serial RFID Device";
                            else if (combined.Contains("10C4"))
                                displayName = "Silicon Labs CP210x RFID Adapter";
                            else if (combined.Contains("0403"))
                                displayName = "FTDI USB Serial RFID Device";
                            else
                                displayName = !string.IsNullOrWhiteSpace(deviceDesc) ? deviceDesc : subKeyName;
                        }

                        string connType = basePath.Contains("HID") || combined.Contains("HID")
                            ? "USB HID Scanner"
                            : "USB PnP Device";

                        string manufacturerName = !string.IsNullOrWhiteSpace(mfg) && !mfg.StartsWith('@')
                            ? mfg
                            : (combined.Contains("04D8") ? "Microchip Technology Inc." : "USB RFID Vendor");

                        string provider = combined.Contains("04D8") || combined.Contains("IDENTIUM")
                            ? "Identium"
                            : "Serial";

                        devices.Add(new DiscoveredUsbDevice
                        {
                            DeviceName = displayName,
                            ConnectionType = connType,
                            PortOrPath = subKeyName,
                            HardwareId = subKeyName,
                            Manufacturer = manufacturerName,
                            IsAvailable = true,
                            SuggestedProvider = provider,
                            SupportedBaudRates = [9600, 57600, 115200]
                        });
                    }
                }
            }
        }
    }

    public IReadOnlyList<string> GetLocalSubnets()
    {
        var subnets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var ifaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(i => i.OperationalStatus == OperationalStatus.Up &&
                            i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .OrderByDescending(i => i.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || i.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                .ThenBy(i => i.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
                             i.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                             i.Name.Contains("vEthernet", StringComparison.OrdinalIgnoreCase) ||
                             i.Description.Contains("WSL", StringComparison.OrdinalIgnoreCase));

            foreach (var iface in ifaces)
            {
                var ipProps = iface.GetIPProperties();
                foreach (var unicast in ipProps.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        var bytes = unicast.Address.GetAddressBytes();
                        // Ignore APIPA 169.254.x.x
                        if (bytes[0] == 169 && bytes[1] == 254) continue;

                        if (bytes.Length == 4)
                        {
                            string subnetPrefix = $"{bytes[0]}.{bytes[1]}.{bytes[2]}";
                            subnets.Add(subnetPrefix);
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore network interface query exceptions
        }

        if (subnets.Count == 0)
        {
            subnets.Add("192.168.1");
            subnets.Add("192.168.0");
        }

        return subnets.OrderByDescending(s => s.StartsWith("192.168") || s.StartsWith("10.")).ToList();
    }

    public async Task<DiscoveredNetworkDevice?> ProbeEndpointAsync(
        string ipAddress,
        int port,
        int timeoutMs = 500,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            await client.ConnectAsync(ipAddress, port, cts.Token);
            sw.Stop();

            if (client.Connected)
            {
                string? hostName = null;
                try
                {
                    var hostEntry = await Dns.GetHostEntryAsync(ipAddress);
                    hostName = hostEntry.HostName;
                }
                catch { }

                var (suggestedProvider, protocolName) = IdentifyProviderFromPort(port);

                return new DiscoveredNetworkDevice
                {
                    IpAddress = ipAddress,
                    Port = port,
                    SuggestedProvider = suggestedProvider,
                    ProtocolName = protocolName,
                    ResponseTimeMs = sw.ElapsedMilliseconds,
                    HostName = hostName
                };
            }
        }
        catch { }

        return null;
    }

    public async Task<LanScanResult> ScanLanAsync(LanScanRequest? request = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        request ??= new LanScanRequest();

        string subnet = string.IsNullOrWhiteSpace(request.Subnet)
            ? GetLocalSubnets().FirstOrDefault() ?? "192.168.1"
            : request.Subnet.Trim().TrimEnd('.');

        int start = Math.Clamp(request.StartIp, 1, 254);
        int end = Math.Clamp(request.EndIp, start, 254);
        int timeout = Math.Clamp(request.TimeoutMs, 50, 3000);
        int[] ports = request.TargetPorts is { Count: > 0 } ? request.TargetPorts.ToArray() : DefaultRfidPorts;

        var discoveredDevices = new List<DiscoveredNetworkDevice>();
        var lockObj = new object();
        int totalProbed = 0;

        // 1. Run UDP Broadcast Discovery for OEM UHF RFID network modules (NetTranU / AD-NU on UDP port 1500)
        try
        {
            var udpDevices = await DiscoverUdpBroadcastReadersAsync(Math.Clamp(timeout, 500, 1500), ct);
            discoveredDevices.AddRange(udpDevices);
        }
        catch { }

        using var semaphore = new SemaphoreSlim(64);
        var tasks = new List<Task>();

        for (int i = start; i <= end; i++)
        {
            string ip = $"{subnet}.{i}";
            foreach (int port in ports)
            {
                Interlocked.Increment(ref totalProbed);
                tasks.Add(Task.Run(async () =>
                {
                    await semaphore.WaitAsync(ct);
                    try
                    {
                        var dev = await ProbeEndpointAsync(ip, port, timeout, ct);
                        if (dev != null)
                        {
                            lock (lockObj)
                            {
                                discoveredDevices.Add(dev);
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        semaphore.Release();
                    }
                }, ct));
            }
        }

        await Task.WhenAll(tasks);
        sw.Stop();

        return new LanScanResult
        {
            ScannedSubnet = subnet,
            TotalProbed = totalProbed,
            Devices = discoveredDevices.OrderBy(d => d.IpAddress).ThenBy(d => d.Port).ToList(),
            DurationMs = sw.ElapsedMilliseconds
        };
    }

    private static (string SuggestedProvider, string ProtocolName) IdentifyProviderFromPort(int port)
    {
        return port switch
        {
            6000 => ("Identium", "Identium / Chinese OEM UHF Protocol (Port 6000)"),
            5084 => ("LLRP", "LLRP Reader Protocol (Impinj / Alien / Zebra)"),
            5000 => ("Sockets", "TCP Raw Socket RFID Stream (Port 5000)"),
            4001 => ("Sockets", "Serial-to-Ethernet TCP Converter (Port 4001)"),
            8088 => ("Sockets", "TCP RFID Stream (Port 8088)"),
            9090 => ("Identium", "Identium 4-Port Fixed Reader Protocol (Port 9090)"),
            80 => ("Zebra", "Zebra / Web-Managed Reader HTTP (Port 80)"),
            443 => ("Zebra", "Secure Reader Web Management HTTPS (Port 443)"),
            _ => ("Sockets", $"Custom TCP Port ({port})")
        };
    }

    private static async Task<List<DiscoveredNetworkDevice>> DiscoverUdpBroadcastReadersAsync(int timeoutMs = 800, CancellationToken ct = default)
    {
        var list = new List<DiscoveredNetworkDevice>();

        // 1. Discover OEM / NetTranU Readers on Port 1500
        try
        {
            using var client = new UdpClient();
            client.EnableBroadcast = true;

            var endpoint = new IPEndPoint(IPAddress.Broadcast, 1500);
            byte[] payload = [0xFF, 0x01, 0x01, 0x02];
            await client.SendAsync(payload, payload.Length, endpoint);

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs && !ct.IsCancellationRequested)
            {
                using var cts = new CancellationTokenSource(Math.Max(100, timeoutMs - (int)sw.ElapsedMilliseconds));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, cts.Token);
                try
                {
                    var result = await client.ReceiveAsync(linked.Token);
                    var data = result.Buffer;
                    if (data.Length >= 15 && data[0] == 0xFF)
                    {
                        string ip = $"{data[5]}.{data[6]}.{data[7]}.{data[8]}";
                        string mac = Convert.ToHexString(data, 9, 6);
                        string devName = "AD-NU Network RFID Module";
                        if (data.Length >= 30)
                        {
                            devName = System.Text.Encoding.ASCII.GetString(data, 19, Math.Min(16, data.Length - 19)).Trim('\0', ' ');
                        }

                        list.Add(new DiscoveredNetworkDevice
                        {
                            IpAddress = ip,
                            Port = 49152,
                            SuggestedProvider = "Identium",
                            ProtocolName = $"AD-NU / NetTranU Broadcast ({devName})",
                            ResponseTimeMs = sw.ElapsedMilliseconds,
                            HostName = $"{devName} (MAC: {mac})"
                        });
                    }
                }
                catch (OperationCanceledException) { break; }
                catch { break; }
            }
        }
        catch { }

        // 2. Discover Identium 4-Port Fixed Readers via Multicast 230.1.1.116:9091
        try
        {
            using var mClient = new UdpClient();
            mClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            mClient.Client.Bind(new IPEndPoint(IPAddress.Any, 9091));
            var mGroup = IPAddress.Parse("230.1.1.116");
            mClient.JoinMulticastGroup(mGroup);

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs && !ct.IsCancellationRequested)
            {
                using var cts = new CancellationTokenSource(Math.Max(100, timeoutMs - (int)sw.ElapsedMilliseconds));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, cts.Token);
                try
                {
                    var result = await mClient.ReceiveAsync(linked.Token);
                    string beacon = System.Text.Encoding.ASCII.GetString(result.Buffer);
                    if (beacon.Contains("RFID_READER_INFORMATION", StringComparison.OrdinalIgnoreCase))
                    {
                        // Format: ^RFID_READER_INFORMATION:...;IP:192.168.1.116;MASK:...;MAC:...;PORT:9090;MODE:SERVER;$
                        string ip = result.RemoteEndPoint.Address.ToString();
                        int port = 9090;
                        string mac = string.Empty;

                        var parts = beacon.Trim('^', '$').Split(';');
                        foreach (var part in parts)
                        {
                            var kv = part.Split(':');
                            if (kv.Length >= 2)
                            {
                                string key = kv[0].Trim().ToUpperInvariant();
                                string val = kv[1].Trim();
                                if (key == "IP" && !string.IsNullOrWhiteSpace(val)) ip = val;
                                else if (key == "PORT" && int.TryParse(val, out int p)) port = p;
                                else if (key == "MAC") mac = val;
                            }
                        }

                        if (!list.Any(d => d.IpAddress == ip && d.Port == port))
                        {
                            list.Add(new DiscoveredNetworkDevice
                            {
                                IpAddress = ip,
                                Port = port,
                                SuggestedProvider = "Identium",
                                ProtocolName = "Identium 4-Port Fixed Reader Protocol (Port 9090)",
                                ResponseTimeMs = sw.ElapsedMilliseconds,
                                HostName = string.IsNullOrEmpty(mac) ? "Identium 4-Port Fixed Reader" : $"Identium 4-Port (MAC: {mac})"
                            });
                        }
                    }
                }
                catch (OperationCanceledException) { break; }
                catch { break; }
            }
        }
        catch { }

        return list;
    }
}
