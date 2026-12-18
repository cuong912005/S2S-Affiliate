using System.Text;
using S2S.Contracts.Disputes;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Disputes;

public sealed partial class DisputeBusiness
{
    // Kiểm tra nội dung thực và giới hạn dung lượng trước khi lưu bằng chứng khiếu nại.
    public async Task<DisputeAttachmentView> UploadAsync(Guid id,string rowVersion,string visibility,string name,string contentType,Stream content,CancellationToken ct)
    {
        Permission("disputes.respond"); Visibility(visibility);
        if(contentType is not ("application/pdf" or "image/png" or "image/jpeg" or "text/plain")) throw new DomainException("unsupported_evidence_type","Chi nhan PDF, PNG, JPEG, TXT.");
        await using var buffer=new MemoryStream(); var chunk=new byte[81920]; int read;
        while((read=await content.ReadAsync(chunk,ct))>0)
        { if(buffer.Length+read>5242880) throw new DomainException("evidence_too_large","Tep toi da 5 MiB."); await buffer.WriteAsync(chunk.AsMemory(0,read),ct); }
        if(buffer.Length==0) throw new DomainException("evidence_empty","Tep rong.");
        var bytes=buffer.ToArray();
        var valid=contentType switch
        {
            "application/pdf" => bytes.AsSpan().StartsWith("%PDF-"u8),
            "image/png" => bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}),
            "image/jpeg" => bytes.Length>3 && bytes[0]==255 && bytes[1]==216 && bytes[2]==255,
            _ => !bytes.Contains((byte)0) && ValidUtf8(bytes)
        };
        if(!valid) throw new DomainException("invalid_evidence_content","Noi dung tep khong khop loai.");
        var fileName=Path.GetFileName(name).Replace('"','_').Replace('\r','_').Replace('\n','_');
        if(fileName.Length is <1 or >180) throw new DomainException("invalid_file_name","Ten tep khong hop le.");
        var attachmentId=Guid.NewGuid(); var key=$"disputes/{id:D}/{attachmentId:D}"; buffer.Position=0;
        await using var u=await units.BeginAsync(cancellationToken:ct);
        _=await LockedAsync(id,rowVersion,u.Transaction,ct);
        var c=(await repository.GetAsync(id,u.Transaction,ct:ct))!;
        if(!Active(c)) throw DomainException.Conflict("dispute_closed","Vu viec da dong.");
        try
        {
            await storage.UploadAsync(key,buffer,contentType,ct);
            await Db.ExecuteCommandAsync("insert into dispute_attachments(id,dispute_id,author_id,visibility,file_name,content_type,size,object_key) values(@attachmentId,@id,@actor,@visibility,@fileName,@contentType,@size,@key)",new{attachmentId,id,actor=Actor,visibility,fileName,contentType,size=buffer.Length,key},u.Transaction,ct);
            await TouchAsync(id,u.Transaction,ct); await u.CommitAsync(ct);
            return new(attachmentId,visibility,fileName,contentType,buffer.Length,DateTime.UtcNow);
        }
        catch { try { await storage.DeleteAsync(key,CancellationToken.None); } catch { /* Giữ lại lỗi ban đầu nếu việc dọn dữ liệu mồ côi cũng thất bại. */ } throw; }
    }
    private static bool ValidUtf8(byte[] bytes)
    { try { _=new UTF8Encoding(false,true).GetString(bytes); return true; } catch(DecoderFallbackException) { return false; } }
    // Chỉ Admin đọc được bằng chứng nội bộ, kể cả khi đối tác biết mã tệp.
    public async Task<(Stream Content,string Name,string ContentType)> DownloadAsync(Guid id,Guid attachmentId,CancellationToken ct)
    {
        Permission("disputes.read-own"); var c=await repository.GetAsync(id,ct:ct)??throw Missing(); Scope(c);
        var a=await Db.QuerySingleAsync<AttachmentRow>("select file_name,content_type,object_key from dispute_attachments where id=@attachmentId and dispute_id=@id and (@admin or visibility='Public')",new { attachmentId,id,admin=IsAdmin },cancellationToken:ct)??throw DomainException.NotFound("attachment_not_found","Khong tim thay tep.");
        return(await storage.OpenReadAsync(a.ObjectKey,ct),a.FileName,a.ContentType);
    }
    private sealed class AttachmentRow { public string FileName {get;set;}=""; public string ContentType {get;set;}=""; public string ObjectKey {get;set;}=""; }
}
