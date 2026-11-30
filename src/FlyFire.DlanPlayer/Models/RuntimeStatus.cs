namespace FlyFire.DlanPlayer.Models;

public sealed class RuntimeStatus
{
    public bool IsReady { get; init; }
    public string Version { get; init; } = string.Empty;
    public string Directory { get; init; } = string.Empty;
    public string LibraryPath { get; init; } = string.Empty;
    public string Error { get; init; } = string.Empty;
}
