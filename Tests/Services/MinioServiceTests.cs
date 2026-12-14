using Moq;
using Minio;
using Minio.DataModel.Args;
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

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string>
            {
                ["MINIO_ENDPOINT"] = "localhost:9000",
                ["MINIO_ACCESS_KEY"] = "test",
                ["MINIO_SECRET_KEY"] = "test"
            })
            .Build();

        _service = CreateServiceWithMockedClient();
    }

    private MinioService CreateServiceWithMockedClient()
    {
        throw new NotImplementedException("Requires IMinioClient injection — see refactoring note");
    }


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
        // Arrange
        var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        // Act
        var result = await _service.UploadPdfAsync(1, "Test", stream);

        // Assert
        Assert.Equal("1/Test.pdf", result);
        _clientMock.Verify(
            c => c.PutObjectAsync(It.IsAny<PutObjectArgs>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task DownloadObjectAsync_ReturnsMemoryStream()
    {
        // Arrange
        var data = new byte[] { 1, 2, 3, 4, 5 };
        _clientMock
            .Setup(c => c.GetObjectAsync(It.IsAny<GetObjectArgs>(), It.IsAny<CancellationToken>()))
            .Callback<GetObjectArgs, CancellationToken>((args, _) =>
            {
                // Simulate the callback writing data
                var callback = args._callback; // internal, so use a different approach
            });

        // In practice, mock GetObjectAsync to invoke the callback stream
        // with known data, then assert the returned MemoryStream matches.

        // Act
        var result = await _service.DownloadObjectAsync("1/Test.pdf");

        // Assert
        Assert.NotNull(result);
        Assert.Equal(0, result.Position);
    }

    [Fact]
    public async Task DeletePdfAsync_CallsRemoveObject()
    {
        // Act
        await _service.DeletePdfAsync("1/Test.pdf");

        // Assert
        _clientMock.Verify(
            c => c.RemoveObjectAsync(It.IsAny<RemoveObjectArgs>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}   