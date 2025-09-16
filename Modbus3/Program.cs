using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

// -----------------------------------
// EF Core In-Memory DbContext
// -----------------------------------

public class EnergyDbContext : DbContext
{
    public DbSet<Gateway> Gateways { get; set; }
    public DbSet<Device> Devices { get; set; }
    public DbSet<EnergyData> EnergyRecords { get; set; }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseInMemoryDatabase("EnergyDb");
    }
}

// -----------------------------------
// Modeller
// -----------------------------------

public class Gateway
{
    public int Id { get; set; }
    public string IpAddress { get; set; } = string.Empty;
    public int Port { get; set; }
    public List<Device> Devices { get; set; } = new();
}

public class Device
{
    public int Id { get; set; }
    public int UnitId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;

    public int GatewayId { get; set; }
    public Gateway Gateway { get; set; } = null!;
}

public class EnergyData
{
    public int Id { get; set; }
    public int DeviceId { get; set; }
    public Device Device { get; set; } = null!;
    public DateTime Timestamp { get; set; }

    public float Voltage { get; set; }
    public float Current { get; set; }
    public float Power { get; set; }
    public uint Energy { get; set; }
    public float Frequency { get; set; }
    public float PowerFactor { get; set; }
    public byte Status { get; set; }
    public byte LoadPercentage { get; set; }
}

// -----------------------------------
// Modbus Simülatör
// -----------------------------------

public class ModbusGatewaySimulator : IDisposable
{
    private readonly List<TcpListener> _listeners = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Random _random = new();
    private readonly List<Gateway> _gateways;

    public ModbusGatewaySimulator(List<Gateway> gateways) => _gateways = gateways;

    public async Task StartAsync()
    {
        foreach (var gw in _gateways)
        {
            var listener = new TcpListener(IPAddress.Parse(gw.IpAddress), gw.Port);
            _listeners.Add(listener);
            listener.Start();
            Console.WriteLine($"[Simülatör] Gateway başlatıldı: {gw.IpAddress}:{gw.Port} ({gw.Devices.Count} cihaz)");
            _ = Task.Run(() => AcceptClients(listener, gw.Devices, _cts.Token));
        }
        await Task.Delay(500);
    }

    private async Task AcceptClients(TcpListener listener, List<Device> devices, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClient(client, devices, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Console.WriteLine($"[Simülatör] Listener hatası: {ex.Message}"); }
        }
    }

    private async Task HandleClient(TcpClient client, List<Device> devices, CancellationToken ct)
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
                    var device = devices.FirstOrDefault(d => d.UnitId == unitId);
                    if (device == null) return;

                    byte[] response = GenerateEnergyDataResponse(buffer, unitId);
                    await stream.WriteAsync(response, 0, response.Length, ct);
                }
            }
        }
        catch (Exception ex) { Console.WriteLine($"[Simülatör] Client hatası: {ex.Message}"); }
    }

    private byte[] GenerateEnergyDataResponse(byte[] request, int unitId)
    {
        byte[] response = new byte[37];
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

        response[offset++] = 0x01;
        response[offset++] = (byte)_random.Next(101);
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
// Gateway Reader
// -----------------------------------

public class ModbusGatewayReader
{
    private readonly List<Gateway> _gateways;
    private readonly EnergyDbContext _db;
    private readonly int _maxConcurrentConnections;
    private readonly int _timeoutMs;
    private readonly int _retryCount;

    public ModbusGatewayReader(List<Gateway> gateways, EnergyDbContext db,
        int maxConcurrentConnections = 50, int timeoutMs = 1000, int retryCount = 3)
    {
        _gateways = gateways;
        _db = db;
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
    }

    private async Task ReadGatewayAsync(Gateway gateway, CancellationToken ct)
    {
        var tasks = new List<Task>();
        foreach (var device in gateway.Devices)
        {
            tasks.Add(Task.Run(async () =>
            {
                int attempts = 0;
                while (attempts < _retryCount && !ct.IsCancellationRequested)
                {
                    attempts++;
                    var data = await ReadDeviceAsync(gateway.IpAddress, gateway.Port, device, ct);
                    if (data != null)
                    {
                        _db.EnergyRecords.Add(data);
                        await _db.SaveChangesAsync(ct);
                        break;
                    }
                }
            }, ct));
        }
        await Task.WhenAll(tasks);
    }

    private async Task<EnergyData?> ReadDeviceAsync(string ip, int port, Device device, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            var connectTask = client.ConnectAsync(ip, port);
            if (await Task.WhenAny(connectTask, Task.Delay(_timeoutMs, ct)) != connectTask)
                return null;

            using var stream = client.GetStream();
            byte[] request = { 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, (byte)device.UnitId, 0x03, 0x00, 0x00, 0x00, 0x0E };
            var writeTask = stream.WriteAsync(request, 0, request.Length, ct);
            if (await Task.WhenAny(writeTask, Task.Delay(_timeoutMs, ct)) != writeTask)
                return null;

            byte[] buffer = new byte[256];
            var readTask = stream.ReadAsync(buffer, 0, buffer.Length, ct);
            if (await Task.WhenAny(readTask, Task.Delay(_timeoutMs, ct)) != readTask)
                return null;

            int bytesRead = readTask.Result;
            if (bytesRead >= 31)
            {
                return new EnergyData
                {
                    DeviceId = device.Id,
                    Device = device,
                    Timestamp = DateTime.UtcNow,
                    Voltage = ((buffer[7] << 8 | buffer[8]) / 100.0f),
                    Current = ((buffer[9] << 8 | buffer[10]) / 100.0f),
                    Power = ((buffer[11] << 8 | buffer[12]) / 10.0f),
                    Energy = (uint)((buffer[13] << 24) | (buffer[14] << 16) | (buffer[15] << 8) | buffer[16]),
                    Frequency = ((buffer[17] << 8 | buffer[18]) / 100.0f),
                    PowerFactor = ((buffer[19] << 8 | buffer[20]) / 10000.0f),
                    Status = buffer[21],
                    LoadPercentage = buffer[22]
                };
            }

            return null;
        }
        catch { return null; }
    }
}

// -----------------------------------
// Program: EF Core + Simülatör + Yönetim
// -----------------------------------

class Program
{
    static async Task Main()
    {
        var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); Console.WriteLine("İşlem durduruluyor..."); };

        using var db = new EnergyDbContext();

        // Başlangıç: 4 gateway ve cihaz ekle
        for (int g = 1; g <= 4; g++)
        {
            var gateway = new Gateway
            {
                IpAddress = "127.0.0.1",
                Port = 1500 + g
            };

            for (int u = 1 + (g - 1) * 60; u <= g * 60; u++)
            {
                gateway.Devices.Add(new Device
                {
                    UnitId = u,
                    Name = $"Device {u}",
                    Location = $"Room {((u - 1) % 10) + 1}"
                });
            }

            db.Gateways.Add(gateway);
        }
        await db.SaveChangesAsync();

        using var simulator = new ModbusGatewaySimulator(db.Gateways.Include(g => g.Devices).ToList());
        await simulator.StartAsync();

        Console.WriteLine("Simülatör çalışıyor, Gatewayler hazır...");

        var reader = new ModbusGatewayReader(db.Gateways.Include(g => g.Devices).ToList(), db, 20, 1000, 3);

        // Okuma işlemini başlat
        _ = Task.Run(() => reader.StartAsync(cts.Token));

        // Yönetim menüsü
        while (!cts.Token.IsCancellationRequested)
        {
            Console.WriteLine("\nSeçenekler: 1=Gateway Ekle, 2=Gateway Sil, 3=Cihaz Ekle, 4=Cihaz Sil, 5=Listele, 0=Çıkış");
            var key = Console.ReadLine();
            switch (key)
            {
                case "1":
                    Console.Write("IP: "); var ip = Console.ReadLine()!;
                    Console.Write("Port: "); var port = int.Parse(Console.ReadLine()!);
                    db.Gateways.Add(new Gateway { IpAddress = ip, Port = port });
                    await db.SaveChangesAsync();
                    Console.WriteLine("Gateway eklendi."); break;

                case "2":
                    Console.Write("Silinecek Gateway Id: "); var gid = int.Parse(Console.ReadLine()!);
                    var gdel = db.Gateways.Include(g => g.Devices).FirstOrDefault(g => g.Id == gid);
                    if (gdel != null) { db.Devices.RemoveRange(gdel.Devices); db.Gateways.Remove(gdel); await db.SaveChangesAsync(); Console.WriteLine("Silindi."); } else Console.WriteLine("Bulunamadı"); break;

                case "3":
                    Console.Write("Hangi Gateway Id: "); var gwid = int.Parse(Console.ReadLine()!);
                    var gw = db.Gateways.FirstOrDefault(g => g.Id == gwid);
                    if (gw != null)
                    {
                        Console.Write("UnitId: "); var uid = int.Parse(Console.ReadLine()!);
                        Console.Write("Ad: "); var name = Console.ReadLine()!;
                        Console.Write("Konum: "); var loc = Console.ReadLine()!;
                        var dev = new Device { UnitId = uid, Name = name, Location = loc, GatewayId = gw.Id };
                        db.Devices.Add(dev); await db.SaveChangesAsync();
                        Console.WriteLine("Cihaz eklendi.");
                    }
                    else Console.WriteLine("Gateway bulunamadı"); break;

                case "4":
                    Console.Write("Silinecek Device Id: "); var did = int.Parse(Console.ReadLine()!);
                    var ddel = db.Devices.FirstOrDefault(d => d.Id == did);
                    if (ddel != null) { db.Devices.Remove(ddel); await db.SaveChangesAsync(); Console.WriteLine("Silindi."); } else Console.WriteLine("Bulunamadı"); break;

                case "5":
                    foreach (var g in db.Gateways.Include(g => g.Devices))
                    {
                        Console.WriteLine($"Gateway {g.Id} - {g.IpAddress}:{g.Port}");
                        foreach (var d in g.Devices) Console.WriteLine($"  Device {d.Id} UnitId {d.UnitId} Name {d.Name} Location {d.Location}");
                    }
                    break;

                case "0": cts.Cancel(); break;
            }
        }

        Console.WriteLine("Program sonlandı.");
    }
}
