using BatteryDiagnostics.Services;
using BatteryDiagnostics.Utils;
using Microsoft.Win32;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Windows;

namespace BatteryDiagnostics.ViewModels
{
    public sealed class MainViewModel : INotifyPropertyChanged
    {
        private SerialTelemetryReader? _reader;
        private CancellationTokenSource? _cts;
        private double _voltage;
        private double _current;
        private int _pwm;
        private string _mode = "-";
        private double? _rint;
        private string _status = "Disconnected";
        private string _portName = "";
        private string _commandText = "STEP 800 5";

        public event PropertyChangedEventHandler? PropertyChanged;


        public ObservableCollection<MeasurementRow> Results { get; } = new();
        public ObservableCollection<string> RawLines { get; } = new();

        public ObservableCollection<CommandTemplate> CommandTemplates { get; } = new();
        private CommandTemplate? _selectedTemplate;
        public CommandTemplate? SelectedTemplate
        {
            get => _selectedTemplate;
            set { _selectedTemplate = value; OnPropertyChanged(); }
        }

        public string PortName
        {
            get => _portName;
            set { _portName = value; OnPropertyChanged(); }
        }

        public string CommandText
        {
            get => _commandText;
            set { _commandText = value; OnPropertyChanged(); }
        }

        public string ModeText => $"Mode: {_mode}";
        public string VoltageText => $"Voltage: {_voltage:0.000} V";
        public string CurrentText => $"Current I: {_current:0.000} A";
        public string PwmText => $"PWM: {_pwm}";
        public string RintText => _rint is null ? "Rint: -" : $"Rint: {_rint:0.0000} Ω";

        public string Status
        {
            get => _status;
            private set { _status = value; OnPropertyChanged(); }
        }

        private static string NullableToString(double? value)
        {
            return value.HasValue
                ? value.Value.ToString(CultureInfo.InvariantCulture)
                : "";
        }

        private static string NullableToString(int? value)
        {
            return value.HasValue
                ? value.Value.ToString(CultureInfo.InvariantCulture)
                : "";
        }

        private static string NullableToString(long? value)
        {
            return value.HasValue
                ? value.Value.ToString(CultureInfo.InvariantCulture)
                : "";
        }

        private static string EscapeCsvField(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return "";

            var mustQuote =
                value.Contains(';') ||
                value.Contains('"') ||
                value.Contains('\n') ||
                value.Contains('\r');

            if (!mustQuote)
                return value;

            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        private static readonly CultureInfo CsvCulture = new CultureInfo("sk-SK");

        private static string FormatCsvNumber(double? value)
        {
            return value.HasValue
                ? value.Value.ToString("0.###", CsvCulture)
                : "";
        }

        private static string FormatCsvNumber(int? value)
        {
            return value.HasValue
                ? value.Value.ToString(CsvCulture)
                : "";
        }

        private static string FormatCsvNumber(long? value)
        {
            return value.HasValue
                ? value.Value.ToString(CsvCulture)
                : "";
        }

        public RelayCommand ConnectCommand { get; }
        public RelayCommand DisconnectCommand { get; }
        public RelayCommand SendCommand { get; }
        public RelayCommand StopCommand { get; }
        public RelayCommand UseTemplateCommand { get; }
        public RelayCommand CopyTemplateCommand { get; }
        public RelayCommand ClearResultsCommand { get; }
        public RelayCommand ClearLogCommand { get; }
        public RelayCommand ExportCsvCommand { get; }
        public RelayCommand ExportTxtCommand { get; }
        public RelayCommand RefreshPortsCommand { get; }

        public void Shutdown()
        {
            CleanupConnection(sendStop: true, setDisconnectedStatus: true);
        }

        public MainViewModel()
        {
            // templates
            CommandTemplates.Add(new CommandTemplate(
                "STEP 800 5 (load step)",
                "STEP 800 5",
                "Set target current 800 mA, wait 5 s, then output a STEP summary line."
            ));
            CommandTemplates.Add(new CommandTemplate(
                "CAP 1000 4.15 0.05 2.5 (capacity)",
                "CAP 1000 4.15 0.05 2.5",
                "Constant current 1000 mA. Log on each voltage drop by 0.05 V from 4.15 V down to 2.5 V."
            ));
            CommandTemplates.Add(new CommandTemplate(
                "PWM 40 (manual)",
                "PWM 40",
                "Manually set PWM (0..255). Useful for quick tests."
            ));
            CommandTemplates.Add(new CommandTemplate(
                "STOP",
                "STOP",
                "Stop current measurement mode and turn load OFF (PWM=0)."
            ));
            SelectedTemplate = CommandTemplates[0];

            RefreshPortsCommand = new RelayCommand(RefreshAvailablePorts, () => _reader == null);
            RefreshAvailablePorts();

            ConnectCommand = new RelayCommand(Connect, () => _reader == null);
            DisconnectCommand = new RelayCommand(Disconnect, () => _reader != null);
            SendCommand = new RelayCommand(Send, () => _reader != null);
            StopCommand = new RelayCommand(() => { CommandText = "STOP"; Send(); }, () => _reader != null);

            UseTemplateCommand = new RelayCommand(UseTemplate, () => SelectedTemplate != null);
            CopyTemplateCommand = new RelayCommand(CopyTemplate, () => SelectedTemplate != null);

            ClearResultsCommand = new RelayCommand(() => Results.Clear());
            ClearLogCommand = new RelayCommand(() => RawLines.Clear());
            ExportCsvCommand = new RelayCommand(ExportCsv, () => Results.Count > 0);
            ExportTxtCommand = new RelayCommand(ExportTxt, () => RawLines.Count > 0);
        }

        private void RefreshAvailablePorts()
        {
            try
            {
                var ports = SerialPort
                    .GetPortNames()
                    .OrderBy(p => p)
                    .ToArray();

                if (ports.Length == 0)
                {
                    PortName = "";
                    Status = "No COM ports found. Connect Arduino and try again.";
                    return;
                }

                bool currentPortExists = ports.Any(
                    p => string.Equals(p, PortName, StringComparison.OrdinalIgnoreCase)
                );

                if (string.IsNullOrWhiteSpace(PortName) || !currentPortExists)
                {
                    PortName = ports[0];
                }

                Status = $"Available ports: {string.Join(", ", ports)}. Selected: {PortName}";
            }
            catch (Exception ex)
            {
                Status = $"Port scan error: {ex.Message}";
            }
        }
        private void Connect()
        {
            try
            {
                var selectedPort = PortName?.Trim();

                if (string.IsNullOrWhiteSpace(selectedPort))
                {
                    RefreshAvailablePorts();
                    selectedPort = PortName?.Trim();
                }

                if (string.IsNullOrWhiteSpace(selectedPort))
                {
                    Status = "Connect error: no COM port selected.";
                    return;
                }

                var availablePorts = SerialPort.GetPortNames();

                bool portExists = availablePorts.Any(
                    p => string.Equals(p, selectedPort, StringComparison.OrdinalIgnoreCase)
                );

                if (!portExists)
                {
                    Status = $"Connect error: port {selectedPort} was not found. Available: {string.Join(", ", availablePorts)}";
                    return;
                }

                _reader = new SerialTelemetryReader(selectedPort, 9600);
                _reader.LineReceived += OnLineReceived;
                _reader.ErrorOccurred += OnReaderError;

                _reader.Open();

                _cts = new CancellationTokenSource();
                _ = _reader.StartAsync(_cts.Token);

                PortName = selectedPort;
                Status = $"Connected to {selectedPort}";
            }
            catch (Exception ex)
            {
                Status = $"Connect error: {ex.Message}";

                if (_reader != null)
                {
                    _reader.LineReceived -= OnLineReceived;
                    _reader.ErrorOccurred -= OnReaderError;
                    _reader.Dispose();
                }

                _reader = null;
                _cts = null;
            }
            finally
            {
                ConnectCommand.RaiseCanExecuteChanged();
                DisconnectCommand.RaiseCanExecuteChanged();
                SendCommand.RaiseCanExecuteChanged();
                StopCommand.RaiseCanExecuteChanged();
                RefreshPortsCommand.RaiseCanExecuteChanged();
            }
        }

        private void OnReaderError(Exception ex)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                Status = $"Serial connection error: {ex.Message}";
                CleanupConnection(sendStop: false, setDisconnectedStatus: false);
            }));
        }

        private void Disconnect()
        {
            CleanupConnection(sendStop: true, setDisconnectedStatus: true);
        }

        private void CleanupConnection(bool sendStop, bool setDisconnectedStatus)
        {
            try
            {
                if (sendStop && _reader != null)
                {
                    try
                    {
                        _reader.SendLine("STOP");
                        AppendRaw("TX: STOP");
                        Thread.Sleep(100);
                    }
                    catch
                    {
                 
                    }
                }

                _cts?.Cancel();

                if (_reader != null)
                {
                    _reader.LineReceived -= OnLineReceived;
                    _reader.ErrorOccurred -= OnReaderError;
                    _reader.Dispose();
                }
            }
            finally
            {
                _cts = null;
                _reader = null;

                ResetLiveFields();

                if (setDisconnectedStatus)
                    Status = "Disconnected";

                ConnectCommand.RaiseCanExecuteChanged();
                DisconnectCommand.RaiseCanExecuteChanged();
                SendCommand.RaiseCanExecuteChanged();
                StopCommand.RaiseCanExecuteChanged();
                RefreshPortsCommand.RaiseCanExecuteChanged();
            }
        }

        private void Send()
        {
            if (_reader == null) return;

            try
            {
                var cmd = CommandText?.Trim();
                if (string.IsNullOrWhiteSpace(cmd)) return;

                _reader.SendLine(cmd);

                AppendRaw($"TX: {cmd}");
                Status = $"Sent: {cmd}";
            }
            catch (Exception ex)
            {
                Status = $"Send error: {ex.Message}";
            }
        }

        private void UseTemplate()
        {
            if (SelectedTemplate is null) return;
            CommandText = SelectedTemplate.Template;
        }

        private void CopyTemplate()
        {
            if (SelectedTemplate is null) return;
            try
            {
                
                System.Windows.Clipboard.SetText(SelectedTemplate.Template);
                Status = "Template copied to clipboard.";
            }
            catch
            {
                Status = "Clipboard copy failed.";
            }
        }

        private void AppendRaw(string line)
        {
            // ring buffer
            if (RawLines.Count >= 800)
                RawLines.RemoveAt(0);

            RawLines.Add($"{DateTime.Now:HH:mm:ss.fff}  {line}");
            ExportTxtCommand.RaiseCanExecuteChanged();
        }

        private void ResetLiveFields()
        {
            _mode = "-";
            _voltage = 0;
            _current = 0;
            _pwm = 0;
            _rint = null;

            OnPropertyChanged(nameof(ModeText));
            OnPropertyChanged(nameof(VoltageText));
            OnPropertyChanged(nameof(CurrentText));
            OnPropertyChanged(nameof(PwmText));
            OnPropertyChanged(nameof(RintText));
        }

        private static bool TryParseDouble(string s, out double v)
        {
            s = s.Trim().Replace(',', '.');
            return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out v);
        }

        private static bool TryParseInt(string s, out int v)
        {
            s = s.Trim();
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
        }

        private void OnLineReceived(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;

            // log everything
            Application.Current.Dispatcher.Invoke(() => AppendRaw(line));

            // OK/ERR -> status.
            // Important: Arduino can send lines like "OK;MODE=STOP".
            // In that case we update Status, but still allow MODE=STOP to be parsed.
            if (line.StartsWith("OK", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("ERR", StringComparison.OrdinalIgnoreCase))
            {
                Application.Current.Dispatcher.Invoke(() => Status = line);

                if (!line.Contains(';'))
                    return;

                var semicolonIndex = line.IndexOf(';');

                if (semicolonIndex >= 0 && semicolonIndex < line.Length - 1)
                {
                    line = line[(semicolonIndex + 1)..];
                }
                else
                {
                    return;
                }
            }

            // old format: V=3.95
            if (line.StartsWith("V=", StringComparison.OrdinalIgnoreCase) && !line.Contains(';'))
            {
                var raw = line.Substring(2);
                if (TryParseDouble(raw, out var vv))
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        _voltage = vv;
                        OnPropertyChanged(nameof(VoltageText));
                    });
                }
                return;
            }

            // key=value;key=value
            string? mode = null;
            double? v = null;
            double? i = null;
            int? pwm = null;
            double? rint = null;
            long? tms = null;
            double? it_mA = null;
            double? th = null;

            foreach (var part in line.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=', 2);
                if (kv.Length != 2) continue;

                var key = kv[0].Trim().ToUpperInvariant();
                var val = kv[1].Trim();

                switch (key)
                {
                    case "MODE":
                        mode = val;
                        break;
                    case "V":
                        if (TryParseDouble(val, out var vv)) v = vv;
                        break;
                    case "I":
                        if (TryParseDouble(val, out var ii)) i = ii;
                        break;
                    case "PWM":
                        if (TryParseInt(val, out var pp)) pwm = pp;
                        break;
                    case "RINT":
                        if (val.Equals("NA", StringComparison.OrdinalIgnoreCase))
                            rint = null;
                        else if (TryParseDouble(val, out var rr)) rint = rr;
                        break;
                    case "T":
                        if (long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tt))
                            tms = tt;
                        break;
                    case "ITMA":
                        if (TryParseDouble(val, out var itm)) it_mA = itm;
                        break;
                    case "TH":
                        if (TryParseDouble(val, out var thv)) th = thv;
                        break;
                }
            }

            // update live fields
            Application.Current.Dispatcher.Invoke(() =>
            {
                if (mode != null) { _mode = mode; OnPropertyChanged(nameof(ModeText)); }
                if (v != null) { _voltage = v.Value; OnPropertyChanged(nameof(VoltageText)); }
                if (i != null) { _current = i.Value; OnPropertyChanged(nameof(CurrentText)); }
                if (pwm != null) { _pwm = pwm.Value; OnPropertyChanged(nameof(PwmText)); }

                if (line.Contains("RINT=", StringComparison.OrdinalIgnoreCase))
                {
                    _rint = rint;
                    OnPropertyChanged(nameof(RintText));
                }
            });

            // Add to Results only if it is not LIVE (so it doesn't spam)
            if (mode != null &&
                (mode.Equals("STEP", StringComparison.OrdinalIgnoreCase) ||
                mode.Equals("CAP", StringComparison.OrdinalIgnoreCase) ||
                mode.Equals("CAP_END", StringComparison.OrdinalIgnoreCase)))
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    if (Results.Count >= 5000) Results.RemoveAt(0);

                    Results.Add(new MeasurementRow
                    {
                        HostTime = DateTime.Now,
                        Mode = mode,
                        Tms = tms,
                        TargetmA = it_mA,
                        VoltageV = v,
                        CurrentA = i,
                        Pwm = pwm,
                        RintOhm = rint,
                        ThresholdV = th,
                        Raw = line
                    });

                    ExportCsvCommand.RaiseCanExecuteChanged();
                });
            }
        }

        private void ExportCsv()
        {
            var dlg = new SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = $"battery_measurements_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
            };

            if (dlg.ShowDialog() != true)
                return;

            using var sw = new StreamWriter(dlg.FileName, false, Encoding.UTF8);

            // CSV určené pre Excel a tvorbu grafov.
            // Každý riadok predstavuje jedno meranie.
            // Každá veličina je v samostatnom stĺpci.
            sw.WriteLine("Time_s;Mode;Target_mA;Voltage_V;Current_A;PWM;Threshold_V");

            foreach (var r in Results)
            {
                if (string.IsNullOrWhiteSpace(r.Mode))
                    continue;

                // STOP nie je merací záznam, preto ho do CSV neukladáme.
                if (r.Mode.Equals("STOP", StringComparison.OrdinalIgnoreCase))
                    continue;

                // LIVE sa väčšinou do Results ani neukladá, ale nech je to bezpečné.
                if (r.Mode.Equals("LIVE", StringComparison.OrdinalIgnoreCase))
                    continue;

                var timeSeconds = r.Tms.HasValue
                    ? FormatCsvNumber(r.Tms.Value / 1000.0)
                    : "";

                sw.WriteLine(
                    $"{timeSeconds};" +
                    $"{r.Mode};" +
                    $"{FormatCsvNumber(r.TargetmA)};" +
                    $"{FormatCsvNumber(r.VoltageV)};" +
                    $"{FormatCsvNumber(r.CurrentA)};" +
                    $"{FormatCsvNumber(r.Pwm)};" +
                    $"{FormatCsvNumber(r.ThresholdV)}"
                );
            }

            Status = $"CSV exported: {dlg.FileName}";
        }

        private void ExportTxt()
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                FileName = $"battery_raw_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
            };
            if (dlg.ShowDialog() != true) return;

            File.WriteAllLines(dlg.FileName, RawLines);
            Status = $"TXT exported: {dlg.FileName}";
        }

        private void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class MeasurementRow
    {
        public DateTime HostTime { get; set; }
        public string Mode { get; set; } = "-";
        public long? Tms { get; set; }
        public double? TargetmA { get; set; }
        public double? VoltageV { get; set; }
        public double? CurrentA { get; set; }
        public int? Pwm { get; set; }
        public double? RintOhm { get; set; }
        public double? ThresholdV { get; set; }
        public string Raw { get; set; } = "";
    }

    public sealed class CommandTemplate
    {
        public CommandTemplate(string title, string template, string description)
        {
            Title = title;
            Template = template;
            Description = description;
        }

        public string Title { get; }
        public string Template { get; }
        public string Description { get; }
    }
}
