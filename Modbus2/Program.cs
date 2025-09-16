using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

// -----------------------------------
// Modeller
// -----------------------------------

public record GatewayConfig(string IpAddress, int Port, List<int> UnitIds);

public record EnergyData
{
    public string GatewayIp { get; init; }
    public int UnitId { get; init; }
    public DateTime Timestamp { get; init; }
    public float Voltage { get; init; }
    public float Current { get; init; }
    public float Power { get; init; }
    public uint Energy { get; init; }
    public float Frequency { get; init; }
    public float PowerFactor { get; init; }
    public byte Status { get; init; }
    public byte LoadPercentage { get; init; }
}

// -----------------------------------
// Simülatör
// -----------------------------------

public class ModbusGatewaySimulator : IDisposable
{
    private readonly List<TcpListener> _listeners = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Random _random = new();
    private readonly List<GatewayConfig> _gateways;

    public ModbusGatewaySimulator(List<GatewayConfig> gateways)
    {
        _gateways = gateways;
    }

    public async Task StartAsync()
    {
        foreach (var gw in _gateways)
        {
            var listener = new TcpListener(IPAddress.Parse(gw.IpAddress), gw.Port);
            _listeners.Add(listener);
            listener.Start();
            Console.WriteLine($"[Simülatör] Gateway başlatıldı: {gw.IpAddress}:{gw.Port} ({gw.UnitIds.Count} cihaz)");
            _ = Task.Run(() => AcceptClients(listener, gw.UnitIds, _cts.Token));
        }
        await Task.Delay(500);
    }

    private async Task AcceptClients(TcpListener listener, List<int> unitIds, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClient(client, unitIds, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Console.WriteLine($"[Simülatör] Listener hatası: {ex.Message}"); }
        }
    }

    private async Task HandleClient(TcpClient client, List<int> unitIds, CancellationToken ct)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                byte[] buffer = new byte[12];
                int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length, ct);

                if (bytesRead >= 12)
                {
                    int unitId = buffer[6];
                    if (!unitIds.Contains(unitId)) return;

                    byte[] response = GenerateEnergyDataResponse(buffer, unitId);
                    await stream.WriteAsync(response, 0, response.Length, ct);
                }
            }
        }
        catch (Exception ex) { Console.WriteLine($"[Simülatör] Client hatası: {ex.Message}"); }
    }

    private byte[] GenerateEnergyDataResponse(byte[] request, int unitId)
    {
        byte[] response = new byte[37]; // 7 header + 28 veri
        Array.Copy(request, 0, response, 0, 6);
        response[6] = (byte)unitId;
        response[7] = 0x03;
        response[8] = 28;

        int offset = 9;
        ushort voltage = (ushort)(22000 + _random.Next(2000));
        response[offset++] = (byte)(voltage >> 8); response[offset++] = (byte)(voltage & 0xFF);

        ushort current = (ushort)(_random.Next(10000));
        response[offset++] = (byte)(current >> 8); response[offset++] = (byte)(current & 0xFF);

        ushort power = (ushort)(voltage * current / 100000);
        response[offset++] = (byte)(power >> 8); response[offset++] = (byte)(power & 0xFF);

        uint energy = (uint)(unitId * 1000 + _random.Next(100));
        response[offset++] = (byte)(energy >> 24); response[offset++] = (byte)(energy >> 16);
        response[offset++] = (byte)(energy >> 8); response[offset++] = (byte)(energy & 0xFF);

        ushort frequency = (ushort)(4900 + _random.Next(200));
        response[offset++] = (byte)(frequency >> 8); response[offset++] = (byte)(frequency & 0xFF);

        ushort powerFactor = (ushort)(8000 + _random.Next(2000));
        response[offset++] = (byte)(powerFactor >> 8); response[offset++] = (byte)(powerFactor & 0xFF);

        response[offset++] = 0x01; // status
        response[offset++] = (byte)_random.Next(101); // load %
        while (offset < 37) response[offset++] = 0x00;

        return response;
    }

    public void Dispose()
    {
        _cts.Cancel();
        foreach (var listener in _listeners) { try { listener.Stop(); } catch { } }
        _cts.Dispose();
    }
}

// -----------------------------------
// Gateway Reader (Timeout + Retry)
// -----------------------------------

public class ModbusGatewayReader
{
    private readonly List<GatewayConfig> _gateways;
    private readonly ChannelWriter<EnergyData> _writer;
    private readonly int _maxConcurrentConnections;
    private readonly int _timeoutMs;
    private readonly int _retryCount;

    public ModbusGatewayReader(List<GatewayConfig> gateways, ChannelWriter<EnergyData> writer,
        int maxConcurrentConnections = 50, int timeoutMs = 1000, int retryCount = 3)
    {
        _gateways = gateways;
        _writer = writer;
        _maxConcurrentConnections = maxConcurrentConnections;
        _timeoutMs = timeoutMs;
        _retryCount = retryCount;
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        var semaphore = new SemaphoreSlim(_maxConcurrentConnections);
        var tasks = new List<Task>();

        foreach (var gateway in _gateways)
        {
            await semaphore.WaitAsync(ct);
            tasks.Add(Task.Run(async () =>
            {
                try { await ReadGatewayAsync(gateway, ct); }
                finally { semaphore.Release(); }
            }, ct));
        }

        await Task.WhenAll(tasks);
        _writer.Complete();
    }

    private async Task ReadGatewayAsync(GatewayConfig gateway, CancellationToken ct)
    {
        var tasks = new List<Task>();
        foreach (var unitId in gateway.UnitIds)
        {
            tasks.Add(Task.Run(async () =>
            {
                int attempts = 0;
                while (attempts < _retryCount && !ct.IsCancellationRequested)
                {
                    attempts++;
                    var data = await ReadDeviceAsync(gateway.IpAddress, gateway.Port, unitId, ct);
                    if (data != null)
                    {
                        await _writer.WriteAsync(data, ct);
                        break;
                    }
                    else
                    {
                        Console.WriteLine($"[Retry {attempts}] Gateway {gateway.IpAddress} - Device {unitId} tekrar deneniyor...");
                    }
                }
            }, ct));
        }
        await Task.WhenAll(tasks);
    }

    private async Task<EnergyData?> ReadDeviceAsync(string ip, int port, int unitId, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            var connectTask = client.ConnectAsync(ip, port);
            if (await Task.WhenAny(connectTask, Task.Delay(_timeoutMs, ct)) != connectTask)
                return null; // timeout

            using var stream = client.GetStream();
            byte[] request = { 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, (byte)unitId, 0x03, 0x00, 0x00, 0x00, 0x0E };
            var writeTask = stream.WriteAsync(request, 0, request.Length, ct);
            if (await Task.WhenAny(writeTask, Task.Delay(_timeoutMs, ct)) != writeTask)
                return null;

            byte[] buffer = new byte[256];
            var readTask = stream.ReadAsync(buffer, 0, buffer.Length, ct);
            if (await Task.WhenAny(readTask, Task.Delay(_timeoutMs, ct)) != readTask)
                return null;

            int bytesRead = readTask.Result;
            if (bytesRead >= 31)
                return ParseEnergyData(buffer, ip, unitId);

            return null;
        }
        catch { return null; }
    }

    private EnergyData ParseEnergyData(byte[] data, string gatewayIp, int unitId)
    {
        int offset = 7;
        return new EnergyData
        {
            GatewayIp = gatewayIp,
            UnitId = unitId,
            Timestamp = DateTime.UtcNow,
            Voltage = ((data[offset++] << 8 | data[offset++]) / 100.0f),
            Current = ((data[offset++] << 8 | data[offset++]) / 100.0f),
            Power = ((data[offset++] << 8 | data[offset++]) / 10.0f),
            Energy = (uint)((data[offset++] << 24) | (data[offset++] << 16) | (data[offset++] << 8) | data[offset++]),
            Frequency = ((data[offset++] << 8 | data[offset++]) / 100.0f),
            PowerFactor = ((data[offset++] << 8 | data[offset++]) / 10000.0f),
            Status = data[offset++],
            LoadPercentage = data[offset]
        };
    }
}

// -----------------------------------
// Program
// -----------------------------------

class Program
{
    static async Task Main()
    {
        var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (s, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
            Console.WriteLine("İşlem durduruluyor...");
        };

        // 4 Gateway, her biri 120 cihaz (1–245 arası istediğin kadar olabilir)
        var gatewayConfigs = new List<GatewayConfig>
        {
            new GatewayConfig("127.0.0.1", 1502, Enumerable.Range(1,60).ToList()),
            new GatewayConfig("127.0.0.1", 1503, Enumerable.Range(61,60).ToList()),
            new GatewayConfig("127.0.0.1", 1504, Enumerable.Range(121,60).ToList()),
            new GatewayConfig("127.0.0.1", 1505, Enumerable.Range(181,60).ToList()),
        };

        using var simulator = new ModbusGatewaySimulator(gatewayConfigs);
        await simulator.StartAsync();

        Console.WriteLine("Simülatör çalışıyor, Gatewayler hazır...");

        var dataChannel = Channel.CreateUnbounded<EnergyData>();
        var reader = new ModbusGatewayReader(gatewayConfigs, dataChannel.Writer, maxConcurrentConnections: 20, timeoutMs: 1000, retryCount: 3);

        // Verileri ekrana yaz
        var processingTask = Task.Run(async () =>
        {
            int count = 0;
            await foreach (var data in dataChannel.Reader.ReadAllAsync(cts.Token))
            {
                if (data == null) continue;
                count++;
                Console.WriteLine($"[{count:000}] Gateway {data.GatewayIp} - Device {data.UnitId:000}: " +
                    $"{data.Voltage:000.00}V, {data.Current:000.00}A, {data.Power:0000.0}kW, {data.Energy:000000}kWh");

                if (count % 10 == 0)
                    Console.WriteLine($"--- {count} okuma tamamlandı ---");
            }
            Console.WriteLine($"Toplam {count} okuma işlendi.");
        }, cts.Token);

        await reader.StartAsync(cts.Token);
        await processingTask;
    }
}
