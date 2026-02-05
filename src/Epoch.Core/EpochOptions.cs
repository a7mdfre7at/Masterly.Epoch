namespace Epoch.Core;

public sealed class EpochOptions
{
    public int RetentionDays { get; set; } = 90;
    public bool CaptureRequestBodies { get; set; } = true;
    public bool CaptureResponseBodies { get; set; } = true;
    public int MaxResponseBodySize { get; set; } = 50_000;
    public List<string> ExcludedPaths { get; } = ["/health", "/metrics"];
    public string? ConnectionString { get; set; }
}
