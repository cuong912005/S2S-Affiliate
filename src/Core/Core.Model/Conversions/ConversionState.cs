using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Model.Conversions;

public abstract class ConversionState
{
    private static readonly IReadOnlyDictionary<ConversionStatus, ConversionState> States =
        new Dictionary<ConversionStatus, ConversionState>
        {
            [ConversionStatus.Pending] = new PendingState(),
            [ConversionStatus.Approved] = new ApprovedState(),
            [ConversionStatus.Rejected] = new TerminalState(ConversionStatus.Rejected),
            [ConversionStatus.Fraud] = new TerminalState(ConversionStatus.Fraud),
            [ConversionStatus.Paid] = new TerminalState(ConversionStatus.Paid),
            [ConversionStatus.Cancelled] = new TerminalState(ConversionStatus.Cancelled),
            [ConversionStatus.Refunded] = new TerminalState(ConversionStatus.Refunded),
            [ConversionStatus.PartiallyRefunded] = new PartiallyRefundedState()
        };

    protected ConversionState(ConversionStatus status) => Status = status;

    public ConversionStatus Status { get; }

    protected abstract IReadOnlySet<ConversionStatus> AllowedTransitions { get; }

    public static ConversionState For(ConversionStatus status) =>
        States.TryGetValue(status, out var state)
            ? state
            : throw new DomainException("unsupported_conversion_status", "Trang thai conversion khong duoc ho tro.");

    // Tập trung chuyển trạng thái để API, đối soát và quyết định Fraud không bỏ qua cùng quy tắc.
    public void TransitionTo(ConversionStatus targetStatus)
    {
        if (!AllowedTransitions.Contains(targetStatus))
        {
            throw DomainException.Conflict(
                "invalid_conversion_transition",
                $"Khong the chuyen conversion tu {Status} sang {targetStatus}.");
        }
    }

    public virtual void EnsureCanRefund() =>
        throw DomainException.Conflict("conversion_not_refundable", "Chi conversion da duyet moi co the hoan tien.");

    public virtual void EnsureAmountsCanBeAdjusted() =>
        throw DomainException.Conflict("conversion_not_adjustable", "Trang thai conversion hien tai khong cho phep dieu chinh so tien.");

    private sealed class PendingState() : ConversionState(ConversionStatus.Pending)
    {
        protected override IReadOnlySet<ConversionStatus> AllowedTransitions { get; } =
            new HashSet<ConversionStatus>
            {
                ConversionStatus.Approved,
                ConversionStatus.Rejected,
                ConversionStatus.Fraud,
                ConversionStatus.Cancelled
            };

        public override void EnsureAmountsCanBeAdjusted() { }
    }

    private sealed class ApprovedState() : ConversionState(ConversionStatus.Approved)
    {
        protected override IReadOnlySet<ConversionStatus> AllowedTransitions { get; } =
            new HashSet<ConversionStatus>
            {
                ConversionStatus.Fraud,
                ConversionStatus.Cancelled,
                ConversionStatus.Refunded,
                ConversionStatus.PartiallyRefunded
            };

        public override void EnsureCanRefund() { }
        public override void EnsureAmountsCanBeAdjusted() { }
    }

    private sealed class PartiallyRefundedState() : ConversionState(ConversionStatus.PartiallyRefunded)
    {
        protected override IReadOnlySet<ConversionStatus> AllowedTransitions { get; } =
            new HashSet<ConversionStatus>
            {
                ConversionStatus.Fraud,
                ConversionStatus.Cancelled,
                ConversionStatus.Refunded,
                ConversionStatus.PartiallyRefunded
            };

        public override void EnsureCanRefund() { }
        public override void EnsureAmountsCanBeAdjusted() { }
    }

    private sealed class TerminalState(ConversionStatus status) : ConversionState(status)
    {
        protected override IReadOnlySet<ConversionStatus> AllowedTransitions { get; } = new HashSet<ConversionStatus>();
    }
}
