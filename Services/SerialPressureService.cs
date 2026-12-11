using System.Globalization;
using System.Text;
#if WINDOWS
using System.IO.Ports;
#endif
using project.Models;

namespace project.Services;

public sealed class SerialPressureService : IDisposable
{
    private const int MovingAverageWindowSize = 10;
    private static readonly TimeSpan PressureStabilizationTime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PressureBaselineEndTime = TimeSpan.FromSeconds(10);
    private readonly object _syncLock = new();
    private readonly StringBuilder _receiveBuffer = new();
    private readonly Queue<double> _adcWindow = new();
    private double _adcWindowSum;
    private double _referenceVoltage = 3.3;
    private DateTime _acquisitionStartTime;
    private double _pressureBaselineSum;
    private int _pressureBaselineSampleCount;
    private double _pressureBaseline;
    private bool _hasPressureBaseline;
    private bool _isAcquiring;
#if WINDOWS
    private SerialPort? _serialPort;
#endif

    public event Action<PressureSample>? SampleReceived;
    public event Action<PressureMatrixFrame>? MatrixFrameReceived;
    public event Action<Exception>? ErrorOccurred;

    public bool IsConnected
    {
        get
        {
#if WINDOWS
            lock (_syncLock)
            {
                return _serialPort?.IsOpen == true;
            }
#else
            return false;
#endif
        }
    }

    public IReadOnlyList<string> GetPortNames()
    {
#if WINDOWS
        try
        {
            return SerialPort.GetPortNames()
                .OrderBy(portName => portName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
#else
        return Array.Empty<string>();
#endif
    }

    public void SetReferenceVoltage(double referenceVoltage)
    {
        if (!double.IsFinite(referenceVoltage) || referenceVoltage <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(referenceVoltage));
        }

        lock (_syncLock)
        {
            _referenceVoltage = referenceVoltage;
        }
    }

    public void Connect(string portName, int baudRate)
    {
#if WINDOWS
        if (string.IsNullOrWhiteSpace(portName))
        {
            throw new ArgumentException("Select a serial port first.", nameof(portName));
        }

        lock (_syncLock)
        {
            if (_serialPort?.IsOpen == true)
            {
                return;
            }

            _receiveBuffer.Clear();
            _serialPort = new SerialPort(portName, baudRate)
            {
                NewLine = "\n"
            };
            _serialPort.DataReceived += OnDataReceived;

            try
            {
                _serialPort.Open();
            }
            catch
            {
                _serialPort.DataReceived -= OnDataReceived;
                _serialPort.Dispose();
                _serialPort = null;
                throw;
            }
        }
#else
        throw new PlatformNotSupportedException("Serial ports are supported only in the Windows version of this app.");
#endif
    }

    public void StartAcquisition()
    {
        lock (_syncLock)
        {
            if (!IsConnected)
            {
                throw new InvalidOperationException("Connect to a serial port before starting acquisition.");
            }

            _adcWindow.Clear();
            _adcWindowSum = 0;
            _acquisitionStartTime = DateTime.Now;
            _pressureBaselineSum = 0;
            _pressureBaselineSampleCount = 0;
            _pressureBaseline = 0;
            _hasPressureBaseline = false;
            _isAcquiring = true;
        }
    }

    public void StopAcquisition()
    {
        lock (_syncLock)
        {
            _isAcquiring = false;
        }
    }

    public void Disconnect()
    {
#if WINDOWS
        SerialPort? serialPort;
        lock (_syncLock)
        {
            _isAcquiring = false;
            _receiveBuffer.Clear();
            serialPort = _serialPort;
            _serialPort = null;
        }

        if (serialPort is null)
        {
            return;
        }

        serialPort.DataReceived -= OnDataReceived;
        if (serialPort.IsOpen)
        {
            serialPort.Close();
        }

        serialPort.Dispose();
#endif
    }

    private void ProcessLine(string line)
    {
        var trimmedLine = line.Trim();
        if (trimmedLine.Contains(','))
        {
            var fields = trimmedLine.Split(',');
            if (fields.Length != 18)
            {
                return;
            }

            var values = new int[18];
            for (var index = 0; index < fields.Length; index++)
            {
                if (!int.TryParse(fields[index].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out values[index]))
                {
                    return;
                }
            }

            lock (_syncLock)
            {
                if (!_isAcquiring)
                {
                    return;
                }
            }

            MatrixFrameReceived?.Invoke(new PressureMatrixFrame(DateTime.Now, Array.AsReadOnly(values)));
            return;
        }

        if (!double.TryParse(trimmedLine, NumberStyles.Float, CultureInfo.InvariantCulture, out var adc)
            || !double.IsFinite(adc))
        {
            return;
        }

        PressureSample? sample = null;
        lock (_syncLock)
        {
            if (!_isAcquiring)
            {
                return;
            }

            _adcWindow.Enqueue(adc);
            _adcWindowSum += adc;
            if (_adcWindow.Count > MovingAverageWindowSize)
            {
                _adcWindowSum -= _adcWindow.Dequeue();
            }

            var sampleTimestamp = DateTime.Now;
            var filteredAdc = _adcWindowSum / _adcWindow.Count;
            var voltage = filteredAdc * (_referenceVoltage / 4095.0);
            var calculatedPressure = Math.Exp((voltage + 0.4059) / 0.5413);
            var elapsed = sampleTimestamp - _acquisitionStartTime;
            double pressure;

            if (elapsed < PressureStabilizationTime)
            {
                pressure = 0;
            }
            else if (elapsed < PressureBaselineEndTime)
            {
                _pressureBaselineSum += calculatedPressure;
                _pressureBaselineSampleCount++;
                pressure = 0;
            }
            else
            {
                if (!_hasPressureBaseline)
                {
                    _pressureBaseline = _pressureBaselineSampleCount == 0
                        ? 0
                        : _pressureBaselineSum / _pressureBaselineSampleCount;
                    _hasPressureBaseline = true;
                }

                pressure = Math.Max(0, calculatedPressure - _pressureBaseline);
            }

            sample = new PressureSample(sampleTimestamp, filteredAdc, voltage, pressure);
        }

        SampleReceived?.Invoke(sample);
    }

#if WINDOWS
    private void OnDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        try
        {
            var incoming = ((SerialPort)sender).ReadExisting();
            var completeLines = new List<string>();

            lock (_syncLock)
            {
                _receiveBuffer.Append(incoming);
                var newlineIndex = _receiveBuffer.ToString().IndexOf('\n');
                while (newlineIndex >= 0)
                {
                    completeLines.Add(_receiveBuffer.ToString(0, newlineIndex));
                    _receiveBuffer.Remove(0, newlineIndex + 1);
                    newlineIndex = _receiveBuffer.ToString().IndexOf('\n');
                }

                if (_receiveBuffer.Length > 4096)
                {
                    _receiveBuffer.Clear();
                }
            }

            foreach (var line in completeLines)
            {
                ProcessLine(line);
            }
        }
        catch (Exception exception)
        {
            ErrorOccurred?.Invoke(exception);
        }
    }
#endif

    public void Dispose()
    {
        Disconnect();
    }
}