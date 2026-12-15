using System.Diagnostics;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using System.Text;
using System.Text.Json;
using Shared;
using Minio;
using Minio.DataModel.Args;
using Npgsql;

namespace ConversionWorker;

public class ConversionWorkerService : BackgroundService
{
    private IConnection? _connection;
    private IChannel? _channel;
    private readonly ILogger<ConversionWorkerService> _logger;
    private readonly IConfiguration _config;
    private readonly IMinioClient _minioClient;
    private readonly string _dbConnectionString;
    private const string QueueName = "convert-queue";
    private const string BucketName = "documents";

    public ConversionWorkerService(ILogger<ConversionWorkerService> logger, IConfiguration config)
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
                var delay = TimeSpan.FromSeconds(Math.Min(30, 2 * attempt));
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
        await _channel.BasicQosAsync(0, 1, false);

        await EnsureBucketExistsAsync();

        _logger.LogInformation("Conversion Worker started. Listening on '{Queue}'.", QueueName);

        var consumer = new AsyncEventingBasicConsumer(_channel);

        consumer.ReceivedAsync += async (model, ea) =>
        {
            var body = Encoding.UTF8.GetString(ea.Body.Span);
            var msg = JsonSerializer.Deserialize<DocumentMessage>(body);

            if (msg is null || msg.Action != DocumentAction.Convert || string.IsNullOrEmpty(msg.TargetFormat))
            {
                _logger.LogWarning("Skipping message: not a valid Convert action.");
                await _channel!.BasicAckAsync(ea.DeliveryTag, false);
                return;
            }

            try
            {
                _logger.LogInformation(
                    "Converting DocId={Id} ('{Title}') from {From} to {To}.",
                    msg.DocumentId, msg.Title, msg.Format, msg.TargetFormat);

                // 1. Original aus MinIO laden
                var inputPath = await DownloadFromMinio(msg.MinioObjectPath, msg.Format.ToLower());

                // 2. LibreOffice headless aufrufen
                var outDir = Path.Combine(Path.GetTempPath(), $"convert-{msg.DocumentId}");
                Directory.CreateDirectory(outDir);

                var psi = new ProcessStartInfo
                {
                    FileName = "libreoffice",
                    Arguments = $"--headless --convert-to {msg.TargetFormat} --outdir \"{outDir}\" \"{inputPath}\"",
                    UseShellExecute = false,
                    RedirectStandardError = true
                };

                using var process = Process.Start(psi)
                    ?? throw new InvalidOperationException("Failed to start LibreOffice.");

                var stderr = await process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync(stoppingToken);

                if (process.ExitCode != 0)
                    throw new Exception($"LibreOffice exited with code {process.ExitCode}: {stderr}");

                // 3. Ergebnis finden (LibreOffice benennt nach: {basename}.{targetformat})
                var outputFileName = Path.GetFileNameWithoutExtension(inputPath) + "." + msg.TargetFormat;
                var outputPath = Path.Combine(outDir, outputFileName);

                if (!File.Exists(outputPath))
                    throw new FileNotFoundException($"Expected output not found: {outputPath}");

                // 4. Ergebnis nach MinIO hochladen
                var objectName = $"{msg.DocumentId}/converted/{msg.TargetFormat}";
                await UploadToMinio(objectName, outputPath);

                // 5. DB-Eintrag erstellen
                await StoreConvertedDocumentAsync(msg.DocumentId, msg.TargetFormat, objectName, new FileInfo(outputPath).Length);

                // 6. Bereinigen
                File.Delete(inputPath);
                Directory.Delete(outDir, recursive: true);

                _logger.LogInformation("Conversion complete for DocId={Id} → {Format}.", msg.DocumentId, msg.TargetFormat);
                await _channel!.BasicAckAsync(ea.DeliveryTag, false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Conversion failed for DocId={Id}.", msg.DocumentId);
                await _channel!.BasicNackAsync(ea.DeliveryTag, false, requeue: false);
            }
        };

        await _channel.BasicConsumeAsync(QueueName, autoAck: false, consumer: consumer);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        await Task.Delay(Timeout.Infinite, cts.Token);
    }

    private async Task<string> DownloadFromMinio(string objectName, string format)
    {
        var path = Path.Combine(Path.GetTempPath(), $"convert-input-{Guid.NewGuid():N}.{format}");
        using var fs = File.Create(path);

        await _minioClient.GetObjectAsync(new GetObjectArgs()
            .WithBucket(BucketName)
            .WithObject(objectName)
            .WithCallbackStream(stream => stream.CopyTo(fs)));

        return path;
    }

    private async Task UploadToMinio(string objectName, string filePath)
    {
        var size = new FileInfo(filePath).Length;

        using var fs = File.OpenRead(filePath);
        await _minioClient.PutObjectAsync(new PutObjectArgs()
            .WithBucket(BucketName)
            .WithObject(objectName)
            .WithStreamData(fs)
            .WithObjectSize(size));
    }

    private async Task StoreConvertedDocumentAsync(int documentId, string targetFormat, string minioPath, long fileSize)
    {
        await using var conn = new NpgsqlConnection(_dbConnectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "ConvertedDocuments" ("DocumentId", "TargetFormat", "MinioObjectPath", "FileSize", "CreatedAt")
            VALUES (@docId, @format, @path, @size, @createdAt)
            ON CONFLICT DO NOTHING
            """;
        cmd.Parameters.AddWithValue("@docId", documentId);
        cmd.Parameters.AddWithValue("@format", targetFormat);
        cmd.Parameters.AddWithValue("@path", minioPath);
        cmd.Parameters.AddWithValue("@size", fileSize);
        cmd.Parameters.AddWithValue("@createdAt", DateTime.UtcNow);

        await cmd.ExecuteNonQueryAsync();
    }

    private async Task EnsureBucketExistsAsync()
    {
        var exists = await _minioClient.BucketExistsAsync(
            new BucketExistsArgs().WithBucket(BucketName));
        if (!exists)
            await _minioClient.MakeBucketAsync(
                new MakeBucketArgs().WithBucket(BucketName));
    }

    public override void Dispose()
    {
        _channel?.Dispose();
        _connection?.Dispose();
        base.Dispose();
    }
}