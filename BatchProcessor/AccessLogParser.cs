using System.Xml.Linq;
using BatchProcessor.Models;

namespace BatchProcessor;

public class AccessLogParser
{
    public List<AccessLogEntry> Parse(string filePath)
    {
        var doc = XDocument.Load(filePath);
        var source = doc.Root?.Element("Source")?.Value ?? "unknown";
        var entries = new List<AccessLogEntry>();

        foreach (var entry in doc.Descendants("Entry"))
        {
            entries.Add(new AccessLogEntry
            {
                LogId = entry.Element("Id")?.Value ?? "",
                Timestamp = DateTime.Parse(entry.Element("Timestamp")?.Value ?? DateTime.UtcNow.ToString()),
                IpAddress = entry.Element("IpAddress")?.Value ?? "",
                UserId = entry.Element("UserId")?.Value ?? "",
                Action = entry.Element("Action")?.Value ?? "",
                Resource = entry.Element("Resource")?.Value ?? "",
                Status = int.Parse(entry.Element("Status")?.Value ?? "0"),
                DurationMs = int.Parse(entry.Element("DurationMs")?.Value ?? "0"),
                Source = source,
                FileName = Path.GetFileName(filePath)
            });
        }

        return entries;
    }
}