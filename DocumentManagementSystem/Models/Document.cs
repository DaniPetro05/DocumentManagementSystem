namespace DocumentManagementSystem.Models;

public class Document
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public required string Format { get; set; }
    public string MinioObjectPath { get; set; } = "";
    public string? OcrText { get; set; }
    public string? Summary { get; set; }
    public string Status { get; set; } = "PENDING";     //PENDING zu OCR_DONE zu SUMMARIZED oder FAILED
    public List<ConvertedDocument> ConvertedDocuments { get; set; } = new();
}