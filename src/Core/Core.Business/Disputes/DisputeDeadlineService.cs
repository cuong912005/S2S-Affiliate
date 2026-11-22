using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using S2S.Contracts.Notifications;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.Model.Disputes;
using S2S.Core.Model.Messaging;
using S2S.Infrastructure.Database;

namespace S2S.Core.Business.Disputes;

public sealed class DisputeDeadlineProcessor(IDbExecutor db,IUnitOfWorkFactory units,IOutboxMessageRepository outbox)
{
    // Bỏ qua các dòng đang bị worker khác khóa để tránh nâng cấp cùng vụ việc hai lần.
    public async Task<int> ProcessAsync(CancellationToken ct)
    {
        await using var u=await units.BeginAsync(cancellationToken:ct); var tx=u.Transaction;
        var cases=await db.QueryAsync<DisputeEntity>("select * from disputes where status='AwaitingAdvertiser' and response_due_at<now() order by response_due_at limit 100 for update skip locked",transaction:tx,cancellationToken:ct);
        foreach(var c in cases)
        {
            await db.ExecuteCommandAsync("update disputes set status='Escalated',updated_at=clock_timestamp(),row_version=decode(md5(random()::text),'hex') where id=@id; insert into dispute_transitions(id,dispute_id,from_status,to_status,action) values(@tid,@id,@status,'Escalated','deadline') on conflict do nothing",new { c.Id,tid=Guid.NewGuid(),c.Status },tx,ct);
            var now=DateTime.UtcNow; var eventId=Guid.NewGuid();
            var n=new NotificationRequestedV1(eventId,$"dispute:{c.Id}:deadline","dispute.changed","dispute","warning",[c.PublisherId,c.AdvertiserId],"dispute.changed",new Dictionary<string,string?>{["disputeId"]=c.Id.ToString(),["status"]="Escalated",["action"]="deadline"},$"/disputes?disputeId={c.Id}","dispute",c.Id,now,$"dispute-deadline:{c.Id}");
            await outbox.AddAsync(new OutboxMessageEntity { Id=eventId,Topic="notification.requested",MessageKey=c.Id.ToString(),PayloadJson=JsonSerializer.Serialize(n,new JsonSerializerOptions(JsonSerializerDefaults.Web)),OccurredAt=now,CreatedAt=now },tx,ct);
        }
        await u.CommitAsync(ct); return cases.Count;
    }
}

public sealed class DisputeDeadlineService(IServiceScopeFactory scopes,ILogger<DisputeDeadlineService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(1));
        do { try { await using var scope=scopes.CreateAsyncScope(); await scope.ServiceProvider.GetRequiredService<DisputeDeadlineProcessor>().ProcessAsync(stoppingToken); }
             catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
             catch(Exception e) { logger.LogError(e,"Dispute deadline processing failed"); } }
        while(await timer.WaitForNextTickAsync(stoppingToken));
    }
}
