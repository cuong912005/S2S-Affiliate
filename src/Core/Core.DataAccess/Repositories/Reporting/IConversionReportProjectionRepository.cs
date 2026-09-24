using System.Data;
using S2S.Contracts.Events;

namespace S2S.Core.DataAccess.Repositories.Reporting;

public interface IConversionReportProjectionRepository
{
    Task<bool> TryBeginEventAsync(ConversionChangedEvent message, IDbTransaction transaction, CancellationToken cancellationToken = default);

    Task UpsertAsync(ConversionChangedEvent message, IDbTransaction transaction, CancellationToken cancellationToken = default);
}
