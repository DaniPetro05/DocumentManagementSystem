using Moq;
using RabbitMQ.AMQP.Client;
using RabbitMQ.AMQP.Client.Impl;
using Shared;
using DocumentManagementSystem.Models;
using Xunit;

namespace DocumentManagementSystem.Tests.Services;

public class RabbitMqPublisherTests
{
    [Fact]
    public void DocumentMessage_SerializesCorrectly()
    {
        // Arrange
        var message = new DocumentMessage
        {
            DocumentId = 42,
            Title = "Test Doc",
            Format = "pdf",
            MinioObjectPath = "42/Test.pdf",
            Action = DocumentAction.Created,
            TargetFormat = null
        };

        // Act
        var json = System.Text.Json.JsonSerializer.Serialize(message);

        // Assert
        Assert.Contains("\"DocumentId\":42", json);
        Assert.Contains("\"Title\":\"Test Doc\"", json);
        //Assert.Contains("\"Action\":\"Created\"", json);
        Assert.Contains("\"Action\":0", json);
    }

    [Fact]
    public void DocumentMessage_ConvertAction_SerializesTargetFormat()
    {
        // Arrange
        var message = new DocumentMessage
        {
            DocumentId = 1,
            Title = "Doc",
            Format = "pdf",
            MinioObjectPath = "1/Doc.pdf",
            Action = DocumentAction.Convert,
            TargetFormat = "html"
        };

        // Act
        var json = System.Text.Json.JsonSerializer.Serialize(message);

        // Assert
        Assert.Contains("\"TargetFormat\":\"html\"", json);
    }
}   