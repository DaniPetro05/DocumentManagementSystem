namespace DocumentManagementSystem.Services;

public interface IRabbitMqPublisher
{
    Task PublishDocumentAsync(DocumentMessage message);
    Task PublishConversionAsync(DocumentMessage message);
}   