using System.Xml.Linq;
using BatchProcessor.Models;
using Npgsql;

namespace BatchProcessor;

public class BatchProcessorService : BackgroundService
{
    private readonly ILogger<BatchProcessorService> _logger;
    private readonly IConfiguration _config;
    private readonly AccessLogParser _parser;
    private readonly string _dbConnectionString;

    private string _inputFolder;
    private string _archiveFolder;
    private string _filePattern;
    private TimeSpan _schedule;
    private bool _removeAfterProcess;

    public BatchProcessorService(ILogger<BatchProcessorService> logger, IConfiguration config)
    {
        _logger = logger;
        _config = config;
        _parser = new AccessLogParser();

        _inputFolder = config["Batch:InputFolder"] ?? "/data/input";
        _archiveFolder = config["Batch:ArchiveFolder"] ?? "/data/archive";
        _filePattern = config["Batch:FilePattern"] ?? "access-log-*.xml";
        _schedule = TimeSpan.Parse(config["Batch:Schedule"] ?? "01:00:00");
        _removeAfterProcess = config["Batch:RemoveAfterProcess"] == "true";

        _dbConnectionString = config["ConnectionStrings__Default"]
            ?? "Host=postgres;Database=documentsystem;Username=postgres;Password=root";

        Directory.CreateDirectory(_inputFolder);
        Directory.CreateDirectory(_archiveFolder);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Batch Processor started. Schedule: {Schedule}, Input: {Input}, Pattern: {Pattern}",
            _schedule, _inputFolder, _filePattern);

        //Initialer Lauf bei Start (für Testing)
        await ProcessFilesAsync();

        //FileSystemWatcher: verarbeitet sofort neue Dateien im Input-Ordner
        using var watcher = new FileSystemWatcher(_inputFolder)
        {
            Filter = _filePattern,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime
        };

        var debounce = new SemaphoreSlim(1, 1);
        watcher.Created += async (sender, e) =>
        {
            //Debounce: wartet kurz, bis die Datei vollständig geschrieben ist
            await Task.Delay(500, stoppingToken);
            await debounce.WaitAsync(stoppingToken);
            try
            {
                _logger.LogInformation("New file detected: {File}", e.FullPath);
                await ProcessFilesAsync();
            }
            finally
            {
                debounce.Release();
            }
        };

        watcher.EnableRaisingEvents = true;
        _logger.LogInformation("File watcher active on {Folder}", _inputFolder);

        //Scheduled Runs (täglich)
        while (!stoppingToken.IsCancellationRequested)
        {
            var now = DateTime.Now;
            var nextRun = now.Date + _schedule;
            if (nextRun <= now) nextRun = nextRun.AddDays(1);

            var delay = nextRun - now;
            _logger.LogInformation("Next run at {NextRun} (in {Delay})", nextRun, delay);
            await Task.Delay(delay, stoppingToken);

            if (stoppingToken.IsCancellationRequested) break;
            await ProcessFilesAsync();
        }
    }

    private async Task ProcessFilesAsync()
    {
        var files = Directory.GetFiles(_inputFolder, _filePattern);
        _logger.LogInformation("Found {Count} file(s) to process.", files.Length);

        foreach (var file in files)
        {
            try
            {
                _logger.LogInformation("Processing {File}...", Path.GetFileName(file));
                var entries = _parser.Parse(file);
                await StoreEntriesAsync(entries);
                _logger.LogInformation("Stored {Count} entries from {File}.", entries.Count, Path.GetFileName(file));

                //Archive or remove
                if (_removeAfterProcess)
                {
                    File.Delete(file);
                }
                else
                {
                    var archivePath = Path.Combine(_archiveFolder, Path.GetFileName(file));
                    File.Move(file, archivePath, overwrite: true);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process {File}", file);
            }
        }
    }

    private async Task StoreEntriesAsync(List<AccessLogEntry> entries)
    {
        if (entries.Count == 0) return;

        await using var conn = new NpgsqlConnection(_dbConnectionString);
        await conn.OpenAsync();

        //Tabelle sicherstellen
        await using (var createCmd = conn.CreateCommand())
        {
            createCmd.CommandText = """
                CREATE TABLE IF NOT EXISTS "AccessLogs" (
                    "Id" SERIAL PRIMARY KEY,
                    "LogId" TEXT NOT NULL,
                    "Timestamp" TIMESTAMPTZ NOT NULL,
                    "IpAddress" TEXT NOT NULL,
                    "UserId" TEXT NOT NULL,
                    "Action" TEXT NOT NULL,
                    "Resource" TEXT NOT NULL,
                    "Status" INT NOT NULL,
                    "DurationMs" INT NOT NULL,
                    "Source" TEXT NOT NULL,
                    "FileName" TEXT NOT NULL,
                    "ProcessedAt" TIMESTAMPTZ NOT NULL
                );
                """;
            await createCmd.ExecuteNonQueryAsync();
        }

        //Batch-Insert
        await using var tx = await conn.BeginTransactionAsync();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO "AccessLogs" ("LogId", "Timestamp", "IpAddress", "UserId", "Action", "Resource", "Status", "DurationMs", "Source", "FileName", "ProcessedAt")
                VALUES (@logId, @ts, @ip, @user, @action, @resource, @status, @duration, @source, @file, @processed)
                """;

            cmd.Parameters.AddWithValue("@logId", "");
            cmd.Parameters.AddWithValue("@ts", "");
            cmd.Parameters.AddWithValue("@ip", "");
            cmd.Parameters.AddWithValue("@user", "");
            cmd.Parameters.AddWithValue("@action", "");
            cmd.Parameters.AddWithValue("@resource", "");
            cmd.Parameters.AddWithValue("@status", 0);
            cmd.Parameters.AddWithValue("@duration", 0);
            cmd.Parameters.AddWithValue("@source", "");
            cmd.Parameters.AddWithValue("@file", "");
            cmd.Parameters.AddWithValue("@processed", DateTime.UtcNow);

            foreach (var e in entries)
            {
                cmd.Parameters["@logId"].Value = e.LogId;
                cmd.Parameters["@ts"].Value = e.Timestamp;
                cmd.Parameters["@ip"].Value = e.IpAddress;
                cmd.Parameters["@user"].Value = e.UserId;
                cmd.Parameters["@action"].Value = e.Action;
                cmd.Parameters["@resource"].Value = e.Resource;
                cmd.Parameters["@status"].Value = e.Status;
                cmd.Parameters["@duration"].Value = e.DurationMs;
                cmd.Parameters["@source"].Value = e.Source;
                cmd.Parameters["@file"].Value = e.FileName;
                cmd.Parameters["@processed"].Value = e.ProcessedAt;

                await cmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            _logger.LogInformation("Committed {Count} entries.", entries.Count);
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }
}