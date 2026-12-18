using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using S2S.Contracts.Disputes;
using S2S.Contracts.Notifications;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Conversions;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.DataAccess.Repositories.Disputes;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Disputes;
using S2S.Core.Model.Messaging;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.ObjectStorage;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Disputes;

public sealed partial class DisputeBusiness(DisputeRepository repository, IConversionRepository conversions,
    IUnitOfWorkFactory units, IUserContext user, IConversionMutationExecutor executor,
    IAuditLogRepository audit, IOutboxMessageRepository outbox, IObjectStorage storage, IOptions<DisputeOptions> options)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private IDbExecutor Db => repository.Database;
    private Guid Actor => user.UserId is { } id && id != Guid.Empty ? id : throw new DomainException("unauthorized", "Can dang nhap.",401);
    private bool IsAdmin => user.Role == "Admin";
    private static bool Active(DisputeEntity c) => c.Status is "Open" or "AwaitingAdvertiser" or "Escalated";
    private static DomainException Missing() => DomainException.NotFound("dispute_not_found", "Khong tim thay vu viec.");
    private void Permission(string p) { _ = Actor; if (!user.Permissions.Contains(p)) throw new DomainException("forbidden","Khong co quyen.",403); }
    private void Scope(DisputeEntity c)
    {
        if (!(IsAdmin || user.Role == "Publisher" && c.PublisherId == Actor || user.Role == "Advertiser" && c.AdvertiserId == Actor)) throw Missing();
    }
    private static void Text(string? value, int max, string code)
    { if (string.IsNullOrWhiteSpace(value) || value.Length > max) throw new DomainException(code,"Noi dung khong hop le."); }
    // Lấy danh sách khiếu nại theo vai trò và bộ lọc.
    public async Task<IReadOnlyList<DisputeView>> SearchAsync(DisputeSearchRequest request, CancellationToken ct)
    {
        Permission("disputes.read-own");
        if (request.PageIndex < 1 || request.PageIndex > 100000 || request.PageSize is < 1 or > 100 || request.Status is not (null or "Open" or "AwaitingAdvertiser" or "Escalated" or "Resolved" or "Withdrawn"))
            throw new DomainException("invalid_dispute_query","Bo loc khong hop le.");
        return (await repository.SearchAsync(Actor,user.Role,request,ct)).Select(View).ToArray();
    }
    // Lấy chi tiết, tin nhắn và lịch sử của vụ việc.
    public async Task<DisputeDetail> GetAsync(Guid id,CancellationToken ct)
    {
        Permission("disputes.read-own");
        var c = await repository.GetAsync(id,ct:ct) ?? throw Missing(); Scope(c);
        return new(View(c),await repository.MessagesAsync(id,IsAdmin,ct),await repository.AttachmentsAsync(id,IsAdmin,ct),await repository.TransitionsAsync(id,ct));
    }
    // Khóa theo đối tượng khiếu nại để yêu cầu đồng thời không tạo nhiều vụ việc đang mở.
    public Task<DisputeView> CreateAsync(CreateDisputeRequest request,CancellationToken ct)
    {
        Permission("disputes.create");
        if (user.Role != "Publisher") throw new DomainException("forbidden","Chi Publisher duoc tao khieu nai.",403);
        Text(request.Reason,80,"invalid_dispute_reason"); Text(request.Message,4000,"invalid_dispute_message");
        return CommandAsync(request.IdempotencyKey,new { action="create",request },async tx =>
        {
            var now = DateTime.UtcNow;
            var campaignId=request.CampaignId; var held=false; string? reference=request.OrderReference?.Trim();
            if (request.ConversionId is { } cid)
            {
                var c=(await conversions.GetForUpdateAsync([cid],tx,ct)).SingleOrDefault();
                if (c is null || c.PublisherId != Actor || c.CampaignId!=campaignId) throw DomainException.NotFound("conversion_not_found","Khong tim thay don.");
                if (now > (c.ReviewedAt ?? c.ConvertedAt).AddDays(Math.Clamp(options.Value.FilingDays,1,365))) throw DomainException.Conflict("dispute_filing_expired","Da het han gui khieu nai.");
                reference=c.OrderId; held=c.Status != ConversionStatus.Paid && !await conversions.IsInvoicedAsync(cid,tx,ct);
            }
            else Text(reference,120,"order_reference_required");
            var advertiser = await Db.QuerySingleAsync<Guid?>("select advertiser_id from campaigns where id=@campaignId and not is_deleted",new { campaignId },tx,ct)
                ?? throw DomainException.NotFound("campaign_not_found","Khong tim thay campaign.");
            if (request.ConversionId is null && !await Db.QuerySingleAsync<bool>("select exists(select 1 from tracking_links where campaign_id=@campaignId and publisher_id=@actor and not is_deleted)",new { campaignId,actor=Actor },tx,ct))
                throw DomainException.NotFound("campaign_not_found","Khong tim thay campaign.");
            var subject=request.ConversionId?.ToString("D") ?? campaignId.ToString("D")+":"+reference!.ToLowerInvariant();
            await Db.ExecuteCommandAsync("select pg_advisory_xact_lock(hashtextextended(@key,0))",new { key=$"dispute-subject:{Actor}:{subject}:{request.Reason.Trim()}" },tx,ct);
            if (await Db.QuerySingleAsync<bool>("select exists(select 1 from disputes where publisher_id=@actor and subject_key=@subject and reason=@reason and status in ('Open','AwaitingAdvertiser','Escalated'))",new { actor=Actor,subject,reason=request.Reason.Trim() },tx,ct))
                throw DomainException.Conflict("dispute_already_open","Da co vu viec dang mo cho ly do nay.");
            var id=Guid.NewGuid();
            await Db.ExecuteCommandAsync("""
                insert into disputes(id,campaign_id,publisher_id,advertiser_id,conversion_id,kind,order_reference,reason,subject_key,status,hold_active,response_due_at,deadline_timezone)
                values(@id,@campaignId,@actor,@advertiser,@conversionId,@kind,@reference,@reason,@subject,'AwaitingAdvertiser',@held,@due,@zone)
                """,new { id,campaignId,actor=Actor,advertiser,request.ConversionId,kind=request.ConversionId.HasValue?"Conversion":"MissingOrder",reference,reason=request.Reason.Trim(),subject,held,due=Deadline(now),zone=options.Value.Timezone },tx,ct);
            await MessageAsync(id,request.Message,"Public",tx,ct);
            var created=(await repository.GetAsync(id,tx,ct:ct))!;
            await TransitionAsync(created,null,"created",tx,ct);
            return View(created);
        },ct);
    }
    // Kiểm tra trạng thái và quyền hiển thị trước khi lưu tin nhắn.
    public Task<DisputeView> AddMessageAsync(Guid id,DisputeMessageRequest request,CancellationToken ct)
    {
        Permission("disputes.respond"); Text(request.Body,4000,"invalid_dispute_message"); Visibility(request.Visibility);
        return CommandAsync(request.IdempotencyKey,new { action="message",id,request },async tx =>
        {
            var c=await LockedAsync(id,request.RowVersion,tx,ct);
            if (!Active(c)) throw DomainException.Conflict("dispute_closed","Vu viec da dong.");
            await MessageAsync(id,request.Body,request.Visibility,tx,ct);
            if(request.Visibility=="Public" && c.Status!="Escalated")
            {
                var next=user.Role=="Advertiser"?"Open":user.Role=="Publisher"?"AwaitingAdvertiser":c.Status;
                await Db.ExecuteCommandAsync("update disputes set status=@next,response_due_at=case when @next='AwaitingAdvertiser' then @due else response_due_at end where id=@id",new { id,next,due=Deadline(DateTime.UtcNow) },tx,ct);
            }
            await TouchAsync(id,tx,ct);
            if(request.Visibility=="Public") await NotifyAsync(c,"message",tx,ct);
            return View((await repository.GetAsync(id,tx,ct:ct))!);
        },ct);
    }
    // Quyết định khiếu nại và tác động lên đơn phải thành công trong cùng giao dịch.
    public Task<DisputeView> ActAsync(Guid id,string action,DisputeActionRequest request,CancellationToken ct)
    {
        Permission(action is "assign" ? "disputes.assign" : action is "resolve" ? "disputes.resolve" : "disputes.respond");
        if(action is "assign" or "resolve" && !IsAdmin) throw new DomainException("forbidden","Can quyen Admin.",403);
        return CommandAsync(request.IdempotencyKey,new { action,id,request },async tx =>
        {
            var c=await LockedAsync(id,request.RowVersion,tx,ct);
            if (!Active(c)) throw DomainException.Conflict("dispute_closed","Vu viec da dong.");
            var previous=c.Status;
            switch(action)
            {
                case "withdraw":
                    if(user.Role!="Publisher" || c.PublisherId!=Actor) throw new DomainException("forbidden","Chi chu case duoc rut.",403);
                    c.Status="Withdrawn"; c.HoldActive=false; break;
                case "escalate": c.Status="Escalated"; break;
                case "assign":
                    if(request.AssigneeId is not { } assigned || !await Db.QuerySingleAsync<bool>("select exists(select 1 from users where id=@assigned and role=1 and not is_deleted)",new { assigned },tx,ct))
                        throw new DomainException("invalid_assignee","Nguoi xu ly phai la Admin.");
                    c.AssigneeId=assigned; break;
                case "resolve":
                    if(request.Resolution is not ("Uphold" or "Reopen" or "ManualAction")) throw new DomainException("invalid_resolution","Ket luan khong hop le.");
                    Text(request.Message,4000,"resolution_message_required");
                    c.DecisionId=Guid.NewGuid(); c.Resolution=request.Resolution; c.Status="Resolved"; c.HoldActive=false;
                    c.ResolutionApplicationStatus="NoChange";
                    if(request.Resolution=="ManualAction" || request.Resolution=="Reopen" && c.ConversionId is null) c.ResolutionApplicationStatus="PendingManualAction";
                    else if(request.Resolution=="Reopen" && c.ConversionId is { } conversionId)
                    {
                        var conversion=(await conversions.GetForUpdateAsync([conversionId],tx,ct)).Single();
                        if(conversion.Status==ConversionStatus.Paid || await conversions.IsInvoicedAsync(conversionId,tx,ct)) c.ResolutionApplicationStatus="PendingManualAction";
                        else
                        {
                            Permission("conversions.reopen");
                            await executor.ExecuteAsync(new(conversionId,ConversionMutationAction.Reopen,request.ExpectedConversionVersion!,request.Message,DecisionId:c.DecisionId),ConversionMutationActor.From(user),tx,ct);
                            await Db.ExecuteCommandAsync("insert into conversion_decision_applications(decision_id,conversion_id,source) values(@decision,@conversionId,'Dispute')",new { decision=c.DecisionId,conversionId },tx,ct);
                            c.ResolutionApplicationStatus="Applied";
                        }
                    }
                    break;
                default: throw new DomainException("invalid_dispute_action","Thao tac khong hop le.");
            }
            if(!string.IsNullOrWhiteSpace(request.Message)) await MessageAsync(id,request.Message!,"Public",tx,ct);
            await Db.ExecuteCommandAsync("""
                update disputes set status=@Status,assignee_id=@AssigneeId,hold_active=@HoldActive,resolution=@Resolution,
                    resolution_application_status=@ResolutionApplicationStatus,decision_id=@DecisionId,updated_at=clock_timestamp(),row_version=decode(md5(random()::text),'hex') where id=@Id
                """,c,tx,ct);
            await TransitionAsync(c,previous,action,tx,ct);
            return View((await repository.GetAsync(id,tx,ct:ct))!);
        },ct);
    }
    private async Task<DisputeEntity> LockedAsync(Guid id,string version,IDbTransaction tx,CancellationToken ct)
    {
        var c=await repository.GetAsync(id,tx,true,ct) ?? throw Missing(); Scope(c);
        ConcurrencyGuard.EnsureCurrent(version,ConcurrencyGuard.Encode(c.RowVersion),"Dispute",id); return c;
    }
    // Gắn khóa chống lặp với nội dung yêu cầu để retry không thực hiện quyết định lần nữa.
    private async Task<DisputeView> CommandAsync(string key,object request,Func<IDbTransaction,Task<DisputeView>> action,CancellationToken ct)
    {
        Text(key,100,"idempotency_key_required");
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request,Json))));
        await using var u=await units.BeginAsync(cancellationToken:ct); var tx=u.Transaction;
        await Db.ExecuteCommandAsync("select pg_advisory_xact_lock(hashtextextended(@lock,0))",new { @lock=$"dispute-command:{Actor}:{key}" },tx,ct);
        var prior=await Db.QuerySingleAsync<CommandRow>("select request_hash,result_json::text from dispute_commands where actor_id=@actor and idempotency_key=@key",new { actor=Actor,key },tx,ct);
        if(prior is not null)
        {
            if(prior.RequestHash!=hash) throw DomainException.Conflict("idempotency_conflict","Khoa retry da dung cho noi dung khac.");
            return JsonSerializer.Deserialize<DisputeView>(prior.ResultJson,Json)!;
        }
        var result=await action(tx);
        await Db.ExecuteCommandAsync("insert into dispute_commands(actor_id,idempotency_key,request_hash,result_json) values(@actor,@key,@hash,cast(@json as jsonb))",new { actor=Actor,key,hash,json=JsonSerializer.Serialize(result,Json) },tx,ct);
        await u.CommitAsync(ct); return result;
    }
    private sealed class CommandRow { public string RequestHash {get;set;}=""; public string ResultJson {get;set;}=""; }
    private void Visibility(string value)
    { if(value is not ("Public" or "Internal")) throw new DomainException("invalid_visibility","Pham vi khong hop le."); if(value=="Internal" && !IsAdmin) throw new DomainException("forbidden","Ghi chu noi bo chi danh cho Admin.",403); }
    private Task MessageAsync(Guid id,string body,string visibility,IDbTransaction tx,CancellationToken ct) =>
        Db.ExecuteCommandAsync("insert into dispute_messages(id,dispute_id,author_id,visibility,body) values(@mid,@id,@actor,@visibility,@body)",new { mid=Guid.NewGuid(),id,actor=Actor,visibility,body=body.Trim() },tx,ct);
    private Task TouchAsync(Guid id,IDbTransaction tx,CancellationToken ct) => Db.ExecuteCommandAsync("update disputes set updated_at=clock_timestamp(),row_version=decode(md5(random()::text),'hex') where id=@id",new { id },tx,ct);
    private async Task TransitionAsync(DisputeEntity c,string? previous,string action,IDbTransaction tx,CancellationToken ct)
    {
        await Db.ExecuteCommandAsync("insert into dispute_transitions(id,dispute_id,actor_id,from_status,to_status,action) values(@id,@cid,@actor,@previous,@status,@action) on conflict do nothing",new { id=Guid.NewGuid(),cid=c.Id,actor=Actor,previous,status=c.Status,action },tx,ct);
        await audit.InsertAsync(new AuditLogEntity { Id=Guid.NewGuid(),ActorId=Actor,ActorRole=user.Role,Action="dispute."+action,ObjectType="Dispute",ObjectId=c.Id.ToString(),BeforeJson=previous is null?null:JsonSerializer.Serialize(new{Status=previous}),AfterJson=JsonSerializer.Serialize(new { c.Status,c.ResolutionApplicationStatus,c.HoldActive }),CorrelationId=user.CorrelationId,CreatedAt=DateTime.UtcNow,CreatedBy=Actor },tx,ct);
        await NotifyAsync(c,action,tx,ct);
    }
    private Task NotifyAsync(DisputeEntity c,string action,IDbTransaction tx,CancellationToken ct)
    {
        var now=DateTime.UtcNow; var id=Guid.NewGuid();
        var n=new NotificationRequestedV1(id,$"dispute:{c.Id}:{action}:{id}","dispute.changed","dispute","info",[c.PublisherId,c.AdvertiserId],"dispute.changed",new Dictionary<string,string?>{["disputeId"]=c.Id.ToString(),["status"]=c.Status,["action"]=action},$"/disputes?disputeId={c.Id}","dispute",c.Id,now,user.CorrelationId);
        return outbox.AddAsync(new OutboxMessageEntity { Id=id,Topic="notification.requested",MessageKey=c.Id.ToString(),PayloadJson=JsonSerializer.Serialize(n,Json),OccurredAt=now,CreatedAt=now,CreatedBy=Actor },tx,ct);
    }
    private DateTime Deadline(DateTime utc) => BusinessDeadline(utc,Math.Clamp(options.Value.ResponseBusinessDays,1,30),options.Value.Timezone,options.Value.Holidays);
    // Tính hạn theo ngày làm việc tại múi giờ nghiệp vụ, bỏ qua cuối tuần và ngày nghỉ.
    public static DateTime BusinessDeadline(DateTime utc,int days,string timezone="Asia/Ho_Chi_Minh",IReadOnlyCollection<string>? holidays=null)
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById(timezone); var local=TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc,DateTimeKind.Utc),zone);
        while(days>0) { local=local.AddDays(1); if(local.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !(holidays?.Contains(local.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture))??false)) days--; }
        return TimeZoneInfo.ConvertTimeToUtc(local,zone);
    }
    public static DisputeView View(DisputeEntity c) => new(c.Id,c.CampaignId,c.PublisherId,c.AdvertiserId,c.ConversionId,c.Kind,c.OrderReference,c.Reason,c.Status,c.AssigneeId,c.HoldActive,c.ResponseDueAt,c.DeadlineTimezone,c.Resolution,c.ResolutionApplicationStatus,c.CreatedAt,c.UpdatedAt,ConcurrencyGuard.Encode(c.RowVersion));
}

public static class DisputeServices
{
    public static IServiceCollection AddDisputeBusiness(this IServiceCollection services)
    {
        services.AddOptions<DisputeOptions>().BindConfiguration("Disputes");
        return services.AddScoped<DisputeRepository>().AddScoped<DisputeBusiness>().AddScoped<DisputeDeadlineProcessor>().AddScoped<FraudReviewCommandHandler>()
            .AddScoped<S2S.Infrastructure.Kafka.IEventHandler<S2S.Contracts.Events.FraudReviewResolvedV1>>(p=>p.GetRequiredService<FraudReviewCommandHandler>());
    }
}
