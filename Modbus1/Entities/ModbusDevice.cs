using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Modbus1.Entities;

public record ModbusDevice(int UnitId, string IpAddress = "127.0.0.1", int Port = 502);
