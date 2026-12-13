using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using System.Text;
using System.Text.Json;
using Shared;
using OcrWorker.Services;
using Minio;
using Minio.DataModel.Args;
using Tesseract;
using System.Diagnostics;
using Npgsql;

namespace OcrWorker;

public class OcrWorkerService : BackgroundService
{
    private IConnection? _connection;
    private IChannel? _channel;
    private readonly ILogger<OcrWorkerService> _logger;
    private readonly IConfiguration _config;
    private readonly IMinioClient _minioClient;
    private readonly TesseractEngine _tesseract;
    private readonly PdfToImageConverter _pdfConverter;
    private const string QueueName = "ocr-queue";
    private const string IndexQueueName = "index-queue";
    private const string GenAiQueueName = "genai-queue";
    private const string BucketName = "documents";
    private readonly string _dbConnectionString;

    public OcrWorkerService(ILogger<OcrWorkerService> logger, IConfiguration config)
    {
        _logger = logger;
        _config = config;

        _minioClient = new MinioClient()
            .WithEndpoint(config["MINIO_ENDPOINT"] ?? "minio:9000")
            .WithCredentials(
                config["MINIO_ACCESS_KEY"] ?? "minioadmin",
                config["MINIO_SECRET_KEY"] ?? "minioadmin")
            .WithSSL(false)
            .Build();

        //Tesseract: Zeige Richtung "tessdata" Ordner (language files)
        var tessDataPath = config["TESSDATA_PREFIX"] ?? "/usr/share/tesseract-ocr/5/tessdata";
        _tesseract = new TesseractEngine(tessDataPath, "eng", EngineMode.LstmOnly);

        _pdfConverter = new PdfToImageConverter();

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

        // Retry until RabbitMQ is reachable
        int attempt = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _connection = await factory.CreateConnectionAsync(stoppingToken);
                break;
            }
            catch (Exception ex) when (ex is BrokerUnreachableException || ex is AggregateException)
            {
                attempt++;
                var delay = TimeSpan.FromSeconds(Math.Min(30, 2 * attempt)); // 2s, 4s, 6s... max 30s
                _logger.LogWarning(
                    "RabbitMQ not reachable (attempt {Attempt}). Retrying in {Delay}s...",
                    attempt, delay.TotalSeconds);
                await Task.Delay(delay, stoppingToken);
            }
        }

        if (stoppingToken.IsCancellationRequested) return;

        _channel = await _connection!.CreateChannelAsync();

        var quorumArgs = new Dictionary<string, object?> { ["x-queue-type"] = "quorum" };

        await _channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false, arguments: quorumArgs);
        await _channel.QueueDeclareAsync(IndexQueueName, durable: true, exclusive: false, autoDelete: false, arguments: quorumArgs);
        await _channel.QueueDeclareAsync(GenAiQueueName, durable: true, exclusive: false, autoDelete: false, arguments: quorumArgs);
        await _channel.BasicQosAsync(0, 1, false);

        _logger.LogInformation("OCR Worker started. Listening on '{Queue}'.", QueueName);

        var consumer = new AsyncEventingBasicConsumer(_channel);

        consumer.ReceivedAsync += async (model, ea) =>
        {
            var body = Encoding.UTF8.GetString(ea.Body.Span);
            _logger.LogInformation("Message received: {Body}", body);

            var msg = JsonSerializer.Deserialize<DocumentMessage>(body);

            if (msg is null)
            {
                _logger.LogWarning("Failed to deserialize message, skipping.");
                await _channel!.BasicAckAsync(ea.DeliveryTag, false);
                return;
            }

            try
            {
                var format = msg.Format.ToLower();

                // Nicht-PDF: Text direkt extrahieren und an GenAI senden
                if (format is "docx" or "odt" or "html" or "txt")
                {
                    _logger.LogInformation("Non-PDF file ({Format}) for DocId={Id}, extracting text directly.", format, msg.DocumentId);

                    var inputPath = await DownloadFromMinio(msg.MinioObjectPath);
                    string textContent;

                    if (format is "html" or "txt")
                    {
                        textContent = await File.ReadAllTextAsync(inputPath);
                    }
                    else
                    {
                        // DOCX/ODT: LibreOffice → TXT
                        var outDir = Path.Combine(Path.GetTempPath(), $"text-{msg.DocumentId}");
                        Directory.CreateDirectory(outDir);

                        var psi = new ProcessStartInfo
                        {
                            FileName = "libreoffice",
                            Arguments = $"--headless --convert-to txt:Text --outdir \"{outDir}\" \"{inputPath}\"",
                            UseShellExecute = false,
                            RedirectStandardError = true
                        };
                        using var process = Process.Start(psi)!;
                        await process.WaitForExitAsync();

                        var txtFile = Path.Combine(outDir, Path.GetFileNameWithoutExtension(inputPath) + ".txt");
                        textContent = File.Exists(txtFile) ? await File.ReadAllTextAsync(txtFile) : "";
                        Directory.Delete(outDir, recursive: true);
                    }

                    File.Delete(inputPath);

                    if (string.IsNullOrWhiteSpace(textContent))
                    {
                        _logger.LogWarning("No text extracted for DocId={Id} ({Format}).", msg.DocumentId, format);
                        await SetStatusFailedAsync(msg.DocumentId);
                        await _channel!.BasicAckAsync(ea.DeliveryTag, false);
                        return;
                    }

                    var textResult = new OcrResultMessage
                    {
                        DocumentId = msg.DocumentId,
                        Title = msg.Title,
                        TextContent = textContent.Trim(),
                        MeanConfidence = 100.0,
                        ProcessedAt = DateTime.UtcNow
                    };

                    var textJson = JsonSerializer.SerializeToUtf8Bytes(textResult);
                    await _channel!.BasicPublishAsync(exchange: "", routingKey: GenAiQueueName, body: textJson);
                    await _channel!.BasicAckAsync(ea.DeliveryTag, false);
                    return;
                }
                
                _logger.LogInformation(
                    "Processing DocId={Id} ('{Title}') — fetching from MinIO.",
                    msg.DocumentId, msg.Title);

                //1. Downloade PDF von MinIO
                var pdfPath = await DownloadFromMinio(msg.MinioObjectPath);

                //2. Konvertiere PDF Seiten zu Bilder
                var workDir = Path.Combine(Path.GetTempPath(), $"ocr-{msg.DocumentId}");
                var images = _pdfConverter.ConvertPdfToImages(pdfPath, workDir);
                _logger.LogInformation("Converted {Count} page(s) to images.", images.Count);

                //3. Nutze Tesseract auf jeder Seite
                var sb = new StringBuilder();
                double totalConfidence = 0;
                foreach (var imgPath in images)
                {
                    using var pix = Pix.LoadFromFile(imgPath);
                    using var page = _tesseract.Process(pix);
                    sb.Append(page.GetText()).Append('\n');
                    totalConfidence += page.GetMeanConfidence();
                }
                double meanConfidence = images.Count > 0 ? totalConfidence / images.Count : 0;

                //4. Publishe Ergebnis zu index-queue
                var ocrResult = new OcrResultMessage
                {
                    DocumentId = msg.DocumentId,
                    Title = msg.Title,
                    TextContent = sb.ToString().Trim(),
                    MeanConfidence = meanConfidence,
                    ProcessedAt = DateTime.UtcNow
                };

                var resultJson = JsonSerializer.SerializeToUtf8Bytes(ocrResult);
                await _channel!.BasicPublishAsync(exchange: "", routingKey: IndexQueueName, body: resultJson);

                _logger.LogInformation("OCR complete for DocId={Id}. Confidence: {Confidence:P1}. Published to index-queue.",
                    msg.DocumentId, meanConfidence);

                await _channel!.BasicPublishAsync(exchange: "", routingKey: GenAiQueueName, body: resultJson);

                _logger.LogInformation("Published to genai-queue for DocId={Id}.", msg.DocumentId);

                //5. Bereinige temp Dateien
                Directory.Delete(workDir, recursive: true);
                File.Delete(pdfPath);

                await _channel!.BasicAckAsync(ea.DeliveryTag, false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process message {Tag}.", ea.DeliveryTag);
                await _channel!.BasicNackAsync(ea.DeliveryTag, false, requeue: false);
            }
        };

        await _channel.BasicConsumeAsync(QueueName, autoAck: false, consumer: consumer);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        await Task.Delay(Timeout.Infinite, cts.Token);
    }

    private async Task<string> DownloadFromMinio(string objectName)
    {
        var pdfPath = Path.Combine(Path.GetTempPath(), $"download-{Guid.NewGuid():N}.pdf");
        using var fs = File.Create(pdfPath);

        await _minioClient.GetObjectAsync(new GetObjectArgs()
            .WithBucket(BucketName)
            .WithObject(objectName)
            .WithCallbackStream(stream => stream.CopyTo(fs)));

        return pdfPath;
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
                UPDATE "Documents" SET "Status" = 'FAILED' WHERE "Id" = @id
                """;
            cmd.Parameters.AddWithValue("@id", documentId);
            await cmd.ExecuteNonQueryAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set status to FAILED for DocId={Id}", documentId);
        }
    }

    public override void Dispose()
    {
        _channel?.Dispose();
        _connection?.Dispose();
        base.Dispose();
    }
}