using Modbus1;
using Modbus1.Entities;
using System.Diagnostics;
using System.Threading.Channels;

var cts = new CancellationTokenSource();
Console.CancelKeyPress += (s, e) =>
{
    e.Cancel = true;
    cts.Cancel();
    Console.WriteLine("İşlem durduruluyor...");
};

try
{
    Console.WriteLine("Modbus simülatörü başlatılıyor...");

    using var simulator = new ModbusSlaveSimulator(502, 1000);
    await simulator.StartAsync();

    var deviceChannel = Channel.CreateUnbounded<ModbusDevice>();
    var dataChannel = Channel.CreateUnbounded<EnergyData>();

    _ = Task.Run(async () =>
    {
        await Task.Delay(3000);

        Console.WriteLine("Cihazlar channel'a ekleniyor...");
        for (int i = 1; i <= 1000; i++)
        {
            await deviceChannel.Writer.WriteAsync(
                new ModbusDevice(i, "127.0.0.1", 502 + i - 1),
                cts.Token);
        }
        deviceChannel.Writer.Complete();
        Console.WriteLine("Tüm cihazlar channel'a eklendi.");
    }, cts.Token);

    var reader = new ModbusReader(deviceChannel.Reader, dataChannel.Writer, 10);
    var readingTask = reader.StartReadingAsync(cts.Token);

    var stopwatch = Stopwatch.StartNew();
    var processingTask = Task.Run(async () =>
    {
        int count = 0;
        await foreach (var data in dataChannel.Reader.ReadAllAsync(cts.Token))
        {
            if (data == null) continue;

            count++;
            Console.WriteLine($"[{count:000}] Cihaz {data.DeviceId:000}: " +
                $"{data.Voltage:000.00}V, {data.Current:00.00}A, " +
                $"{data.Power:0000.0}kW, {data.Energy:00000}kWh");

            if (count % 10 == 0)
                Console.WriteLine($"--- {count} okuma tamamlandı ---");
        }
        stopwatch.Stop();
        Console.WriteLine($"Toplam {count} okuma işlendi.");
        Console.WriteLine($"Toplam okuma süresi: {stopwatch.Elapsed.TotalSeconds:F2} saniye");
        Console.ReadLine();
    }, cts.Token);

    _ = Task.Run(async () =>
    {
        await Task.Delay(TimeSpan.FromSeconds(30), cts.Token);
        if (!cts.Token.IsCancellationRequested)
        {
            Console.WriteLine("30 saniye timeout, işlem durduruluyor...");
            cts.Cancel();
        }
    }, cts.Token);

    await Task.WhenAll(readingTask, processingTask);
}
catch (OperationCanceledException)
{
    Console.WriteLine("İşlem durduruldu.");
}
catch (Exception ex)
{
    Console.WriteLine($"Beklenmeyen hata: {ex.Message}");
}
finally
{
    cts.Dispose();
}