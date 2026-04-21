using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;

namespace BatteryDiagnostics.Services
{
    public sealed class SerialTelemetryReader : IDisposable
    {
        private readonly SerialPort _port;  

        public event Action<string>? LineReceived;

        public SerialTelemetryReader(string portName, int baudRate = 9600)
        {
            _port = new SerialPort(portName, baudRate)
            {
                NewLine = "\n",
                ReadTimeout = 1000
            };
        }

        public void Open()
        {
            if (!_port.IsOpen)
                _port.Open();
        }

        public Task StartAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        var line = _port.ReadLine();       
                        LineReceived?.Invoke(line.Trim());
                    }
                    catch (TimeoutException)
                    { 
                        
                    }
                }
            }, ct);
        }

        public void Dispose()
        {
            try { if (_port.IsOpen) _port.Close(); } catch {  }
            _port.Dispose();
        }
        public void SendLine(string text)
        {
            if (!_port.IsOpen) return;
            _port.WriteLine(text);
        }
    }
}
