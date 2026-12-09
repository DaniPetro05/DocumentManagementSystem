namespace BatchProcessor.Models;

public class AccessLogEntry
{
    public int Id { get; set; }
    public string LogId { get; set; } = "";
    public DateTime Timestamp { get; set; }
    public string IpAddress { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Action { get; set; } = "";
    public string Resource { get; set; } = "";
    public int Status { get; set; }
    public int DurationMs { get; set; }
    public string Source { get; set; } = "";
    public string FileName { get; set; } = "";
    public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;
}