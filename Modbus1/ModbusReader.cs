using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Modbus1;

using Modbus1.Entities;
using System.Net.Sockets;
using System.Threading.Channels;

public class ModbusReader
{
    private readonly ChannelReader<ModbusDevice> _deviceReader;
    private readonly ChannelWriter<EnergyData> _dataWriter;
    private readonly int _maxConcurrentConnections;

    public ModbusReader(ChannelReader<ModbusDevice> deviceReader,
                       ChannelWriter<EnergyData> dataWriter,
                       int maxConcurrentConnections = 20)
    {
        _deviceReader = deviceReader;
        _dataWriter = dataWriter;
        _maxConcurrentConnections = maxConcurrentConnections;
    }

    public async Task StartReadingAsync(CancellationToken ct = default)
    {
        var semaphore = new SemaphoreSlim(_maxConcurrentConnections);
        var tasks = new List<Task>();

        await foreach (var device in _deviceReader.ReadAllAsync(ct))
        {
            await semaphore.WaitAsync(ct);

            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    var energyData = await ReadDeviceDataAsync(device, ct);
                    if (energyData != null)
                        await _dataWriter.WriteAsync(energyData, ct);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Cihaz {device.UnitId} okuma hatası: {ex.Message}");
                }
                finally { semaphore.Release(); }
            }, ct));
        }

        await Task.WhenAll(tasks);
        _dataWriter.Complete();
    }

    private async Task<EnergyData?> ReadDeviceDataAsync(ModbusDevice device, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(device.IpAddress, device.Port, ct);

            using var stream = client.GetStream();
            stream.ReadTimeout = 1000;

            byte[] request = {
                0x00, 0x01, // Transaction ID
                0x00, 0x00, // Protocol ID
                0x00, 0x06, // Length
                (byte)device.UnitId,
                0x03,       // Function code
                0x00, 0x00, // Starting Address
                0x00, 0x0E  // Quantity of Registers
            };

            await stream.WriteAsync(request, 0, request.Length, ct);

            byte[] responseBuffer = new byte[1024];
            int bytesRead = await stream.ReadAsync(responseBuffer, 0, responseBuffer.Length, ct);

            if (bytesRead >= 31)
                return ParseEnergyData(responseBuffer, device);

            Console.WriteLine($"Cihaz {device.UnitId} geçersiz yanıt: {bytesRead} bytes");
            return null;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            Console.WriteLine($"Cihaz {device.UnitId} bağlantı reddedildi: {device.Port}");
            return null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Cihaz {device.UnitId} bağlantı hatası: {ex.Message}");
            return null;
        }
    }

    private EnergyData ParseEnergyData(byte[] data, ModbusDevice device)
    {
        try
        {
            int offset = 7; // function code burada
            if (data[offset] != 0x03)
                throw new Exception("Geçersiz function code");

            int byteCount = data[offset + 1];
            offset += 2; // artık veri offset 9’dan başlıyor


            return new EnergyData
            {
                DeviceId = device.UnitId,
                Timestamp = DateTime.UtcNow,
                Voltage = ReadUShort(data, ref offset) / 100.0f,
                Current = ReadUShort(data, ref offset) / 100.0f,
                Power = ReadUShort(data, ref offset) / 10.0f,
                Energy = ReadUInt(data, ref offset),
                Frequency = ReadUShort(data, ref offset) / 100.0f,
                PowerFactor = ReadUShort(data, ref offset) / 10000.0f,
                Status = data[offset++],
                LoadPercentage = data[offset]
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Cihaz {device.UnitId} parsing hatası: {ex.Message}");
            return null;
        }
    }

    private ushort ReadUShort(byte[] data, ref int offset)
    {
        ushort value = (ushort)((data[offset] << 8) | data[offset + 1]);
        offset += 2;
        return value;
    }

    private uint ReadUInt(byte[] data, ref int offset)
    {
        uint value = (uint)((data[offset] << 24) | (data[offset + 1] << 16) |
                           (data[offset + 2] << 8) | data[offset + 3]);
        offset += 4;
        return value;
    }
}