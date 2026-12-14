using Moq;
using Minio;
using Minio.DataModel.Args;
using DocumentManagementSystem.Services;
using Xunit;

namespace DocumentManagementSystem.Tests.Services;

public class MinioServiceTests
{
    private readonly Mock<IMinioClient> _clientMock;
    private readonly MinioService _service;

    public MinioServiceTests()
    {
        _clientMock = new Mock<IMinioClient>();
        _clientMock
            .Setup(c => c.BucketExistsAsync(It.IsAny<BucketExistsArgs>()))
            .ReturnsAsync(true);

        _service = new MinioService(_clientMock.Object);
    }

    [Fact]
    public async Task UploadPdfAsync_ReturnsObjectName()
    {
        var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        var result = await _service.UploadPdfAsync(1, "Test", stream);

        Assert.Equal("1/Test.pdf", result);
        _clientMock.Verify(
            c => c.PutObjectAsync(It.IsAny<PutObjectArgs>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task DownloadObjectAsync_ReturnsMemoryStream()
    {        
        _clientMock
            .Setup(c => c.GetObjectAsync(It.IsAny<GetObjectArgs>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(default(Minio.DataModel.ObjectStat));

        var result = await _service.DownloadObjectAsync("1/Test.pdf");

        Assert.NotNull(result);
        Assert.Equal(0, result.Position);
    }

    [Fact]
    public async Task DeletePdfAsync_CallsRemoveObject()
    {
        await _service.DeletePdfAsync("1/Test.pdf");

        _clientMock.Verify(
            c => c.RemoveObjectAsync(It.IsAny<RemoveObjectArgs>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}   