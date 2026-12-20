using Dapper;
using komikaan.Common.Models;
using komikaan.Harvester.Interfaces;
using komikaan.Harvester.Suppliers;
using System.Data;
using komikaan.Harvester.Models;

namespace komikaan.Harvester.Contexts;

internal class PostgresContext : IDataContext
{
    private readonly ILogger<PostgresContext> _logger;
    private readonly GTFSContext _gtfsContext;

    private readonly string _connectionString;

    public PostgresContext(ILogger<PostgresContext> logger, GTFSContext gtfsContext, IConfiguration configuration)
    {
        _logger = logger;
        _gtfsContext = gtfsContext;
        _connectionString = configuration.GetConnectionString("gtfs") ?? throw new InvalidOperationException("A GTFS postgres database connection should be defined!");

    }

    public async Task MarkStartImportAsync(ImportRequest config)
    {
        using var dbConnection = new Npgsql.NpgsqlConnection(_connectionString);

        await dbConnection.ExecuteAsync(
         @"CALL public.import_transition(p_name => @p_name, p_event => 'started', p_import_id => @p_import_id)",
        new
        {
            p_name = config.Name,
            p_import_id = config.QueuedImportId == Guid.Empty ? (Guid?)null : config.QueuedImportId,
        },
             commandType: CommandType.Text
         );
    }

    public async Task MarkSuccessImportAsync(ImportRequest config)
    {
        using var dbConnection = new Npgsql.NpgsqlConnection(_connectionString);

        await dbConnection.ExecuteAsync(
         @"CALL public.import_transition(p_name => @p_name, p_event => 'succeeded')",
        new
        {
            p_name = config.Name,
        },
             commandType: CommandType.Text
         );
    }

    public async Task UpdateImportStatusAsync(ImportRequest config, string importStatus)
    {
        _logger.LogInformation("Setting state to {state}", importStatus);
        using var dbConnection = new Npgsql.NpgsqlConnection(_connectionString);

        await dbConnection.ExecuteAsync(
         @"CALL public.import_transition(p_name => @p_name, p_event => 'activity', p_activity => @p_activity)",
        new
        {
            p_name = config.Name,
            p_activity = importStatus,
        },
             commandType: CommandType.Text
         );
    }

    /// <summary>
    /// Marks the import as failed and releases the request. Clearing the active request is what
    /// lets the file detector poll this supplier again on its next cycle; the old call path left
    /// the supplier pending forever, which is why the detector needed an abandoned-request timeout.
    /// </summary>
    public async Task MarkDownloadFailure(ImportRequest config, string? reason = null)
    {
        using var dbConnection = new Npgsql.NpgsqlConnection(_connectionString);

        await dbConnection.ExecuteAsync(
         @"CALL public.import_transition(p_name => @p_name, p_event => 'failed', p_reason => @p_reason)",
        new
        {
            p_name = config.Name,
            p_reason = string.IsNullOrWhiteSpace(reason) ? "import failed" : Truncate(reason!, 500),
        },
             commandType: CommandType.Text
         );
    }

    private static string Truncate(string value, int max)
    {
        return value.Length <= max ? value : value[..max];
    }

    public async Task BuildGTFSDatesAsync(ImportRequest config)
    {
        _logger.LogWarning("Started building GTFS dates");
        using var dbConnection = new Npgsql.NpgsqlConnection(_connectionString);
        await dbConnection.ExecuteAsync(
          @"CALL public.harvester_rebuild_gtfs_service_dates(@id, @dataorigin)",
             new
             {
                 id = config.QueuedImportId,
                 dataorigin = config.Name,
             },
              commandType: CommandType.Text
          );
    }

    public async Task DeleteOldDataAsync(ImportRequest config)
    {
        _logger.LogWarning("Moving to last import");
        using var dbConnection = new Npgsql.NpgsqlConnection(_connectionString);
        await dbConnection.ExecuteAsync(
            @"CALL public.move_to_new_import(@id, @dataorigin)",
            new
            {
                id = config.QueuedImportId,
                dataorigin = config.Name,
            },
            commandType: CommandType.Text
        );
    }
}