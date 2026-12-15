namespace DocumentManagementSystem.Services;

public interface IMinioService
{
    Task<string> UploadPdfAsync(int documentId, string title, Stream pdfStream);
    Task<MemoryStream> DownloadPdfAsync(string objectName);
    Task DeletePdfAsync(string objectName);
    Task<MemoryStream> DownloadObjectAsync(string objectName);
    Task<string> UploadObjectAsync(string objectName, Stream stream, long size);
}