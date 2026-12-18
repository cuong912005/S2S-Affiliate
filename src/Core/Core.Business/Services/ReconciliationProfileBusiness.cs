using System.Globalization;
using System.Text.Json;
using S2S.Contracts.Reconciliations;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Services;

public sealed class ReconciliationProfileBusiness(
    IReconciliationProfileRepository repository,
    IAuditLogRepository auditRepository,
    IUnitOfWorkFactory unitOfWorkFactory,
    IUserContext userContext) : IReconciliationProfileBusiness
{
    // Liệt kê cấu hình ánh xạ trong phạm vi được cấp.
    public async Task<IReadOnlyList<ReconciliationProfileView>> GetAsync(CancellationToken cancellationToken = default)
    {
        var advertiserId = userContext.Role == nameof(SystemRole.Advertiser) ? userContext.UserId : null;
        var rows = await repository.GetActiveListAsync(advertiserId, cancellationToken);
        return rows.Select(ToView).ToArray();
    }

    // Chuẩn hóa ánh xạ cột trước khi tạo cấu hình đối soát.
    public async Task<Guid> CreateAsync(UpsertReconciliationProfileRequest request, CancellationToken cancellationToken = default)
    {
        var advertiserId = ResolveAdvertiser(request.AdvertiserId);
        Validate(request);
        var entity = Map(new ReconciliationProfileEntity { Id = Guid.NewGuid(), AdvertiserId = advertiserId, Version = 1, CreatedAt = DateTime.UtcNow, CreatedBy = userContext.UserId }, request);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        var id = await repository.InsertProfileAsync(entity, uow.Transaction, cancellationToken);
        await WriteAuditAsync("create-reconciliation-profile", id, null, ToView(entity), uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return id;
    }

    // Kiểm tra phiên bản cấu hình ánh xạ trước khi lưu thay đổi.
    public async Task UpdateAsync(Guid id, UpsertReconciliationProfileRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await repository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("profile_not_found", "Khong tim thay mau import.");
        if (userContext.Role == nameof(SystemRole.Advertiser) && entity.AdvertiserId != userContext.UserId) throw DomainException.NotFound("profile_not_found", "Khong tim thay mau import.");
        ConcurrencyGuard.EnsureCurrent(entity, request.RowVersion);
        Validate(request);
        var before = ToView(entity);
        Map(entity, request); entity.Version++; entity.UpdatedBy = userContext.UserId;
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        await repository.UpdateProfileAsync(entity, uow.Transaction, cancellationToken);
        await WriteAuditAsync("update-reconciliation-profile", id, before, ToView(entity), uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    // Advertiser dùng danh tính phiên; chỉ Admin được chọn phạm vi đối tác khác.
    private Guid ResolveAdvertiser(Guid? requested)
    {
        if (userContext.Role == nameof(SystemRole.Advertiser)) return userContext.UserId ?? throw new DomainException("unauthorized", "Khong xac dinh duoc advertiser.");
        return requested ?? throw new DomainException("advertiser_required", "Can chon advertiser.");
    }

    private static void Validate(UpsertReconciliationProfileRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 200) throw new DomainException("invalid_profile_name", "Ten mau import khong hop le.");
        if (request.HeaderRow < 1 || request.AmountTolerance < 0) throw new DomainException("invalid_profile", "Cau hinh mau import khong hop le.");
        try { _ = CultureInfo.GetCultureInfo(request.Culture); } catch (CultureNotFoundException) { throw new DomainException("invalid_culture", "Culture khong hop le."); }
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(request.Timezone); } catch { throw new DomainException("invalid_timezone", "Timezone khong hop le."); }
        foreach (var required in new[] { "order_id", "status", "order_amount", "currency", "converted_at" }) if (!request.ColumnMapping.ContainsKey(required)) throw new DomainException("invalid_mapping", $"Thieu mapping {required}.");
        if (request.ColumnMapping.Values.Any(string.IsNullOrWhiteSpace) || request.ColumnMapping.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != request.ColumnMapping.Count)
            throw new DomainException("invalid_mapping", "Ten cot mapping phai day du va khong trung nhau.");
        if (request.StatusMapping.Values.Any(value => !Enum.TryParse<ConversionStatus>(value, true, out _)))
            throw new DomainException("invalid_status_mapping", "Status mapping chua gia tri khong hop le.");
    }

    private static ReconciliationProfileEntity Map(ReconciliationProfileEntity entity, UpsertReconciliationProfileRequest request)
    {
        entity.Name = request.Name.Trim(); entity.MappingJson = JsonSerializer.Serialize(request.ColumnMapping); entity.StatusMappingJson = JsonSerializer.Serialize(request.StatusMapping);
        entity.Timezone = request.Timezone; entity.Culture = request.Culture; entity.AmountTolerance = request.AmountTolerance; entity.HeaderRow = request.HeaderRow; entity.SheetName = request.SheetName; entity.IsActive = request.IsActive;
        return entity;
    }

    private Task WriteAuditAsync(string action, Guid id, object? before, object? after, System.Data.IDbTransaction transaction, CancellationToken cancellationToken)
        => auditRepository.InsertAsync(new AuditLogEntity
        {
            Id = Guid.NewGuid(), ActorId = userContext.UserId, ActorRole = userContext.Role,
            Action = action, ObjectType = nameof(ReconciliationProfileEntity), ObjectId = id.ToString(),
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = after is null ? null : JsonSerializer.Serialize(after),
            IpAddress = userContext.IpAddress, UserAgent = userContext.UserAgent,
            CorrelationId = userContext.CorrelationId, CreatedAt = DateTime.UtcNow, CreatedBy = userContext.UserId
        }, transaction, cancellationToken);

    private static ReconciliationProfileView ToView(ReconciliationProfileEntity x) => new(x.Id, x.AdvertiserId, x.Name, JsonSerializer.Deserialize<Dictionary<string,string>>(x.MappingJson) ?? [], JsonSerializer.Deserialize<Dictionary<string,string>>(x.StatusMappingJson) ?? [], x.Timezone, x.Culture, x.AmountTolerance, x.HeaderRow, x.SheetName, x.Version, x.IsActive) { RowVersion = ConcurrencyGuard.Encode(x.RowVersion) };
}
