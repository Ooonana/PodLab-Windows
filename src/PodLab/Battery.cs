namespace PodLab.Windows;

internal sealed record Battery(string Model, int? Left, int? Right, int? Case, int? Overall = null);
