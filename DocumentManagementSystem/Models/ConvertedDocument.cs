using System.Text.Json.Serialization;

namespace DocumentManagementSystem.Models;

public class ConvertedDocument
{
    public int Id { get; set; }
    public int DocumentId { get; set; }

    [JsonIgnore]
    public Document Document { get; set; } = null!;
    
    public string TargetFormat { get; set; } = "";   //z.B. "pdf", "docx", "html"
    public string MinioObjectPath { get; set; } = "";
    public long FileSize { get; set; }
    public DateTime CreatedAt { get; set; }
}