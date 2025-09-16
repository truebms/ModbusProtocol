using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace Modbus1;



using System.Net;
using System.Net.Sockets;

public class ModbusSlaveSimulator : IDisposable
{
    private readonly List<TcpListener> _listeners = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Random _random = new();
    private readonly int _startingPort;
    private readonly int _deviceCount;

    public ModbusSlaveSimulator(int startingPort = 502, int deviceCount = 1000)
    {
        _startingPort = startingPort;
        _deviceCount = deviceCount;
    }

    public async Task StartAsync()
    {
        for (int i = 0; i < _deviceCount; i++)
        {
            int port = _startingPort + i;
            var listener = new TcpListener(IPAddress.Loopback, port);
            _listeners.Add(listener);
            listener.Start();
            Console.WriteLine($"Modbus slave başlatıldı: {port}");

            int deviceId = i + 1;
            _ = Task.Run(() => HandleListener(listener, deviceId, _cts.Token));
        }

        await Task.Delay(1000);
        Console.WriteLine($"Toplam {_deviceCount} Modbus slave cihaz başlatıldı!");
    }

    private async Task HandleListener(TcpListener listener, int deviceId, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClient(client, deviceId, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Console.WriteLine($"Cihaz {deviceId} listener hatası: {ex.Message}");
            }
        }
    }

    private async Task HandleClient(TcpClient client, int deviceId, CancellationToken ct)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                byte[] buffer = new byte[12];
                int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length, ct);

                if (bytesRead > 0)
                {
                    byte[] response = ProcessModbusRequest(buffer, bytesRead, deviceId);
                    await stream.WriteAsync(response, 0, response.Length, ct);
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Cihaz {deviceId} client hatası: {ex.Message}");
        }
    }

    private byte[] ProcessModbusRequest(byte[] request, int length, int deviceId)
    {
        if (length < 12) return CreateErrorResponse(request, 0x01);

        byte[] response = new byte[9 + 28];

        // Header
        response[0] = request[0];
        response[1] = request[1];
        response[2] = request[2];
        response[3] = request[3];
        response[4] = 0x00;
        response[5] = 0x1F; // 31 byte
        response[6] = (byte)deviceId; // Unit ID

        response[7] = 0x03; // <<< Burayı sabit 0x03 yap
        response[8] = 28;   // Byte count

        byte[] energyData = GenerateEnergyData(deviceId);
        Buffer.BlockCopy(energyData, 0, response, 9, energyData.Length);

        return response;
    }


    private byte[] CreateErrorResponse(byte[] request, byte errorCode)
    {
        byte[] response = new byte[9];
        response[0] = request[0]; response[1] = request[1];
        response[2] = 0x00; response[3] = 0x00;
        response[4] = 0x00; response[5] = 0x03;
        response[6] = request[6];
        response[7] = (byte)(request[7] | 0x80);
        response[8] = errorCode;
        return response;
    }

    private byte[] GenerateEnergyData(int deviceId)
    {
        var data = new byte[28];
        int offset = 0;

        ushort voltage = (ushort)(22000 + _random.Next(2000));
        data[offset++] = (byte)(voltage >> 8);
        data[offset++] = (byte)(voltage & 0xFF);

        ushort current = (ushort)(_random.Next(10000));
        data[offset++] = (byte)(current >> 8);
        data[offset++] = (byte)(current & 0xFF);

        ushort power = (ushort)(voltage * current / 100000);
        data[offset++] = (byte)(power >> 8);
        data[offset++] = (byte)(power & 0xFF);

        uint energy = (uint)(deviceId * 1000 + _random.Next(100));
        data[offset++] = (byte)(energy >> 24);
        data[offset++] = (byte)(energy >> 16);
        data[offset++] = (byte)(energy >> 8);
        data[offset++] = (byte)(energy & 0xFF);

        ushort frequency = (ushort)(4900 + _random.Next(200));
        data[offset++] = (byte)(frequency >> 8);
        data[offset++] = (byte)(frequency & 0xFF);

        ushort powerFactor = (ushort)(8000 + _random.Next(2000));
        data[offset++] = (byte)(powerFactor >> 8);
        data[offset++] = (byte)(powerFactor & 0xFF);

        data[offset++] = 0x01; // Status
        data[offset++] = (byte)_random.Next(101); // Load percentage

        while (offset < 28)
            data[offset++] = 0x00;

        return data;
    }

    public void Dispose()
    {
        _cts.Cancel();
        foreach (var listener in _listeners)
        {
            try { listener.Stop(); } catch { }
        }
        _cts.Dispose();
    }
}