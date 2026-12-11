namespace project.Models;

public sealed record PressureMatrixFrame(DateTime Timestamp, IReadOnlyList<int> Values);
