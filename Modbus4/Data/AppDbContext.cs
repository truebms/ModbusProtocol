using Microsoft.EntityFrameworkCore;
using ModbusWebApi.Models;

namespace ModbusWebApi.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Gateway> Gateways => Set<Gateway>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<EnergyData> EnergyDatas => Set<EnergyData>();
}
