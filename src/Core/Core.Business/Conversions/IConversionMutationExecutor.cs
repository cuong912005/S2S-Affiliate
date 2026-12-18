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

// Bên gọi truyền tác nhân đã xác thực cùng tập quyền lấy từ nguồn tin cậy.
// Tiến trình tiêu thụ nền phải xác định tác nhân từ nguồn phân quyền tin cậy.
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
    // Bên gọi chịu trách nhiệm commit. Mọi thao tác ghi chuyển đổi, nhật ký kiểm toán, trigger lịch sử công khai và outbox
    // đều thuộc giao dịch của bên gọi và cùng được hoàn tác nếu giao dịch bị hủy.
    Task<ConversionEntity> ExecuteAsync(
        ConversionMutationCommand command,
        ConversionMutationActor actor,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default);
}
