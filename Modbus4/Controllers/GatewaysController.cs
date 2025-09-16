using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ModbusWebApi.Data;
using ModbusWebApi.DTOs;
using ModbusWebApi.Models;

[Route("api/[controller]")]
[ApiController]
public class GatewaysController : ControllerBase
{
    private readonly AppDbContext _db;
    public GatewaysController(AppDbContext db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var gateways = await _db.Gateways
            .Include(g => g.Devices)
            .Select(g => new GatewayReadDto
            {
                Id = g.Id,
                IpAddress = g.IpAddress,
                Port = g.Port,
                Devices = g.Devices.Select(d => new DeviceReadDto
                {
                    Id = d.Id,
                    UnitId = d.UnitId,
                    Name = d.Name,
                    Location = d.Location
                }).ToList()
            }).ToListAsync();
        return Ok(gateways);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(int id)
    {
        var g = await _db.Gateways.Include(gw => gw.Devices).FirstOrDefaultAsync(gw => gw.Id == id);
        if (g == null) return NotFound();

        var dto = new GatewayReadDto
        {
            Id = g.Id,
            IpAddress = g.IpAddress,
            Port = g.Port,
            Devices = g.Devices.Select(d => new DeviceReadDto
            {
                Id = d.Id,
                UnitId = d.UnitId,
                Name = d.Name,
                Location = d.Location
            }).ToList()
        };
        return Ok(dto);
    }

    [HttpPost]
    public async Task<IActionResult> Post([FromBody] GatewayCreateDto dto)
    {
        var gateway = new Gateway
        {
            IpAddress = dto.IpAddress,
            Port = dto.Port
        };
        _db.Gateways.Add(gateway);
        await _db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = gateway.Id }, gateway);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Put(int id, [FromBody] GatewayUpdateDto dto)
    {
        var existing = await _db.Gateways.FindAsync(id);
        if (existing == null) return NotFound();

        existing.IpAddress = dto.IpAddress;
        existing.Port = dto.Port;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var existing = await _db.Gateways.FindAsync(id);
        if (existing == null) return NotFound();
        _db.Gateways.Remove(existing);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
