using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using DocumentManagementSystem.Controllers;
using DocumentManagementSystem.DAL;
using DocumentManagementSystem.Models;
using DocumentManagementSystem.Services;
using Moq;
using Xunit;

namespace DocumentManagementSystem.Tests.Controllers;

public class APIControllerTests : IDisposable
{
    private readonly AppDbContext _context;
    private readonly Mock<IRabbitMqPublisher> _publisherMock;
    private readonly Mock<IMinioService> _minioMock;
    private readonly APIController _controller;

    public APIControllerTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        _context = new AppDbContext(options);
        _publisherMock = new Mock<IRabbitMqPublisher>();
        _minioMock = new Mock<IMinioService>();

        _controller = new APIController(
            _context,
            _publisherMock.Object,
            _minioMock.Object,
            Mock.Of<ILogger<APIController>>());
    }

    public void Dispose() => _context.Dispose();

    //GET all

    [Fact]
    public async Task GetDocument_ReturnsAllDocuments()
    {
        _context.Documents.AddRange(
            new Document { Title = "Doc1", Format = "pdf" },
            new Document { Title = "Doc2", Format = "docx" });
        await _context.SaveChangesAsync();

        var result = await _controller.GetDocument();

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var docs = Assert.IsType<List<Document>>(okResult.Value);
        Assert.Equal(2, docs.Count);
    }

    [Fact]
    public async Task GetDocument_IncludesConvertedDocuments()
    {
        var doc = new Document { Title = "Doc1", Format = "pdf" };
        _context.Documents.Add(doc);
        await _context.SaveChangesAsync();

        _context.ConvertedDocuments.Add(new ConvertedDocument
        {
            DocumentId = doc.Id,
            TargetFormat = "html",
            MinioObjectPath = "1/Doc1.html",
            FileSize = 1024,
            CreatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        var result = await _controller.GetDocument();

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var docs = Assert.IsType<List<Document>>(okResult.Value);
        Assert.Single(docs[0].ConvertedDocuments!);
    }

    //GET by id

    [Fact]
    public async Task GetDocumentById_ReturnsDocument_WhenExists()
    {
        var doc = new Document { Title = "Test", Format = "pdf" };
        _context.Documents.Add(doc);
        await _context.SaveChangesAsync();

        var result = await _controller.GetDocumentById(doc.Id);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returned = Assert.IsType<Document>(okResult.Value);
        Assert.Equal("Test", returned.Title);
    }

    [Fact]
    public async Task GetDocumentById_ReturnsNotFound_WhenNotExists()
    {
        var result = await _controller.GetDocumentById(9999);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    //POST (Create)

    [Fact]
    public async Task CreateDocument_ReturnsBadRequest_WhenNoFile()
    {
        var result = await _controller.CreateDocument("Title", "pdf", null!);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task CreateDocument_CreatesDocumentAndPublishes()
    {
        var fileBytes = new byte[] { 1, 2, 3 };
        var formFile = new FormFile(
            new MemoryStream(fileBytes), 0, fileBytes.Length, "file", "test.pdf");

        _minioMock
            .Setup(m => m.UploadPdfAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Stream>()))
            .ReturnsAsync("1/test.pdf");

        var result = await _controller.CreateDocument("My Doc", "pdf", formFile);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var doc = Assert.IsType<Document>(created.Value);
        Assert.Equal("My Doc", doc.Title);
        Assert.Equal("1/test.pdf", doc.MinioObjectPath);

        _publisherMock.Verify(
            p => p.PublishDocumentAsync(It.Is<DocumentMessage>(m =>
                m.Title == "My Doc" && m.Action == DocumentAction.Created)),
            Times.Once);
    }

    //PUT (Update)

    [Fact]
    public async Task UpdateDocument_ReturnsNoContent_WhenSuccess()
    {
        var doc = new Document { Title = "Old", Format = "pdf" };
        _context.Documents.Add(doc);
        await _context.SaveChangesAsync();

        var updated = new Document { Title = "New", Format = "pdf" };

        var result = await _controller.UpdateDocument(doc.Id, updated);

        Assert.IsType<NoContentResult>(result);
        var saved = await _context.Documents.FindAsync(doc.Id);
        Assert.Equal("New", saved!.Title);
    }

    [Fact]
    public async Task UpdateDocument_ReturnsNotFound_WhenNotExists()
    {
        var result = await _controller.UpdateDocument(9999, new Document { Title = "X", Format = "pdf" });

        Assert.IsType<NotFoundResult>(result);
    }

    //DELETE

    [Fact]
    public async Task DeleteDocument_ReturnsNoContent_WhenSuccess()
    {
        var doc = new Document { Title = "ToDelete", Format = "pdf" };
        _context.Documents.Add(doc);
        await _context.SaveChangesAsync();

        var result = await _controller.DeleteDocument(doc.Id);

        Assert.IsType<NoContentResult>(result);
        Assert.Null(await _context.Documents.FindAsync(doc.Id));
    }

    [Fact]
    public async Task DeleteDocument_ReturnsNotFound_WhenNotExists()
    {
        var result = await _controller.DeleteDocument(9999);

        Assert.IsType<NotFoundResult>(result);
    }

    //CONVERT

    [Fact]
    public async Task ConvertDocument_ReturnsAccepted_ForValidConversion()
    {
        var doc = new Document { Title = "Doc", Format = "pdf", MinioObjectPath = "1/Doc.pdf" };
        _context.Documents.Add(doc);
        await _context.SaveChangesAsync();

        var request = new APIController.ConvertRequest("html");

        var result = await _controller.ConvertDocument(doc.Id, request);

        Assert.IsType<AcceptedResult>(result);
        _publisherMock.Verify(
            p => p.PublishConversionAsync(It.Is<DocumentMessage>(m =>
                m.TargetFormat == "html")),
            Times.Once);
    }

    [Fact]
    public async Task ConvertDocument_ReturnsBadRequest_ForUnsupportedConversion()
    {
        var pdfDoc = new Document { Title = "Pdf", Format = "pdf", MinioObjectPath = "2/Pdf.pdf" };
        _context.Documents.Add(pdfDoc);
        await _context.SaveChangesAsync();

        var request = new APIController.ConvertRequest("docx"); // pdf only supports html

        var result = await _controller.ConvertDocument(pdfDoc.Id, request);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task ConvertDocument_ReturnsNotFound_WhenDocNotExists()
    {
        var result = await _controller.ConvertDocument(9999, new APIController.ConvertRequest("html"));

        Assert.IsType<NotFoundResult>(result);
    }

    //DOWNLOAD

    [Fact]
    public async Task DownloadOriginal_ReturnsFile_WhenExists()
    {
        var doc = new Document { Title = "Doc", Format = "pdf", MinioObjectPath = "1/Doc.pdf" };
        _context.Documents.Add(doc);
        await _context.SaveChangesAsync();

        var fileStream = new MemoryStream(new byte[] { 1, 2, 3 });
        _minioMock
            .Setup(m => m.DownloadObjectAsync("1/Doc.pdf"))
            .ReturnsAsync(fileStream);

        var result = await _controller.DownloadOriginal(doc.Id);

        var fileResult = Assert.IsType<FileStreamResult>(result);
        Assert.Equal("application/pdf", fileResult.ContentType);
        Assert.Equal("Doc.pdf", fileResult.FileDownloadName);
    }

    [Fact]
    public async Task DownloadOriginal_ReturnsNotFound_WhenNotExists()
    {
        var result = await _controller.DownloadOriginal(9999);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task DownloadConverted_ReturnsFile_WhenExists()
    {
        var doc = new Document { Title = "Doc", Format = "pdf", MinioObjectPath = "1/Doc.pdf" };
        _context.Documents.Add(doc);
        await _context.SaveChangesAsync();

        _context.ConvertedDocuments.Add(new ConvertedDocument
        {
            DocumentId = doc.Id,
            TargetFormat = "html",
            MinioObjectPath = "1/Doc.html",
            FileSize = 512,
            CreatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        var fileStream = new MemoryStream(new byte[] { 1, 2, 3 });
        _minioMock
            .Setup(m => m.DownloadObjectAsync("1/Doc.html"))
            .ReturnsAsync(fileStream);

        var result = await _controller.DownloadConverted(doc.Id, "html");

        var fileResult = Assert.IsType<FileStreamResult>(result);
        Assert.Equal("text/html", fileResult.ContentType);
    }

    [Fact]
    public async Task DownloadConverted_ReturnsNotFound_WhenNotExists()
    {
        var doc = new Document { Title = "Doc", Format = "pdf" };
        _context.Documents.Add(doc);
        await _context.SaveChangesAsync();

        var result = await _controller.DownloadConverted(doc.Id, "html");

        Assert.IsType<NotFoundObjectResult>(result);
    }
}   