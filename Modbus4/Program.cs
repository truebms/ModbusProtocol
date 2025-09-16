using Microsoft.EntityFrameworkCore;
using ModbusWebApi.Data;
using ModbusWebApi.Services;

var builder = WebApplication.CreateBuilder(args);


builder.Services.Configure<ModbusSettings>(builder.Configuration.GetSection("ModbusSettings"));

builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(builder.Configuration.GetConnectionString("PostgreSql")));
builder.Services.AddControllers().AddNewtonsoftJson();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddScoped<EnergyDataService>();
builder.Services.AddHostedService<EnergyDataBackgroundService>();


var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();

app.MapControllers();

app.Run();
