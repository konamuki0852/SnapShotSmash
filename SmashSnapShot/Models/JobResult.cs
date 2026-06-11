namespace SmashSnapShot.Models;

public class JobResult
{
    public string JobId { get; set; } = string.Empty;
    public List<string> OutputFiles { get; set; } = new();
    public string? ZipPath { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
