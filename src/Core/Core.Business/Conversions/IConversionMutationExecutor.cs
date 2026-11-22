using System.Data;
using S2S.Core.Business.Contexts;
using S2S.Core.Model.Conversions;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Conversions;

public enum ConversionMutationAction { Approve, Reject, MarkFraud, Cancel, Refund, AdjustRevenue, AdjustSaleAmount, Reopen }

public sealed record ConversionMutationCommand(
    Guid ConversionId,
    ConversionMutationAction Action,
    string ExpectedRowVersion,
    string? Reason = null,
    decimal? Amount = null,
    Guid? DecisionId = null);

// The caller supplies the authenticated actor, including its trusted permission set.
// Background consumers must resolve the actor from a trusted authorization source.
public sealed record ConversionMutationActor(
    Guid UserId,
    string Role,
    IReadOnlySet<string> Permissions,
    string CorrelationId,
    string? IpAddress = null,
    string? UserAgent = null)
{
    // Lấy quyền từ ngữ cảnh xác thực để lệnh nền không tự khai báo quyền của người thực hiện.
    public static ConversionMutationActor From(IUserContext context) => new(
        context.UserId is { } id && id != Guid.Empty ? id : throw new DomainException("unauthorized", "Nguoi dung chua dang nhap.", 401),
        context.Role, context.Permissions, context.CorrelationId, context.IpAddress, context.UserAgent);
}

public interface IConversionMutationExecutor
{
    // Never commits. All conversion, audit, public-history trigger and outbox writes
    // participate in the caller's transaction and roll back with its decision.
    Task<ConversionEntity> ExecuteAsync(
        ConversionMutationCommand command,
        ConversionMutationActor actor,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default);
}
