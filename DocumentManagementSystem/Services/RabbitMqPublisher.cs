using RabbitMQ.AMQP.Client;
using RabbitMQ.AMQP.Client.Impl;
using System.Text;
using System.Text.Json;
using DocumentManagementSystem.Exceptions;
using DocumentManagementSystem.Models;

namespace DocumentManagementSystem.Services;

public class RabbitMqPublisher : IRabbitMqPublisher,IDisposable
{
    private readonly IEnvironment _environment;
    private readonly IConnection _connection;
    private readonly IPublisher _ocrPublisher;
    private readonly IPublisher _convertPublisher;
    private readonly ILogger<RabbitMqPublisher> _logger;

    private const string OcrQueueName = "ocr-queue";
    private const string ConvertQueueName = "convert-queue";

    public RabbitMqPublisher(IConfiguration config, ILogger<RabbitMqPublisher> logger)
    {
        _logger = logger;

        var brokerUri = $"amqp://{config["RABBITMQ_USER"]}:{config["RABBITMQ_PASS"]}" +
                        $"@{config["RABBITMQ_HOST"]}:5672/%2f";

        try
        {
            var settings = ConnectionSettingsBuilder.Create()
                .Uri(new Uri(brokerUri))
                .ContainerId("document-api")
                .Build();

            _environment = AmqpEnvironment.Create(settings);
            _connection = _environment.CreateConnectionAsync().GetAwaiter().GetResult();

            var management = _connection.Management();

            //OCR Queue
            management.Queue(OcrQueueName).Type(QueueType.QUORUM).DeclareAsync().GetAwaiter().GetResult();
            _ocrPublisher = _connection.PublisherBuilder().Queue(OcrQueueName).BuildAsync().GetAwaiter().GetResult();

            //Convert Queue
            management.Queue(ConvertQueueName).Type(QueueType.QUORUM).DeclareAsync().GetAwaiter().GetResult();
            _convertPublisher = _connection.PublisherBuilder().Queue(ConvertQueueName).BuildAsync().GetAwaiter().GetResult();

            _logger.LogInformation("RabbitMQ connected. Queues '{Ocr}' and '{Convert}' ready.",
                OcrQueueName, ConvertQueueName);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Failed to connect to RabbitMQ");
            throw new MessagingException("Cannot connect to RabbitMQ", ex);
        }
    }

    public async Task PublishDocumentAsync(DocumentMessage message)
    {
        await PublishAsync(_ocrPublisher, OcrQueueName, message);
    }

    public async Task PublishConversionAsync(DocumentMessage message)
    {
        await PublishAsync(_convertPublisher, ConvertQueueName, message);
    }

    private async Task PublishAsync(IPublisher publisher, string queueName, DocumentMessage message)
    {
        try
        {
            var json = JsonSerializer.Serialize(message);
            var body = Encoding.UTF8.GetBytes(json);
            var amqpMessage = new AmqpMessage(body);

            var result = await publisher.PublishAsync(amqpMessage);

            if (result.Outcome.State != OutcomeState.Accepted)
                throw new MessagingException($"Message rejected: {result.Outcome.State}");

            _logger.LogInformation("Published to '{Queue}': DocId={Id}, Title='{Title}'",
                queueName, message.DocumentId, message.Title);
        }
        catch (MessagingException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Publish failed for DocId={Id}", message.DocumentId);
            throw new MessagingException($"Publish failed for document {message.DocumentId}", ex);
        }
    }

    public void Dispose()
    {
        _ocrPublisher?.CloseAsync().GetAwaiter().GetResult();
        _convertPublisher?.CloseAsync().GetAwaiter().GetResult();
        _connection?.Dispose();
        _environment?.CloseAsync().GetAwaiter().GetResult();
    }
}