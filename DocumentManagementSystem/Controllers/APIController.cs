using Microsoft.EntityFrameworkCore;
using DocumentManagementSystem.DAL;
using Microsoft.AspNetCore.Mvc;
using DocumentManagementSystem.Models;
using DocumentManagementSystem.Services;
using DocumentManagementSystem.Exceptions;

namespace DocumentManagementSystem.Controllers;

[Route("api/documentmanagement")]
[ApiController]
public class APIController : ControllerBase
{
    private readonly AppDbContext _appDbContext;
    private readonly IRabbitMqPublisher _publisher;
    private readonly IMinioService _minioService;
    private readonly ILogger<APIController> _logger;
    public record ConvertRequest(string TargetFormat);

    private static readonly Dictionary<string, string[]> SupportedConversions = new()
    {
        ["pdf"]  = ["html"],
        ["docx"] = ["pdf", "odt", "html", "txt"],
        ["odt"]  = ["pdf", "docx", "html", "txt"],
        ["html"] = ["pdf", "docx", "odt"],
        ["txt"]  = ["pdf", "docx", "odt", "html"]
    };

    public APIController(AppDbContext appDbContext, IRabbitMqPublisher publisher, IMinioService minioService, ILogger<APIController> logger)
    {
        _appDbContext = appDbContext;
        _publisher = publisher;
        _minioService = minioService;
        _logger = logger;
    }

    [HttpPost]
    [RequestFormLimits(MultipartBodyLengthLimit = 50 * 1024 * 1024)]   //50 MB ist das Limit
    public async Task<ActionResult<Document>> CreateDocument(
        [FromForm] string title,
        [FromForm] string format,
        [FromForm] IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { error = "No file uploaded." });

        var document = new Document
        {
            Title = title,
            Format = format,
            MinioObjectPath = ""    //wird nach Upload gespeichert
        };

        _appDbContext.Documents.Add(document);
        await _appDbContext.SaveChangesAsync();

        //PDF wird zu MinIO geuploadet
        using var stream = file.OpenReadStream();
        document.MinioObjectPath = await _minioService.UploadPdfAsync(document.Id, title, stream);
        await _appDbContext.SaveChangesAsync();

        //Publishe zu Queue
        var message = new DocumentMessage
        {
            DocumentId = document.Id,
            Title = title,
            Format = format,
            MinioObjectPath = document.MinioObjectPath,
            Action = DocumentAction.Created
        };

        await _publisher.PublishDocumentAsync(message);

        return CreatedAtAction(nameof(GetDocumentById), new { id = document.Id }, document);
    }

    [HttpGet]
    public async Task<ActionResult<List<Document>>> GetDocument()
    {
        //return Ok(await _appDbContext.Documents.ToListAsync());
        return Ok(await _appDbContext.Documents
            .Include(d => d.ConvertedDocuments)
            .ToListAsync());
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Document>> GetDocumentById(int id)
    {
        //var document = await _appDbContext.Documents.FindAsync(id);
        var document = await _appDbContext.Documents
            .Include(d => d.ConvertedDocuments)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (document == null)
        {
            return NotFound();
        }

        return Ok(document);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateDocument(int id, [FromBody] Document updatedDocument)
    {
        var document = await _appDbContext.Documents.FindAsync(id);

        if (document == null)
        {
            return NotFound();
        }

        if (!string.IsNullOrWhiteSpace(updatedDocument.Title))
            document.Title = updatedDocument.Title;

        if (!string.IsNullOrWhiteSpace(updatedDocument.Format))
            document.Format = updatedDocument.Format;

        try
        {
            await _appDbContext.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            return BadRequest(new { error = ex.InnerException?.Message ?? ex.Message });
        }

        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteDocument(int id)
    {
        var document = await _appDbContext.Documents.FindAsync(id);

        if (document == null)
        {
            return NotFound();
        }

        _appDbContext.Documents.Remove(document);
        await _appDbContext.SaveChangesAsync();

        return NoContent();
    }

    [HttpPost("{id:int}/convert")]
    public async Task<IActionResult> ConvertDocument(int id, [FromBody] ConvertRequest request)
    {
        var document = await _appDbContext.Documents.FindAsync(id);
        if (document == null) return NotFound();

        var targetFormat = request.TargetFormat.ToLower();
        var sourceFormat = document.Format.ToLower();

        if (!SupportedConversions.TryGetValue(sourceFormat, out var targets)
            || !targets.Contains(targetFormat))
        {
            return BadRequest(new
            {
                error = $"Conversion from '{sourceFormat}' to '{targetFormat}' is not supported.",
                supported = SupportedConversions.TryGetValue(sourceFormat, out var t) ? t : Array.Empty<string>()
            });
        }

        /*var validFormats = new[] { "pdf", "docx", "odt", "html", "txt" };
        var targetFormat = request.TargetFormat.ToLower();
        if (!validFormats.Contains(targetFormat))
            return BadRequest(new { error = $"Unsupported format: {request.TargetFormat}" });*/

        var message = new DocumentMessage
        {
            DocumentId = document.Id,
            Title = document.Title,
            Format = document.Format,
            MinioObjectPath = document.MinioObjectPath,
            Action = DocumentAction.Convert,
            TargetFormat = targetFormat
        };

        await _publisher.PublishConversionAsync(message);
        return Accepted(new { message = "Conversion started." });
    }

    [HttpGet("{id:int}/download/{format}")]
    public async Task<IActionResult> DownloadConverted(int id, string format)
    {
        var converted = await _appDbContext.ConvertedDocuments
            .Include(c => c.Document)
            .FirstOrDefaultAsync(c => c.DocumentId == id && c.TargetFormat == format.ToLower());

        if (converted == null)
            return NotFound(new { error = "Converted file not found." });

        var stream = await _minioService.DownloadObjectAsync(converted.MinioObjectPath);
        var fileName = $"{converted.Document.Title}.{converted.TargetFormat}";

        return File(stream, GetMimeType(converted.TargetFormat), fileName);
    }

    [HttpGet("{id:int}/download-original")]
    public async Task<IActionResult> DownloadOriginal(int id)
    {
        var document = await _appDbContext.Documents.FindAsync(id);
        if (document == null) return NotFound();

        var stream = await _minioService.DownloadObjectAsync(document.MinioObjectPath);
        var fileName = $"{document.Title}.{document.Format.ToLower()}";

        return File(stream, GetMimeType(document.Format.ToLower()), fileName);
    }

    private static string GetMimeType(string format) => format.ToLower() switch
    {
        "pdf" => "application/pdf",
        "docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "odt" => "application/vnd.oasis.opendocument.text",
        "html" => "text/html",
        "txt" => "text/plain",
        _ => "application/octet-stream"
    };
}