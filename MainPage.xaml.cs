using System.Globalization;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using project.Models;
using project.Services;
#if WINDOWS
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
#endif

namespace project;

public partial class MainPage : ContentPage
{
    private const int ChartSampleLimit = 10000;
    private const double MinimumVisibleTimeMilliseconds = 1000;
    private const double DefaultVisibleTimeMilliseconds = 60000;
    private const double MaximumChartTimeMilliseconds = 2000000;
    private const double MaximumChartPressureGrams = 5000;
    private const double DefaultChartPressureGrams = 10;
    private const double MaximumChartPressurePanGrams = MaximumChartPressureGrams;
    private const double MinimumChartPressureRangeGrams = 1;
    private const double MinimumChartVoltageRange = 0.1;
    private const double ChartVoltageTickInterval = 0.2;
    private const double MaximumChartVoltage = 5;
    private const double GramsPerNewton = 1000 / 9.80665;
    private readonly record struct FootPointLayout(
        int Index,
        int Row,
        int Column,
        double? Width = null,
        double? Height = null,
        double Left = 0,
        double Top = 0,
        double Right = 0,
        double Bottom = 0);

    private static readonly FootPointLayout[] LeftFootPointPositions =
    {
        new(1, 0, 4, 45, 43, Right: 44, Top: 5),
        new(7, 0, 3, 34, 43, Right: 40, Top: 2),
        new(13, 0, 2, 30, 43, Right: 32, Top: 5),
        new(17, 0, 1, 30, 30, Right: 21, Top: 9),
        new(0, 1, 3, 38, 46, Left: 6, Top: 2),
        new(6, 1, 2, 38, 46, Left: 6, Top: 2),
        new(12, 1, 1, 38, 46, Left: 6, Top: 2),
        new(16, 1, 0, 38, 46, Left: 6, Top: 2),
        new(5, 2, 2, 38, 48, Left: 12),
        new(11, 2, 1, 38, 48, Left: 12),
        new(15, 2, 0, 38, 48, Left: 12),
        new(4, 3, 2, 35, 45, Left: 8),
        new(10, 3, 1, 35, 45, Left: 14),
        new(14, 3, 0, 35, 45, Left: 20),
        new(3, 4, 1, 50, 50, Right: 30),
        new(9, 4, 2, 50, 50, Right: 24),
        new(2, 5, 1, 50, 50, Right: 30),
        new(8, 5, 2, 50, 50, Right: 24)
    };
    private static readonly FootPointLayout[] RightFootPointPositions =
    {
        new(17, 0, 0, 45, 43, Right: 6, Top: 5),
        new(13, 0, 1, 34, 43, Left: 2, Top: 2),
        new(7, 0, 2, 30, 43, Right: 1, Top: 5),
        new(1, 0, 3, 30, 30, Right: 11, Top: 9),
        new(0, 1, 0, 38, 46, Left: 1, Top: 2),
        new(6, 1, 1, 38, 46, Left: 1, Top: 2),
        new(12, 1, 2, 38, 46, Left: 1, Top: 2),
        new(16, 1, 3, 38, 46, Left: 1, Top: 2),
        new(5, 2, 1, 38, 48, Right: 8),
        new(11, 2, 2, 38, 48, Right: 8),
        new(15, 2, 3, 38, 48, Right: 8),
        new(4, 3, 1, 35, 45, Left: 4),
        new(10, 3, 2, 35, 45, Right: 4),
        new(14, 3, 3, 35, 45, Right: 10),
        new(3, 4, 1, 50, 50, Left: 20),
        new(9, 4, 2, 50, 50, Left: 25),
        new(2, 5, 1, 50, 50, Left: 20),
        new(8, 5, 2, 50, 50, Left: 25)
    };
    private readonly SerialPressureService _serialService = new();
    private readonly List<PressureSample> _chartSamples = new();
    private FootMatrixDrawable? _footMatrixDrawable;
    private GraphicsView? _footMatrixView;
    private readonly VoltageChartDrawable _chartDrawable;
    private readonly GraphicsView _chartView;
    private readonly IDispatcherTimer _portRefreshTimer;
    private string? _connectedPort;
    private bool _isAcquiring;
    private bool _isPageActive = true;
    private long _sampleCount;
    private double _voltageSum;
    private double _pressureSum;
    private double _peakVoltage;
    private double _peakPressure;
    private DateTime _acquisitionStartTime;
    private double _visibleChartTimeMilliseconds = DefaultVisibleTimeMilliseconds;
    private double _chartTimeOffsetMilliseconds;
    private double _minimumChartPressureGrams;
    private double _chartMaximumPressureGrams = DefaultChartPressureGrams;
    private double _peakChartPressureGrams;
    private double _minimumChartVoltage;
    private double _chartReferenceVoltage = 3.3;
    private double _maximumChartVoltage = 3.3;
    private double _peakChartVoltage;
    private string? _voltageAxisTickSignature;
    private bool _isChartFollowingLatest = true;
    private bool _isChartDragging;
    private double _lastChartPointerX;
    private double _lastChartPointerY;
    private int _isHandlingSerialError;
#if WINDOWS
    private UIElement? _chartNativeView;
#endif

    public MainPage()
    {
        InitializeComponent();
        InitializePickers();

        ConnectionModeButton.Text = "Serial";
        _serialService.SampleReceived += OnSampleReceived;
        _serialService.MatrixFrameReceived += OnMatrixFrameReceived;
        _serialService.ErrorOccurred += OnSerialError;
        SequenceView.Content = CreateMatrixView();

        _chartDrawable = new VoltageChartDrawable(
            _chartSamples,
            () => _visibleChartTimeMilliseconds,
            () => _acquisitionStartTime,
            () => _chartTimeOffsetMilliseconds,
            () => _minimumChartPressureGrams,
            () => _chartMaximumPressureGrams,
            () => _minimumChartVoltage,
            () => _maximumChartVoltage);
        _chartView = new GraphicsView
        {
            Drawable = _chartDrawable,
            BackgroundColor = Colors.Transparent,
            InputTransparent = true
        };
        Grid.SetRowSpan(_chartView, 6);
        ChartPlotGrid.Children.Add(_chartView);
        ChartPlotGrid.SizeChanged += (_, _) => UpdateChartAxisLabels();
        ChartPlotGrid.HandlerChanged += OnChartPlotGridHandlerChanged;
        AttachChartPointerHandlers();

        RefreshAvailablePorts();
        _portRefreshTimer = Dispatcher.CreateTimer();
        _portRefreshTimer.Interval = TimeSpan.FromSeconds(3);
        _portRefreshTimer.Tick += (_, _) => RefreshAvailablePorts();
        _portRefreshTimer.Start();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _isPageActive = true;
        _portRefreshTimer.Start();
        RefreshAvailablePorts();
    }

    protected override void OnDisappearing()
    {
        _isPageActive = false;
        _portRefreshTimer.Stop();
        _serialService.StopAcquisition();
        _serialService.Disconnect();
        _isAcquiring = false;
        _connectedPort = null;
        ConnectionStatusButton.Text = "Connect";
        ConnectionStatusButton.BackgroundColor = Color.FromArgb("#1689E8");
        ImageGenStatusButton.Text = "Start";
        ImageGenStatusButton.BackgroundColor = Color.FromArgb("#16B9B0");
        DeviceStatusValue.Text = "Waiting to Connect";
        AcquisitionStatusValue.Text = "Waiting for Data";
        UpdateStatusColors();
        base.OnDisappearing();
    }

    private void InitializePickers()
    {
        BaudRatePicker.ItemsSource = new[] { "9600", "38400", "57600", "115200", "230400" };
        BaudRatePicker.SelectedIndex = 3;

        SampleRatePicker.ItemsSource = new[] { "200", "500", "1000", "2500" };
        SampleRatePicker.SelectedIndex = 0;

        RefVoltagePicker.ItemsSource = new[] { "1.8", "3.3", "5.0" };
        RefVoltagePicker.SelectedIndex = 1;
        RefVoltagePicker.SelectedIndexChanged += (_, _) => UpdateReferenceVoltage();
        UpdateReferenceVoltage();
    }

    private void UpdateReferenceVoltage()
    {
        if (double.TryParse(
                RefVoltagePicker.SelectedItem?.ToString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var referenceVoltage))
        {
            _chartReferenceVoltage = referenceVoltage;
            var voltageRange = Math.Min(
                Math.Max(ChartVoltageTickInterval, _maximumChartVoltage - _minimumChartVoltage),
                referenceVoltage);
            _minimumChartVoltage = Math.Clamp(_minimumChartVoltage, 0, referenceVoltage - voltageRange);
            _maximumChartVoltage = _minimumChartVoltage + voltageRange;
            if (_isChartFollowingLatest)
            {
                _maximumChartVoltage = Math.Min(
                    referenceVoltage,
                    Math.Max(_maximumChartVoltage, Math.Ceiling(_peakChartVoltage / ChartVoltageTickInterval) * ChartVoltageTickInterval));
            }
            _serialService.SetReferenceVoltage(referenceVoltage);
            UpdateChartAxisLabels();
            _chartView?.Invalidate();
        }
    }

    private void RefreshAvailablePorts()
    {
        var selectedPort = DevicePicker.SelectedItem as string;
        var availablePorts = _serialService.GetPortNames().ToList();

        if (_serialService.IsConnected
            && _connectedPort is not null
            && !availablePorts.Contains(_connectedPort))
        {
            availablePorts.Add(_connectedPort);
        }

        if (DevicePicker.ItemsSource is IEnumerable<string> currentPorts
            && currentPorts.SequenceEqual(availablePorts))
        {
            return;
        }

        DevicePicker.ItemsSource = availablePorts;
        if (selectedPort is not null && availablePorts.Contains(selectedPort))
        {
            DevicePicker.SelectedItem = selectedPort;
        }
        else if (availablePorts.Count > 0)
        {
            DevicePicker.SelectedIndex = 0;
        }

        if (!_serialService.IsConnected && availablePorts.Count == 0)
        {
            DeviceStatusValue.Text = "No serial ports found";
        }
        else if (!_serialService.IsConnected)
        {
            DeviceStatusValue.Text = "Waiting to Connect";
        }

        UpdateStatusColors();
    }

    private async void OnConnectionModeClicked(object? sender, EventArgs e)
    {
        await DisplayAlert(
            "Bluetooth unavailable",
            "The reference software only provides serial-port communication.",
            "OK");
        ConnectionModeButton.Text = "Serial";
    }

    private async void OnConnectionStatusClicked(object? sender, EventArgs e)
    {
        if (_serialService.IsConnected)
        {
            _serialService.StopAcquisition();
            _isAcquiring = false;
            _serialService.Disconnect();
            _connectedPort = null;

            ConnectionStatusButton.Text = "Connect";
            ConnectionStatusButton.BackgroundColor = Color.FromArgb("#1689E8");
            ImageGenStatusButton.Text = "Start";
            ImageGenStatusButton.BackgroundColor = Color.FromArgb("#16B9B0");
            DeviceStatusValue.Text = "Waiting to Connect";
            AcquisitionStatusValue.Text = "Waiting for Data";
            UpdateStatusColors();
            return;
        }

        if (DevicePicker.SelectedItem is not string portName)
        {
            await DisplayAlert("Connection", "Select an available serial port first.", "OK");
            return;
        }

        if (!int.TryParse(BaudRatePicker.SelectedItem?.ToString(), out var baudRate))
        {
            await DisplayAlert("Connection", "Select a valid baud rate.", "OK");
            return;
        }

        try
        {
            _serialService.Connect(portName, baudRate);
            _connectedPort = portName;
            ConnectionStatusButton.Text = "Disconnect";
            ConnectionStatusButton.BackgroundColor = Color.FromArgb("#D9534F");
            DeviceStatusValue.Text = $"Connected: {portName}";
            UpdateStatusColors();
        }
        catch (Exception exception)
        {
            await DisplayAlert("Connection failed", exception.Message, "OK");
        }
    }

    private async void OnImageGenStatusClicked(object? sender, EventArgs e)
    {
        if (_isAcquiring)
        {
            _serialService.StopAcquisition();
            _isAcquiring = false;
            ImageGenStatusButton.Text = "Start";
            ImageGenStatusButton.BackgroundColor = Color.FromArgb("#16B9B0");
            AcquisitionStatusValue.Text = "Waiting for Data";
            UpdateStatusColors();
            return;
        }

        if (!_serialService.IsConnected)
        {
            await DisplayAlert("Acquisition", "Connect to a serial port before starting.", "OK");
            return;
        }

        ResetSessionValues();
        _serialService.StartAcquisition();
        _isAcquiring = true;
        _footMatrixDrawable?.ResetValues();
        _footMatrixView?.Invalidate();
        ImageGenStatusButton.Text = "Stop";
        ImageGenStatusButton.BackgroundColor = Color.FromArgb("#D9534F");
        AcquisitionStatusValue.Text = "Acquiring";
        UpdateStatusColors();
    }

    private void ResetSessionValues()
    {
        _sampleCount = 0;
        _acquisitionStartTime = DateTime.Now;
        _visibleChartTimeMilliseconds = DefaultVisibleTimeMilliseconds;
        _chartTimeOffsetMilliseconds = 0;
        _isChartFollowingLatest = true;
        _minimumChartPressureGrams = 0;
        _chartMaximumPressureGrams = DefaultChartPressureGrams;
        _peakChartPressureGrams = 0;
        _minimumChartVoltage = 0;
        _maximumChartVoltage = _chartReferenceVoltage;
        _peakChartVoltage = 0;
        _voltageAxisTickSignature = null;
        _voltageSum = 0;
        _pressureSum = 0;
        _peakVoltage = 0;
        _peakPressure = 0;
        _chartSamples.Clear();

        AvgVoltageValue.Text = "0.000000";
        PeakVoltageValue.Text = "0.000000";
        CurrentVoltageValue.Text = "0.000000";
        AvgPressureValue.Text = "0.00";
        PeakPressureValue.Text = "0.00";
        CurrentPressureValue.Text = "0.00";
        _chartView.Invalidate();
        UpdateChartAxisLabels();
    }

    private void OnSampleReceived(PressureSample sample)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (!_isPageActive || !_isAcquiring)
            {
                return;
            }

            _sampleCount++;
            _voltageSum += sample.Voltage;
            _pressureSum += sample.Pressure;
            _peakVoltage = Math.Max(_peakVoltage, sample.Voltage);
            _peakChartVoltage = Math.Max(_peakChartVoltage, sample.Voltage);
            var requiredVoltageTop = Math.Clamp(
                Math.Ceiling(_peakChartVoltage / ChartVoltageTickInterval) * ChartVoltageTickInterval,
                ChartVoltageTickInterval,
                Math.Min(_chartReferenceVoltage, MaximumChartVoltage));
            if (requiredVoltageTop > _maximumChartVoltage)
            {
                _maximumChartVoltage = requiredVoltageTop;
            }
            _peakPressure = Math.Max(_peakPressure, sample.Pressure);
            _peakChartPressureGrams = Math.Max(_peakChartPressureGrams, sample.Pressure * GramsPerNewton);
            var requiredPressureTop = Math.Clamp(
                _peakChartPressureGrams * 1.1,
                DefaultChartPressureGrams,
                MaximumChartPressureGrams);
            _chartMaximumPressureGrams = Math.Max(_chartMaximumPressureGrams, requiredPressureTop);
            _minimumChartPressureGrams = Math.Clamp(
                _minimumChartPressureGrams,
                0,
                _chartMaximumPressureGrams - MinimumChartPressureRangeGrams);

            _chartSamples.Add(sample);
            if (_chartSamples.Count > ChartSampleLimit)
            {
                _chartSamples.RemoveAt(0);
            }

            if (_isChartFollowingLatest)
            {
                var elapsedMilliseconds = (sample.Timestamp - _acquisitionStartTime).TotalMilliseconds;
                _chartTimeOffsetMilliseconds = Math.Max(
                    0,
                    elapsedMilliseconds - _visibleChartTimeMilliseconds);
            }

            CurrentVoltageValue.Text = sample.Voltage.ToString("F6", CultureInfo.InvariantCulture);
            PeakVoltageValue.Text = _peakVoltage.ToString("F6", CultureInfo.InvariantCulture);
            AvgVoltageValue.Text = (_voltageSum / _sampleCount).ToString("F6", CultureInfo.InvariantCulture);
            CurrentPressureValue.Text = (sample.Pressure * GramsPerNewton).ToString("F2", CultureInfo.InvariantCulture);
            PeakPressureValue.Text = (_peakPressure * GramsPerNewton).ToString("F2", CultureInfo.InvariantCulture);
            AvgPressureValue.Text = ((_pressureSum / _sampleCount) * GramsPerNewton).ToString("F2", CultureInfo.InvariantCulture);
            AcquisitionStatusValue.Text = "Receiving Data";
            UpdateStatusColors();
            UpdateChartAxisLabels();
            _chartView.Invalidate();
        });
    }

    private View CreateMatrixView()
    {
        _footMatrixDrawable = new FootMatrixDrawable(LeftFootPointPositions, RightFootPointPositions);
        _footMatrixView = new GraphicsView
        {
            Drawable = _footMatrixDrawable,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill
        };
        return _footMatrixView;
    }

    private void OnMatrixFrameReceived(PressureMatrixFrame frame)
    {
        if (frame.Values.Count != 18)
        {
            return;
        }

        var values = frame.Values.ToArray();
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (!_isPageActive || !_isAcquiring)
            {
                return;
            }

            _footMatrixDrawable?.SetValues(values);
            _footMatrixView?.Invalidate();
            AcquisitionStatusValue.Text = "Receiving Matrix Data";
            UpdateStatusColors();
        });
    }

    private void UpdateStatusColors()
    {
        DeviceStatusValue.TextColor = _serialService.IsConnected
            ? Color.FromArgb("#16803C")
            : Color.FromArgb("#D32F2F");
        AcquisitionStatusValue.TextColor = _isAcquiring
            ? Color.FromArgb("#16803C")
            : Color.FromArgb("#D32F2F");
    }

    private void OnSerialError(Exception exception)
    {
        if (Interlocked.Exchange(ref _isHandlingSerialError, 1) != 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            _serialService.StopAcquisition();
            _isAcquiring = false;
            try
            {
                _serialService.Disconnect();
            }
            catch
            {
            }

            _connectedPort = null;
            ConnectionStatusButton.Text = "Connect";
            ConnectionStatusButton.BackgroundColor = Color.FromArgb("#1689E8");
            ImageGenStatusButton.Text = "Start";
            ImageGenStatusButton.BackgroundColor = Color.FromArgb("#16B9B0");
            DeviceStatusValue.Text = "Connection Error";
            AcquisitionStatusValue.Text = "Serial Error";
            UpdateStatusColors();
            try
            {
                await DisplayAlert("Serial error", exception.Message, "OK");
            }
            finally
            {
                Interlocked.Exchange(ref _isHandlingSerialError, 0);
            }
        });
    }

    private void OnImageCurveClicked(object? sender, EventArgs e)
    {
        CurveView.IsVisible = true;
        SequenceView.IsVisible = false;
        ImageCurveButton.BackgroundColor = Color.FromArgb("#1689E8");
        ImageCurveButton.TextColor = Colors.White;
        ImageSequenceButton.BackgroundColor = Color.FromArgb("#F7F9FC");
        ImageSequenceButton.TextColor = Color.FromArgb("#172033");
    }

    private void OnImageSequenceClicked(object? sender, EventArgs e)
    {
        CurveView.IsVisible = false;
        SequenceView.IsVisible = true;
        ImageSequenceButton.BackgroundColor = Color.FromArgb("#1689E8");
        ImageSequenceButton.TextColor = Colors.White;
        ImageCurveButton.BackgroundColor = Color.FromArgb("#F7F9FC");
        ImageCurveButton.TextColor = Color.FromArgb("#172033");
    }

    private void OnChartPlotGridHandlerChanged(object? sender, EventArgs e)
    {
        AttachChartPointerHandlers();
    }

    private void AttachChartPointerHandlers()
    {
#if WINDOWS
        if (ChartPlotGrid.Handler?.PlatformView is UIElement nativeView
            && !ReferenceEquals(_chartNativeView, nativeView))
        {
            if (_chartNativeView is not null)
            {
                _chartNativeView.PointerWheelChanged -= OnChartPointerWheelChanged;
                _chartNativeView.PointerPressed -= OnChartPointerPressed;
                _chartNativeView.PointerMoved -= OnChartPointerMoved;
                _chartNativeView.PointerReleased -= OnChartPointerReleased;
                _chartNativeView.PointerCanceled -= OnChartPointerCanceled;
            }

            _chartNativeView = nativeView;
            _chartNativeView.PointerWheelChanged += OnChartPointerWheelChanged;
            _chartNativeView.PointerPressed += OnChartPointerPressed;
            _chartNativeView.PointerMoved += OnChartPointerMoved;
            _chartNativeView.PointerReleased += OnChartPointerReleased;
            _chartNativeView.PointerCanceled += OnChartPointerCanceled;
        }
#endif
    }

#if WINDOWS
    private void OnChartPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var nativeView = _chartNativeView;
        if (!CurveView.IsVisible || nativeView is null)
        {
            return;
        }

        var wheelDelta = e.GetCurrentPoint(nativeView).Properties.MouseWheelDelta;
        if (wheelDelta == 0)
        {
            return;
        }

        var zoomFactor = wheelDelta > 0 ? 0.8 : 1.25;
        var pointer = e.GetCurrentPoint(nativeView).Position;
        var horizontalRatio = Math.Clamp(pointer.X / Math.Max(1, nativeView.RenderSize.Width), 0, 1);
        var verticalRatio = Math.Clamp(pointer.Y / Math.Max(1, nativeView.RenderSize.Height), 0, 1);
        var oldTimeRange = _visibleChartTimeMilliseconds;
        var wasFollowingLatest = _isChartFollowingLatest;
        var oldPressureRange = _chartMaximumPressureGrams - _minimumChartPressureGrams;
        var oldVoltageRange = _maximumChartVoltage - _minimumChartVoltage;
        var axisStartMilliseconds = _chartTimeOffsetMilliseconds;
        var timeAnchor = axisStartMilliseconds + oldTimeRange * horizontalRatio;
        var pressureAnchor = _minimumChartPressureGrams + oldPressureRange * (1 - verticalRatio);
        var voltageAnchor = _minimumChartVoltage + oldVoltageRange * (1 - verticalRatio);

        _visibleChartTimeMilliseconds = Math.Clamp(
            oldTimeRange * zoomFactor,
            MinimumVisibleTimeMilliseconds,
            MaximumChartTimeMilliseconds);
        var newPressureRange = Math.Clamp(
            oldPressureRange * zoomFactor,
            MinimumChartPressureRangeGrams,
            MaximumChartPressureGrams);
        _minimumChartPressureGrams = Math.Clamp(
            pressureAnchor - newPressureRange * (1 - verticalRatio),
            0,
            MaximumChartPressureGrams - newPressureRange);
        _chartMaximumPressureGrams = _minimumChartPressureGrams + newPressureRange;
        var newVoltageRange = Math.Clamp(
            oldVoltageRange * zoomFactor,
            MinimumChartVoltageRange,
            _chartReferenceVoltage);
        _minimumChartVoltage = Math.Clamp(
            voltageAnchor - newVoltageRange * (1 - verticalRatio),
            0,
            _chartReferenceVoltage - newVoltageRange);
        _maximumChartVoltage = _minimumChartVoltage + newVoltageRange;
        var latestTimeOffset = GetMaximumChartTimeOffsetMilliseconds();
        _chartTimeOffsetMilliseconds = wasFollowingLatest
            ? latestTimeOffset
            : Math.Clamp(
                timeAnchor - _visibleChartTimeMilliseconds * horizontalRatio,
                0,
                latestTimeOffset);
        _isChartFollowingLatest = wasFollowingLatest;

        UpdateChartAxisLabels();
        _chartView.Invalidate();
        e.Handled = true;
    }

    private void OnChartPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var nativeView = _chartNativeView;
        if (!CurveView.IsVisible || nativeView is null || !e.GetCurrentPoint(nativeView).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var point = e.GetCurrentPoint(nativeView).Position;
        _lastChartPointerX = point.X;
        _lastChartPointerY = point.Y;
        _isChartDragging = true;
        nativeView.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnChartPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isChartDragging || !CurveView.IsVisible || _chartNativeView is null)
        {
            return;
        }

        var point = e.GetCurrentPoint(_chartNativeView).Position;
        var plotWidth = Math.Max(1, _chartNativeView.RenderSize.Width);
        var plotHeight = Math.Max(1, _chartNativeView.RenderSize.Height);
        var deltaX = point.X - _lastChartPointerX;
        var deltaY = point.Y - _lastChartPointerY;

        var latestTimeOffset = GetMaximumChartTimeOffsetMilliseconds();
        _chartTimeOffsetMilliseconds = Math.Clamp(
            _chartTimeOffsetMilliseconds - deltaX / plotWidth * _visibleChartTimeMilliseconds,
            0,
            latestTimeOffset);
        _isChartFollowingLatest = latestTimeOffset - _chartTimeOffsetMilliseconds
            <= Math.Max(1, _visibleChartTimeMilliseconds / plotWidth);
        if (_isChartFollowingLatest)
        {
            _chartTimeOffsetMilliseconds = latestTimeOffset;
        }
        var pressureRange = _chartMaximumPressureGrams - _minimumChartPressureGrams;
        var pressureShift = deltaY / plotHeight * pressureRange;
        _minimumChartPressureGrams = Math.Clamp(
            _minimumChartPressureGrams + pressureShift,
            0,
            MaximumChartPressureGrams - pressureRange);
        _chartMaximumPressureGrams = _minimumChartPressureGrams + pressureRange;
        var voltageRange = _maximumChartVoltage - _minimumChartVoltage;
        var voltageShift = deltaY / plotHeight * voltageRange;
        _minimumChartVoltage = Math.Clamp(
            _minimumChartVoltage + voltageShift,
            0,
            _chartReferenceVoltage - voltageRange);
        _maximumChartVoltage = _minimumChartVoltage + voltageRange;

        _lastChartPointerX = point.X;
        _lastChartPointerY = point.Y;
        UpdateChartAxisLabels();
        _chartView.Invalidate();
        e.Handled = true;
    }

    private void OnChartPointerReleased(object sender, PointerRoutedEventArgs e) => EndChartDrag(e);

    private void OnChartPointerCanceled(object sender, PointerRoutedEventArgs e) => EndChartDrag(e);

    private void EndChartDrag(PointerRoutedEventArgs e)
    {
        _isChartDragging = false;
        if (_chartNativeView is not null)
        {
            _chartNativeView.ReleasePointerCaptures();
        }

        e.Handled = true;
    }
#endif

    private double GetMaximumChartTimeOffsetMilliseconds()
    {
        var latestElapsedMilliseconds = _chartSamples.Count == 0
            ? 0
            : (_chartSamples[^1].Timestamp - _acquisitionStartTime).TotalMilliseconds;
        return Math.Max(0, latestElapsedMilliseconds - _visibleChartTimeMilliseconds);
    }

    private void UpdateChartAxisLabels()
    {
        var pressureRange = _chartMaximumPressureGrams - _minimumChartPressureGrams;
        YAxisTopLabel.Text = _chartMaximumPressureGrams.ToString("0.##", CultureInfo.InvariantCulture);
        YAxisUpperMiddleLabel.Text = (_minimumChartPressureGrams + pressureRange * 0.8).ToString("0.##", CultureInfo.InvariantCulture);
        YAxisMiddleLabel.Text = (_minimumChartPressureGrams + pressureRange * 0.6).ToString("0.##", CultureInfo.InvariantCulture);
        YAxisLowerMiddleLabel.Text = (_minimumChartPressureGrams + pressureRange * 0.4).ToString("0.##", CultureInfo.InvariantCulture);
        YAxisLowerLabel.Text = (_minimumChartPressureGrams + pressureRange * 0.2).ToString("0.##", CultureInfo.InvariantCulture);
        YAxisBottomLabel.Text = _minimumChartPressureGrams.ToString("0.##", CultureInfo.InvariantCulture);
        PositionYAxisLabel(YAxisTopLabel, 0);
        PositionYAxisLabel(YAxisUpperMiddleLabel, 0.2);
        PositionYAxisLabel(YAxisMiddleLabel, 0.4);
        PositionYAxisLabel(YAxisLowerMiddleLabel, 0.6);
        PositionYAxisLabel(YAxisLowerLabel, 0.8);
        PositionYAxisLabel(YAxisBottomLabel, 1);

        var axisStartMilliseconds = _chartTimeOffsetMilliseconds;
        XAxisStartLabel.Text = FormatTimeAxisValue(axisStartMilliseconds / 1000);
        XAxisQuarterLabel.Text = FormatTimeAxisValue((axisStartMilliseconds + _visibleChartTimeMilliseconds * 0.25) / 1000);
        XAxisMiddleLabel.Text = FormatTimeAxisValue((axisStartMilliseconds + _visibleChartTimeMilliseconds * 0.5) / 1000);
        XAxisThreeQuarterLabel.Text = FormatTimeAxisValue((axisStartMilliseconds + _visibleChartTimeMilliseconds * 0.75) / 1000);
        XAxisEndLabel.Text = FormatTimeAxisValue((axisStartMilliseconds + _visibleChartTimeMilliseconds) / 1000);
        PositionXAxisLabel(XAxisStartLabel, 0);
        PositionXAxisLabel(XAxisQuarterLabel, 0.25);
        PositionXAxisLabel(XAxisMiddleLabel, 0.5);
        PositionXAxisLabel(XAxisThreeQuarterLabel, 0.75);
        PositionXAxisLabel(XAxisEndLabel, 1);

        UpdateVoltageAxisLabels();
    }

    private static void PositionYAxisLabel(Label label, double yRatio)
    {
        AbsoluteLayout.SetLayoutBounds(label, new Rect(1, yRatio, 40, 20));
        AbsoluteLayout.SetLayoutFlags(label, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.PositionProportional);
    }

    private static void PositionXAxisLabel(Label label, double xRatio)
    {
        AbsoluteLayout.SetLayoutBounds(label, new Rect(xRatio, 0.5, 48, 18));
        Microsoft.Maui.Controls.AbsoluteLayout.SetLayoutFlags(
            label,
            Microsoft.Maui.Layouts.AbsoluteLayoutFlags.PositionProportional);
    }

    private void UpdateVoltageAxisLabels()
    {
        var signature = $"{_minimumChartVoltage:F3}:{_maximumChartVoltage:F3}";
        if (signature == _voltageAxisTickSignature)
        {
            return;
        }

        _voltageAxisTickSignature = signature;
        VoltageAxisGrid.Children.Clear();
        var firstTick = Math.Ceiling(_minimumChartVoltage / ChartVoltageTickInterval) * ChartVoltageTickInterval;
        for (var voltage = firstTick; voltage <= _maximumChartVoltage + 0.000001; voltage += ChartVoltageTickInterval)
        {
            AddVoltageAxisTick(voltage);
        }

    }

    private void AddVoltageAxisTick(double voltage)
    {
        var range = _maximumChartVoltage - _minimumChartVoltage;
        if (range <= 0)
        {
            return;
        }

        var label = new Label
        {
            Text = voltage.ToString("0.0", CultureInfo.InvariantCulture),
            FontSize = 11,
            TextColor = (Color)Resources["Muted"],
            HorizontalTextAlignment = Microsoft.Maui.TextAlignment.End,
            VerticalTextAlignment = Microsoft.Maui.TextAlignment.Center,
            AnchorX = 1,
            AnchorY = 0.5
        };
        var yRatio = 1 - (voltage - _minimumChartVoltage) / range;
        AbsoluteLayout.SetLayoutBounds(label, new Rect(1, yRatio, 40, 20));
        Microsoft.Maui.Controls.AbsoluteLayout.SetLayoutFlags(
            label,
            Microsoft.Maui.Layouts.AbsoluteLayoutFlags.PositionProportional);
        VoltageAxisGrid.Children.Add(label);
    }

    private static string FormatTimeAxisValue(double seconds) =>
        Math.Max(0, (int)Math.Round(seconds)).ToString(CultureInfo.InvariantCulture);

    private sealed class FootMatrixDrawable(
        IReadOnlyList<FootPointLayout> leftFoot,
        IReadOnlyList<FootPointLayout> rightFoot) : IDrawable
    {
        private int[] _values = new int[18];

        public void SetValues(int[] values)
        {
            _values = values;
        }

        public void ResetValues()
        {
            _values = new int[18];
        }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            if (dirtyRect.Width <= 0 || dirtyRect.Height <= 0)
            {
                return;
            }

            const float gridCellWidth = 40;
            const float gridCellHeight = 50;
            const float gridSpacing = 10;
            const float footGap = 56;
            const float titleHeight = 24;
            const float titleSpacing = 8;
            const float leftGridOffset = 0;
            const float rightGridOffset = 0;

            var leftBounds = GetBounds(leftFoot, 0, leftGridOffset, gridCellWidth, gridCellHeight, gridSpacing);
            var rightBoundsAtOrigin = GetBounds(rightFoot, 0, rightGridOffset, gridCellWidth, gridCellHeight, gridSpacing);
            var rightOriginX = leftBounds.Right + footGap - rightBoundsAtOrigin.Left;
            var rightBounds = GetBounds(rightFoot, rightOriginX, rightGridOffset, gridCellWidth, gridCellHeight, gridSpacing);
            var contentBounds = new RectF(
                Math.Min(leftBounds.Left, rightBounds.Left),
                Math.Min(leftBounds.Top, rightBounds.Top) - titleHeight - titleSpacing,
                Math.Max(leftBounds.Right, rightBounds.Right) - Math.Min(leftBounds.Left, rightBounds.Left),
                Math.Max(leftBounds.Bottom, rightBounds.Bottom) - Math.Min(leftBounds.Top, rightBounds.Top) + titleHeight + titleSpacing);
            const float inset = 4;
            var availableWidth = dirtyRect.Width - inset * 2;
            var availableHeight = dirtyRect.Height - inset * 2;
            var scale = Math.Min(availableWidth / contentBounds.Width, availableHeight / contentBounds.Height);
            var offsetX = dirtyRect.X + (dirtyRect.Width - contentBounds.Width * scale) / 2;
            var offsetY = dirtyRect.Y + (dirtyRect.Height - contentBounds.Height * scale) / 2;

            DrawFoot(canvas, leftFoot, 0, leftGridOffset, gridCellWidth, gridCellHeight, gridSpacing,
                "左脚", titleHeight, titleSpacing, contentBounds, scale, offsetX, offsetY, _values);
            DrawFoot(canvas, rightFoot, rightOriginX, rightGridOffset, gridCellWidth, gridCellHeight, gridSpacing,
                "右脚", titleHeight, titleSpacing, contentBounds, scale, offsetX, offsetY, _values);
        }

        private static RectF GetBounds(
            IReadOnlyList<FootPointLayout> points,
            float originX,
            float gridOffsetX,
            float cellWidth,
            float cellHeight,
            float spacing)
        {
            var rectangles = points.Select(point => GetPointRect(point, originX, gridOffsetX, cellWidth, cellHeight, spacing)).ToArray();
            var left = rectangles.Min(rect => rect.Left);
            var top = rectangles.Min(rect => rect.Top);
            var right = rectangles.Max(rect => rect.Right);
            var bottom = rectangles.Max(rect => rect.Bottom);
            return new RectF(left, top, right - left, bottom - top);
        }

        private static RectF GetPointRect(
            FootPointLayout point,
            float originX,
            float gridOffsetX,
            float cellWidth,
            float cellHeight,
            float spacing)
        {
            var x = originX + gridOffsetX + point.Column * (cellWidth + spacing)
                + (float)(point.Left - point.Right);
            var y = point.Row * (cellHeight + spacing) + (float)point.Top;
            var width = (float)(point.Width ?? cellWidth - point.Left - point.Right);
            var height = (float)(point.Height ?? cellHeight - point.Top - point.Bottom);
            return new RectF(x, y, width, height);
        }

        private static void DrawFoot(
            ICanvas canvas,
            IReadOnlyList<FootPointLayout> points,
            float originX,
            float gridOffsetX,
            float cellWidth,
            float cellHeight,
            float spacing,
            string title,
            float titleHeight,
            float titleSpacing,
            RectF contentBounds,
            float scale,
            float offsetX,
            float offsetY,
            IReadOnlyList<int> values)
        {
            var bounds = GetBounds(points, originX, gridOffsetX, cellWidth, cellHeight, spacing);
            canvas.FontColor = Color.FromArgb("#172033");
            canvas.FontSize = 14 * scale;
            canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
            canvas.DrawString(title,
                offsetX + (bounds.Left - contentBounds.Left) * scale,
                offsetY + (bounds.Top - titleSpacing - titleHeight - contentBounds.Top) * scale,
                bounds.Width * scale,
                titleHeight * scale,
                Microsoft.Maui.Graphics.HorizontalAlignment.Center,
                Microsoft.Maui.Graphics.VerticalAlignment.Center);

            canvas.FillColor = Colors.White;
            canvas.StrokeSize = 2 * scale;
            foreach (var point in points)
            {
                var rect = GetPointRect(point, originX, gridOffsetX, cellWidth, cellHeight, spacing);
                var scaledRect = new RectF(
                    offsetX + (rect.Left - contentBounds.Left) * scale,
                    offsetY + (rect.Top - contentBounds.Top) * scale,
                    rect.Width * scale,
                    rect.Height * scale);
                var pressureColor = GetMatrixPressureColor(values[point.Index]);
                canvas.FillColor = pressureColor;
                canvas.StrokeColor = Colors.Gray;
                canvas.FillRoundedRectangle(scaledRect, 5 * scale);
                canvas.DrawRoundedRectangle(scaledRect, 5 * scale);
            }
        }

        private static Color GetMatrixPressureColor(int value)
        {
            var intensity = Math.Clamp(value, 0, 4095) / 4095d;
            var greenBlue = (int)Math.Round(255 * (1 - intensity));
            return Color.FromRgb(255, greenBlue, greenBlue);
        }
    }

    private sealed class VoltageChartDrawable(
        IReadOnlyList<PressureSample> samples,
        Func<double> getVisibleTimeMilliseconds,
        Func<DateTime> getAcquisitionStartTime,
        Func<double> getTimeOffsetMilliseconds,
        Func<double> getMinimumPressureGrams,
        Func<double> getMaximumPressureGrams,
        Func<double> getMinimumVoltage,
        Func<double> getMaximumVoltage) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            var visibleTimeMilliseconds = getVisibleTimeMilliseconds();
            var timeOffsetMilliseconds = getTimeOffsetMilliseconds();
            var minimumPressureGrams = getMinimumPressureGrams();
            var maximumPressureGrams = getMaximumPressureGrams();
            var minimumVoltage = getMinimumVoltage();
            var maximumVoltage = getMaximumVoltage();
            if (samples.Count < 2)
            {
                return;
            }

            var acquisitionStartTime = getAcquisitionStartTime();
            var axisStartMilliseconds = timeOffsetMilliseconds;

            var visibleSamples = samples
                .Select(sample => new
                {
                    Sample = sample,
                    TimeMilliseconds = (sample.Timestamp - acquisitionStartTime).TotalMilliseconds - axisStartMilliseconds
                })
                .Where(point => point.TimeMilliseconds >= 0 && point.TimeMilliseconds <= visibleTimeMilliseconds)
                .ToArray();
            if (visibleSamples.Length < 2)
            {
                return;
            }

            var chartWidth = dirtyRect.Width;
            var chartHeight = dirtyRect.Height;
            canvas.StrokeColor = Color.FromArgb("#E9EDF2");
            canvas.StrokeSize = 1;
            for (var tick = 0; tick <= 5; tick++)
            {
                var y = chartHeight * tick / 5;
                canvas.DrawLine(0, y, chartWidth, y);
            }

            for (var index = 1; index < visibleSamples.Length; index++)
            {
                var previous = visibleSamples[index - 1];
                var current = visibleSamples[index];
                var previousX = (float)(previous.TimeMilliseconds / visibleTimeMilliseconds) * chartWidth;
                var currentX = (float)(current.TimeMilliseconds / visibleTimeMilliseconds) * chartWidth;
                var previousPressureGrams = previous.Sample.Pressure * GramsPerNewton;
                var currentPressureGrams = current.Sample.Pressure * GramsPerNewton;
                var pressureRange = maximumPressureGrams - minimumPressureGrams;
                var previousY = chartHeight * (1 - (float)((previousPressureGrams - minimumPressureGrams) / pressureRange));
                var currentY = chartHeight * (1 - (float)((currentPressureGrams - minimumPressureGrams) / pressureRange));

                canvas.StrokeColor = Color.FromArgb("#16B9B0");
                canvas.StrokeSize = 2;
                canvas.DrawLine(previousX, previousY, currentX, currentY);

                var voltageRange = maximumVoltage - minimumVoltage;
                var previousVoltageY = chartHeight * (1 - (float)((previous.Sample.Voltage - minimumVoltage) / voltageRange));
                var currentVoltageY = chartHeight * (1 - (float)((current.Sample.Voltage - minimumVoltage) / voltageRange));
                canvas.StrokeColor = Color.FromArgb("#1689E8");
                canvas.DrawLine(previousX, previousVoltageY, currentX, currentVoltageY);
            }
        }
    }
}
