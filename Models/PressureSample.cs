namespace project.Models;

public sealed record PressureSample(
    DateTime Timestamp,
    double Adc,
    double Voltage,
    double Pressure);