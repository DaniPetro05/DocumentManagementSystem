using System.Text;
using System.Text.Json;
using Google.GenAI;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Shared;

namespace GenAiWorker;

public class GenAiWorkerService : BackgroundService
{
    private readonly ILogger<GenAiWorkerService> _logger;
    private readonly IConfiguration _config;
    private IConnection? _connection;
    private IChannel? _channel;
    private readonly Client _geminiClient;
    private readonly string _dbConnectionString;
    private readonly string _model;

    private const string QueueName = "genai-queue";

    public GenAiWorkerService(ILogger<GenAiWorkerService> logger, IConfiguration config)
    {
        _logger = logger;
        _config = config;

        var apiKey = config["GEMINI_API_KEY"]
            ?? throw new InvalidOperationException("GEMINI_API_KEY is not set.");

        _geminiClient = new Client(apiKey: apiKey);
        _model = config["GEMINI_MODEL"] ?? "gemini-2.5-flash";
        _dbConnectionString = config["ConnectionStrings__Default"]
            ?? "Host=postgres;Database=documentsystem;Username=postgres;Password=root";
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _config["RABBITMQ_HOST"] ?? "rabbitmq",
            UserName = _config["RABBITMQ_USER"] ?? "admin",
            Password = _config["RABBITMQ_PASS"] ?? "secure_password",
            AutomaticRecoveryEnabled = true
        };

        // Retry loop (same pattern as OCR worker)
        int attempt = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _connection = await factory.CreateConnectionAsync(stoppingToken);
                break;
            }
            catch (BrokerUnreachableException)
            {
                attempt++;
                var delay = TimeSpan.FromSeconds(Math.Min(30, 2 * attempt));
                _logger.LogWarning("RabbitMQ not reachable (attempt {Attempt}). Retrying in {Delay}s...", attempt, delay.TotalSeconds);
                await Task.Delay(delay, stoppingToken);
            }
        }
        if (stoppingToken.IsCancellationRequested) return;

        _channel = await _connection!.CreateChannelAsync();

        var quorumArgs = new Dictionary<string, object?> { ["x-queue-type"] = "quorum" };
        await _channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false, arguments: quorumArgs);
        await _channel.BasicQosAsync(0, 1, false);

        _logger.LogInformation("GenAI Worker started. Listening on '{Queue}'.", QueueName);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        /*consumer.ReceivedAsync += async (model, ea) =>
        {
            try
            {
                var body = Encoding.UTF8.GetString(ea.Body.Span);
                var msg = JsonSerializer.Deserialize<OcrResultMessage>(body);

                if (msg is null || string.IsNullOrWhiteSpace(msg.TextContent))
                {
                    _logger.LogWarning("Empty or invalid OCR result, skipping.");
                    await _channel!.BasicAckAsync(ea.DeliveryTag, false);
                    return;
                }

                _logger.LogInformation("Generating summary for DocId={Id} ('{Title}')...", msg.DocumentId, msg.Title);

                var summary = await GenerateSummaryAsync(msg.TextContent, stoppingToken);

                await StoreSummaryAsync(msg.DocumentId, summary, msg.TextContent);

                _logger.LogInformation("Summary stored for DocId={Id}.", msg.DocumentId);
                await _channel!.BasicAckAsync(ea.DeliveryTag, false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to generate/store summary.");
                await _channel!.BasicNackAsync(ea.DeliveryTag, false, requeue: false);
            }
        };*/

        consumer.ReceivedAsync += async (model, ea) =>
        {
            try
            {
                var body = Encoding.UTF8.GetString(ea.Body.Span);
                var msg = JsonSerializer.Deserialize<OcrResultMessage>(body);

                if (msg is null || string.IsNullOrWhiteSpace(msg.TextContent))
                {
                    await _channel!.BasicAckAsync(ea.DeliveryTag, false);
                    return;
                }

                _logger.LogInformation("Generating summary for DocId={Id} ('{Title}')...", msg.DocumentId, msg.Title);

                var summary = await GenerateSummaryAsync(msg.TextContent, stoppingToken);
                await StoreSummaryAsync(msg.DocumentId, summary, msg.TextContent);

                _logger.LogInformation("Summary stored for DocId={Id}.", msg.DocumentId);
                await _channel!.BasicAckAsync(ea.DeliveryTag, false);
            }
            catch (Google.GenAI.ServerError ex) when (ex.Message.Contains("high demand") || ex.Message.Contains("429"))
            {
                //Requeue mit Delay
                /*_logger.LogWarning("Gemini rate limited. Requeuing DocId={Id}.", 
                    JsonSerializer.Deserialize<OcrResultMessage>(Encoding.UTF8.GetString(ea.Body.Span))?.DocumentId);
                await _channel!.BasicNackAsync(ea.DeliveryTag, false, requeue: true);
                await Task.Delay(30000, stoppingToken);*/

                if (ea.Redelivered)
                {
                    //_logger.LogError("Gemini still rate-limited after retry. Dropping DocId={Id}.", msg.DocumentId);
                    //_logger.LogError("Gemini still rate-limited after retry. Dropping DocId={Id}", 
                    //JsonSerializer.Deserialize<OcrResultMessage>(Encoding.UTF8.GetString(ea.Body.Span))?.DocumentId);
                    //await _channel!.BasicNackAsync(ea.DeliveryTag, false, requeue: false);
                    var docId = JsonSerializer.Deserialize<OcrResultMessage>(Encoding.UTF8.GetString(ea.Body.Span))?.DocumentId ?? 0;
                    _logger.LogError("Gemini still rate-limited after retry. Dropping DocId={Id}", docId);
                    await SetStatusFailedAsync(docId);
                    await _channel!.BasicNackAsync(ea.DeliveryTag, false, requeue: false);
                }
                else
                {
                    await _channel!.BasicNackAsync(ea.DeliveryTag, false, requeue: true);
                    await Task.Delay(30000, stoppingToken);
                }
            }
            catch (Exception ex)
            {
                //_logger.LogError(ex, "Failed to generate/store summary.");
                //await _channel!.BasicNackAsync(ea.DeliveryTag, false, requeue: false);
                var docId = JsonSerializer.Deserialize<OcrResultMessage>(Encoding.UTF8.GetString(ea.Body.Span))?.DocumentId ?? 0;
                _logger.LogError(ex, "Failed to generate/store summary for DocId={Id}.", docId);
                await SetStatusFailedAsync(docId);
                await _channel!.BasicNackAsync(ea.DeliveryTag, false, requeue: false);
            }
        };

        await _channel.BasicConsumeAsync(QueueName, autoAck: false, consumer: consumer);
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    /*private async Task<string> GenerateSummaryAsync(string text, CancellationToken ct)
    {
        //Truncate very long texts to stay within token limits
        var input = text.Length > 50_000 ? text[..50_000] : text;

        var response = await _geminiClient.Models.GenerateContentAsync(
            model: _model,
            contents: $"Summarize the following document in 3-5 concise sentences. Focus on the main topics and key facts.\n\n{input}",
            cancellationToken: ct
        );

        return response.Candidates[0]!.Content!.Parts[0]!.Text!;
    }*/

    private async Task<string> GenerateSummaryAsync(string text, CancellationToken ct)
    {
        var input = text.Length > 50_000 ? text[..50_000] : text;

        var response = await _geminiClient.Models.GenerateContentAsync(
            model: _model,
            contents: $"Summarize the following document in 3-5 concise sentences.\n\n{input}",
            cancellationToken: ct
        );

        var candidate = response.Candidates?.FirstOrDefault();
        var textPart = candidate?.Content?.Parts?.FirstOrDefault(p => !string.IsNullOrEmpty(p.Text));

        return textPart?.Text
            ?? throw new InvalidOperationException("Gemini returned an empty or unexpected response.");
    }

    private async Task StoreSummaryAsync(int documentId, string summary, string ocrText)
    {
        await using var conn = new NpgsqlConnection(_dbConnectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE "Documents"
            SET "Summary" = @summary, "OcrText" = @ocrText, "Status" = 'SUMMARIZED'
            WHERE "Id" = @id
            """;
        cmd.Parameters.AddWithValue("@summary", summary);
        cmd.Parameters.AddWithValue("@ocrText", ocrText);
        cmd.Parameters.AddWithValue("@id", documentId);

        var rows = await cmd.ExecuteNonQueryAsync();
        if (rows == 0)
            _logger.LogWarning("No document found with Id={Id} to update.", documentId);
    }

    private async Task SetStatusFailedAsync(int documentId)
    {
        if (documentId == 0) return;
        try
        {
            await using var conn = new NpgsqlConnection(_dbConnectionString);
            await conn.OpenAsync();

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE "Documents"
                SET "Status" = 'FAILED'
                WHERE "Id" = @id
                """;
            cmd.Parameters.AddWithValue("@id", documentId);
            await cmd.ExecuteNonQueryAsync();
        }
        catch (Exception dbEx)
        {
            _logger.LogError(dbEx, "Failed to set status to FAILED for DocId={Id}", documentId);
        }
    }

    public override void Dispose()
    {
        _channel?.Dispose();
        _connection?.Dispose();
        base.Dispose();
    }
}