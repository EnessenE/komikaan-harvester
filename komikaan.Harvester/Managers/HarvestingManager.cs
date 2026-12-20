using System.Diagnostics;
using JNogueira.Discord.WebhookClient;
using komikaan.Common.Models;
using komikaan.Harvester.Interfaces;
using komikaan.Harvester.Models;
using komikaan.Harvester.Suppliers;

namespace komikaan.Harvester.Managers
{

    /// <summary>
    /// Responsible for directing the import flow
    /// Calls different Suppliers and gets their data and passes it on towards our preferred shared data point
    /// </summary>
    public class HarvestingManager : IHostedService
    {
        private readonly IDataContext _dataContext;
        private readonly ILogger<HarvestingManager> _logger;
        private readonly IGardenerContext _gardenerContext;
        private readonly DiscordWebhookClient _discordWebHookClient;
        private readonly GenericGTFSSupplier _genericGTFSSupplier;

        public HarvestingManager(ILogger<HarvestingManager> logger, IDataContext dataContext, IGardenerContext gardenerContext, DiscordWebhookClient discordWebhookClient, GenericGTFSSupplier genericGTFSSupplier)
        {
            _logger = logger;
            _dataContext = dataContext;
            _gardenerContext = gardenerContext;
            _discordWebHookClient = discordWebhookClient;
            _genericGTFSSupplier = genericGTFSSupplier;

            Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("Starting manager");

            await _gardenerContext.StartAsync(cancellationToken);
        }




        private async Task SendMessageAsync(ImportRequest config, string body)
        {
            try
            {
                var message = new DiscordMessage("**Import progress for " + config.Name + "**\n" + body,
                    username: Environment.MachineName,
                    tts: false
                );
                await _discordWebHookClient.SendToDiscordAsync(message);
            }
            catch (Exception ex)
            {
                // A broken webhook must never fail an import or skip the DB bookkeeping
                _logger.LogWarning(ex, "Failed to send Discord notification for {supplier}", config.Name);
            }
        }

        public async Task Harvest(ImportRequest config, CancellationToken cancellationToken = default)
        {
            StaticImportData.CurrentDataOrigin = config.Name;
            StaticImportData.CurrentImportId = config.QueuedImportId;

            try
            {
                var stopwatch = Stopwatch.StartNew();
                _logger.LogInformation("Starting import from {supplier}", config.Name);
                await SendMessageAsync(config, "Starting import, getting feed info");
                var importedStops = await _genericGTFSSupplier.RetrieveFeed(config, cancellationToken);
                _logger.LogInformation("Finished importing data in {time} from {supplier}", stopwatch.Elapsed.ToString("g"), config.Name);
                await SendMessageAsync(config, $"Starting building new data at {stopwatch.Elapsed:g}...");
                await _dataContext.BuildGTFSDatesAsync(config);
                await SendMessageAsync(config, $"Finished building at {stopwatch.Elapsed:g}. Starting to delete old data");
                await _dataContext.DeleteOldDataAsync(config);
                // notify gardeners only after the new import (incl. the stop_times partition) is live
                await _genericGTFSSupplier.NotifyGardenersAsync(config, importedStops);
                await SendMessageAsync(config, "Finished cleaning up old data, marking as complete.");
                await _dataContext.MarkSuccessImportAsync(config);
                _logger.LogInformation("Finished import in {time}", stopwatch.Elapsed.ToString("g"));
                await SendMessageAsync(config, "Finished import in " + stopwatch.Elapsed.ToString("g"));
            }
            catch (Exception error)
            {
                _logger.LogCritical("Failed import for {supplier}", config.Name);
                _logger.LogError(error, "Following error:");
                try
                {
                    // One call records the outcome *and* clears the active request. The old pair
                    // (mark failed, then write "import failed" as progress) left the supplier
                    // pending and overwrote the failure state with a progress string.
                    await _dataContext.MarkDownloadFailure(config, error.Message);
                    _logger.LogInformation("Marked as failed!");
                }
                catch (Exception markError)
                {
                    _logger.LogError(markError, "Failed to mark the import as failed for {supplier}", config.Name);
                }
                await SendMessageAsync(config, "Import failed! <@124928188647211009> \n " + error.Message);
            }
            finally
            {
                // The working directories are cleared at the start of the next import
                GC.Collect();
            }

        }


        public async Task StopAsync(CancellationToken cancellationToken)
        {
            await _gardenerContext.StopAsync(cancellationToken);
        }
    }
}
