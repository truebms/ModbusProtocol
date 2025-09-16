namespace ModbusWebApi.Models;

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
