using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ModbusWebApi.Data;
using ModbusWebApi.DTOs;
using ModbusWebApi.Models;

[Route("api/[controller]")]
[ApiController]
public class DevicesController : ControllerBase
{
    private readonly AppDbContext _db;
    public DevicesController(AppDbContext db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var devices = await _db.Devices
            .Select(d => new DeviceReadDto
            {
                Id = d.Id,
                UnitId = d.UnitId,
                Name = d.Name,
                Location = d.Location
            }).ToListAsync();
        return Ok(devices);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(int id)
    {
        var d = await _db.Devices.FindAsync(id);
        if (d == null) return NotFound();

        var dto = new DeviceReadDto
        {
            Id = d.Id,
            UnitId = d.UnitId,
            Name = d.Name,
            Location = d.Location
        };
        return Ok(dto);
    }

    [HttpPost]
    public async Task<IActionResult> Post([FromBody] DeviceCreateDto dto)
    {
        var device = new Device
        {
            UnitId = dto.UnitId,
            Name = dto.Name,
            Location = dto.Location,
            GatewayId = dto.GatewayId
        };
        _db.Devices.Add(device);
        await _db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = device.Id }, device);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Put(int id, [FromBody] DeviceUpdateDto dto)
    {
        var existing = await _db.Devices.FindAsync(id);
        if (existing == null) return NotFound();

        existing.UnitId = dto.UnitId;
        existing.Name = dto.Name;
        existing.Location = dto.Location;
        existing.GatewayId = dto.GatewayId;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var existing = await _db.Devices.FindAsync(id);
        if (existing == null) return NotFound();
        _db.Devices.Remove(existing);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
