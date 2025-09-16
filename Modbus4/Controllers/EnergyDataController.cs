using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using ModbusWebApi.Data;
using ModbusWebApi.DTOs;
using ModbusWebApi.Models;

[Route("api/[controller]")]
[ApiController]
public class EnergyDataController : ControllerBase
{
    private readonly AppDbContext _db;
    public EnergyDataController(AppDbContext db) => _db = db;

    // Son okunan değerler cihaz bazlı
    [HttpGet("latest")]
    public async Task<IActionResult> GetLatest()
    {
        // Önce her cihaz için en son Timestamp’i buluyoruz
        var latestTimestamps = _db.EnergyDatas
            .GroupBy(e => e.DeviceId)
            .Select(g => new
            {
                DeviceId = g.Key,
                LastTimestamp = g.Max(x => x.Timestamp)
            });

        // Sonra esas tablodan join ile gerçek veriyi çekiyoruz
        var data = await _db.EnergyDatas
            .Include(e => e.Device)
            .ThenInclude(d => d.Gateway)
            .Join(latestTimestamps,
                e => new { e.DeviceId, e.Timestamp },
                l => new { l.DeviceId, Timestamp = l.LastTimestamp },
                (e, l) => e)
            .Select(e => new EnergyDataReadDto
            {
                Id = e.Id,
                DeviceId = e.DeviceId,
                DeviceName = e.Device.Name,
                GatewayIp = e.Device.Gateway.IpAddress,
                Timestamp = e.Timestamp,
                Voltage = e.Voltage,
                Current = e.Current,
                Power = e.Power,
                Energy = e.Energy,
                Frequency = e.Frequency,
                PowerFactor = e.PowerFactor,
                Status = e.Status,
                LoadPercentage = e.LoadPercentage
            })
            .ToListAsync();

        return Ok(data);
    }



    // Tarih aralığı ile sorgulama
    [HttpGet("range-closest")]
    public async Task<IActionResult> GetRangeClosest(DateTime start, DateTime end)
    {
        var deviceIds = await _db.EnergyDatas
            .Select(e => e.DeviceId)
            .Distinct()
            .ToListAsync();

        var results = new List<object>();

        foreach (var deviceId in deviceIds)
        {
            var startValue = await _db.EnergyDatas
                .Include(e => e.Device)
                .ThenInclude(d => d.Gateway)
                .Where(e => e.DeviceId == deviceId && e.Timestamp >= start)
                .OrderBy(e => e.Timestamp)
                .FirstOrDefaultAsync();

            var endValue = await _db.EnergyDatas
                .Include(e => e.Device)
                .ThenInclude(d => d.Gateway)
                .Where(e => e.DeviceId == deviceId && e.Timestamp <= end)
                .OrderByDescending(e => e.Timestamp)
                .FirstOrDefaultAsync();

            if (startValue != null && endValue != null)
            {
                results.Add(new
                {
                    DeviceId = deviceId,
                    DeviceName = startValue.Device.Name,
                    GatewayIp = startValue.Device.Gateway.IpAddress,
                    Start = new
                    {
                        startValue.Timestamp,
                        startValue.Voltage,
                        startValue.Current,
                        startValue.Power,
                        startValue.Energy,
                        startValue.Frequency,
                        startValue.PowerFactor,
                        startValue.Status,
                        startValue.LoadPercentage
                    },
                    End = new
                    {
                        endValue.Timestamp,
                        endValue.Voltage,
                        endValue.Current,
                        endValue.Power,
                        endValue.Energy,
                        endValue.Frequency,
                        endValue.PowerFactor,
                        endValue.Status,
                        endValue.LoadPercentage
                    }
                });
            }
        }

        return Ok(results);
    }



    // Cihaz bazlı detaylı okuma
    [HttpGet("device/{deviceId}")]
    public async Task<IActionResult> GetByDevice(int deviceId)
    {
        var data = await _db.EnergyDatas
            .Include(e => e.Device)
            .ThenInclude(d => d.Gateway)
            .Where(e => e.DeviceId == deviceId)
            .OrderBy(e => e.Timestamp)
            .Select(e => new EnergyDataReadDto
            {
                Id = e.Id,
                DeviceId = e.DeviceId,
                DeviceName = e.Device.Name,
                GatewayIp = e.Device.Gateway.IpAddress,
                Timestamp = e.Timestamp,
                Voltage = e.Voltage,
                Current = e.Current,
                Power = e.Power,
                Energy = e.Energy,
                Frequency = e.Frequency,
                PowerFactor = e.PowerFactor,
                Status = e.Status,
                LoadPercentage = e.LoadPercentage
            })
            .ToListAsync();

        return Ok(data);
    }
}
