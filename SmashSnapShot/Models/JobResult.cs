namespace SmashSnapShot.Models;

public class SegmentInfo
{
    public string FilePath { get; set; } = string.Empty;
    public string ThumbPath { get; set; } = string.Empty;
    public double DurationSec { get; set; }
}

public class JobResult
{
    public string JobId { get; set; } = string.Empty;
    public List<SegmentInfo> Segments { get; set; } = new();
    public string? ZipPath { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
