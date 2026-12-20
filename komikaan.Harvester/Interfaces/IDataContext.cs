using komikaan.Common.Models;
using komikaan.Harvester.Models;

namespace komikaan.Harvester.Interfaces;

public interface IDataContext
{
    /// <summary>Marks the import failed and releases the active request, so the supplier is retried.</summary>
    Task MarkDownloadFailure(ImportRequest config, string? reason = null);
    Task DeleteOldDataAsync(ImportRequest config);
    Task MarkStartImportAsync(ImportRequest config);
    Task MarkSuccessImportAsync(ImportRequest config);
    Task UpdateImportStatusAsync(ImportRequest config, string importStatus);
    Task BuildGTFSDatesAsync(ImportRequest config);
}