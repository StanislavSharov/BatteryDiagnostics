using System;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BatteryDiagnostics.Services
{
    public sealed class SerialTelemetryReader : IDisposable
    {
        private readonly SerialPort _port;
        private bool _disposed;

        public event Action<string>? LineReceived;
        public event Action<Exception>? ErrorOccurred;

        public SerialTelemetryReader(string portName, int baudRate = 9600)
        {
            if (string.IsNullOrWhiteSpace(portName))
                throw new ArgumentException("Port name cannot be empty.", nameof(portName));

            _port = new SerialPort(portName.Trim(), baudRate)
            {
                NewLine = "\n",
                ReadTimeout = 1000,
                WriteTimeout = 1000,
                Encoding = Encoding.ASCII
            };
        }

        public void Open()
        {
            ThrowIfDisposed();

            if (!_port.IsOpen)
                _port.Open();
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            return Task.Run(() =>
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        var line = _port.ReadLine();

                        if (!string.IsNullOrWhiteSpace(line))
                            LineReceived?.Invoke(line.Trim());
                    }
                    catch (TimeoutException)
                    {
                        // Normal situation: no data arrived during timeout.
                        // We just continue waiting for the next line.
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    catch (InvalidOperationException ex)
                    {
                        if (!cancellationToken.IsCancellationRequested)
                            ErrorOccurred?.Invoke(ex);

                        break;
                    }
                    catch (IOException ex)
                    {
                        if (!cancellationToken.IsCancellationRequested)
                            ErrorOccurred?.Invoke(ex);

                        break;
                    }
                    catch (Exception ex)
                    {
                        if (!cancellationToken.IsCancellationRequested)
                            ErrorOccurred?.Invoke(ex);

                        break;
                    }
                }
            }, cancellationToken);
        }

        public void SendLine(string text)
        {
            ThrowIfDisposed();

            if (string.IsNullOrWhiteSpace(text))
                return;

            if (!_port.IsOpen)
                throw new InvalidOperationException("Serial port is not open.");

            _port.WriteLine(text.Trim());
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            try
            {
                if (_port.IsOpen)
                    _port.Close();
            }
            catch
            {
                // Ignore errors during closing.
            }

            _port.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SerialTelemetryReader));
        }
    }
}