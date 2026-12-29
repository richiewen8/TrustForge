using Microsoft.Extensions.Options;
using TrustForge.Core.CertificateJobs;
using TrustForge.Core.ManagedServices;
using TrustForge.Persistence;

namespace TrustForge.Api;

internal sealed record LifecycleCommand(string Action,Guid? Id,string Confirm,string? Address=null,
    DateTimeOffset? UpdatedAt=null,string? Expected=null);
internal sealed class LifecycleConflict(string reason):Exception(reason);
internal sealed class ServiceLifecycleManager(LifecycleStore store,TechnitiumDnsChallengeProvider dns,
    IOptions<TechnitiumDnsOptions> options, ILinuxCertificateDeployer ssh,ILogger<ServiceLifecycleManager> log)
{
    static readonly string[] Core=["api","id","portal","ca","dns"];
    string[] Zones=>options.Value.AllowedZones;
    static string Canon(string name)=>name.TrimEnd('.').ToLowerInvariant();
    string? Zone(string name)=>Zones.Where(z=>name.EndsWith("."+z,StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(z=>z.Length).FirstOrDefault();
    bool CoreName(string name)=>Core.Any(k=>Canon(name)==k+"."+Zones.FirstOrDefault()?.ToLowerInvariant());
    static void Require(bool ok,string message){if(!ok)throw new LifecycleConflict(message);}

    async Task<List<ZoneEntry>> Read(string zone,CancellationToken ct)
    {
        if(await dns.ConsoleRecordsAsync(zone,null,ct) is IValueHttpResult { Value: List<ZoneEntry> entries })return entries;
        throw new LifecycleConflict("无法读取授权 DNS 区域");
    }
    static ZoneEntry[] Addresses(IEnumerable<ZoneEntry> records,string name)=>records
        .Where(r=>Canon(r.Name)==name && r.Type is "A" or "AAAA" or "CNAME").ToArray();

    internal static string Inspect(ServiceSnapshot row,ServiceSnapshot[] all,ZoneEntry[] entries)
    {
        var s=row.Service;
        if(row.Shared || s.Sans.Count!=1 || all.Any(x=>x.Archive?.Retired!=true && x.Service.Id!=s.Id &&
            x.Service.Sans.Any(n=>Canon(n)==Canon(s.Sans[0]))))return "shared";
        if(!ServerEnrollment.PrivateIp(s.Host) || s.Sans[0].StartsWith("*."))return "manual";
        if(entries.Length==0)return "missing";
        if(entries.Length!=1 || entries[0].Locked || entries[0].Type!="A")return "complex";
        return entries[0].Value==s.Host?"ok":"mismatch";
    }

    internal async Task<IResult> Scan(CancellationToken ct)
    {
        var all=await store.Scan(ct);
        var records=new Dictionary<string,List<ZoneEntry>>();
        var rows=new List<object>();
        foreach(var row in all){
            var s=row.Service;
            string name=Canon(s.Sans.FirstOrDefault()??"");
            string? zone=Zone(name);
            var core=s.Sans.Any(CoreName) || s.Host is "127.0.0.1" or "::1";
            if(zone!=null && !records.ContainsKey(zone))records[zone]=await Read(zone,ct);
            var entries=zone==null?[]:Addresses(records[zone],name);
            string status=core?"core":zone==null?"manual":Inspect(row,all,entries);
            rows.Add(new {s.Id,status,row.Busy,row.Shared,row.NeedsRevocation,
                value=entries.Length==1?entries[0].Value:null,zone});
        }
        var primary=Zones.FirstOrDefault();
        var platform=new List<object>();
        if(primary!=null){
            if(!records.ContainsKey(primary))records[primary]=await Read(primary,ct);
            foreach(var key in Core){
                var name=key+"."+primary;
                platform.Add(new {name,addresses=Addresses(records[primary],Canon(name)).Select(r=>r.Value)});
            }
        }
        return Results.Ok(new {rows,platform,events=await store.Events(ct)});
    }

    // Keep inverse operations in reverse order. Never overwrite another writer's changes.
    readonly Stack<ConsoleRecord> undo=new();
    async Task Write(ConsoleRecord change,CancellationToken ct,bool platform=false)
    {
        if(await dns.ConsoleRecordsAsync(change.Zone,change,ct,platform) is not IStatusCodeHttpResult {StatusCode:204})
            throw new LifecycleConflict("DNS 拒绝变更，请刷新核对区域权限及记录");
        undo.Push(change.Action switch {
            "add"=>change with {Action="delete"},
            "delete"=>change with {Action="add"},
            _=>change with {Previous=change.Value,Value=change.Previous!}
        });
        var rows=Addresses(await Read(change.Zone,ct),change.Name);
        Require(change.Action=="delete"?rows.Length==0:rows.Length==1 && rows[0].Value==change.Value,"DNS 回读不一致，请复核");
    }

    async Task<ServiceUpdate> Business(LifecycleCommand cmd,ServiceSnapshot[] all,CancellationToken ct)
    {
        var row=all.SingleOrDefault(x=>x.Service.Id==cmd.Id)??throw new LifecycleConflict("未找到服务");
        var s=row.Service;
        Require(cmd.UpdatedAt==s.UpdatedAt && cmd.Confirm==s.Name,"服务已变更或确认名称不匹配");
        Require(!row.Busy,"已有未完成的证书任务，请稍后再试");
        Require(s.Sans.Count==1 && !s.Sans.Any(CoreName) && ServerEnrollment.PrivateIp(s.Host),"核心服务、多域名或非内网 IPv4 目标不能自动处理");
        var name=Canon(s.Sans[0]);
        var zone=Zone(name)??throw new LifecycleConflict("域名不属于已授权区域");
        var entries=Addresses(await Read(zone,ct),name);
        var status=Inspect(row,all,entries);
        Require(!ServerEnrollment.LocalAddresses().Contains(s.Host),"平台本机地址需人工核对");
        Require(status is "ok" or "missing" or "mismatch","共享域名、共享证书、多记录或受保护目标需人工核对");
        Require(row.Archive?.Retired!=true,"已永久退役");
        Require((cmd.Action is "restore" or "retire")==(row.Archive!=null),"归档状态已变化");
        var current=entries.FirstOrDefault();
        Require(current?.Value==cmd.Expected,"DNS 已变化，请重新扫描");
        int ttl=current==null?row.Archive?.Ttl??300:checked((int)current.Ttl);
        string address=s.Host;
        switch(cmd.Action){
            case "retire":
                Require(!row.NeedsRevocation && status=="missing","请先处理 DNS 并在证书管理单独确认吊销有效证书");
                break;
            case "archive": break;
            case "detach":
                Require(status=="ok","只能联动删除与登记地址完全匹配的唯一 A 记录");
                await Write(new(zone,name,"A",address,ttl,"delete",null),ct);
                break;
            case "restore":
            case "repair":
            case "realign":
            case "move":
                if(cmd.Action=="repair")Require(status=="missing","仅自动修复缺失的单条 A 记录");
                if(cmd.Action=="move"){
                    Require(ServerEnrollment.PrivateIp(cmd.Address) && cmd.Address!=s.Host &&
                        !ServerEnrollment.LocalAddresses().Contains(cmd.Address),"请输入新的业务服务器私网 IPv4");
                    address=cmd.Address!;
                    Require(status!="mismatch" || current?.Value==address,"已有不同解析，拒绝覆盖");
                }else if(cmd.Action=="realign")Require(status=="mismatch","解析已变化，请重新核对");
                else Require(status!="mismatch","DNS 已指向其他地址，请先核对");
                try{await ssh.ConnectAndValidateAsync(s with {Host=address},ct);}
                catch(Exception e) when(e is not OperationCanceledException){
                    throw new LifecycleConflict("SSH、主机指纹或部署助手验证失败，未改动 DNS 和服务");
                }
                if(current?.Value!=address)
                    await Write(new(zone,name,"A",address,ttl,current==null?"add":"update",current?.Value),ct);
                break;
            default: throw new LifecycleConflict("未知操作");
        }
        return new(address,ttl,$"{name} · SSH {s.Host} → {address} · DNS {current?.Value??"—"}");
    }

    async Task<ServiceUpdate> Primary(LifecycleCommand cmd,CancellationToken ct)
    {
        var zone=Zones.FirstOrDefault()??throw new LifecycleConflict("尚未配置主区域");
        Require(cmd.Id==null && ServerEnrollment.PrivateIp(cmd.Confirm) && cmd.Address!=cmd.Confirm &&
            ServerEnrollment.LocalAddresses().Contains(cmd.Address),"请确认旧地址，新地址必须已绑定本机内网网卡");
        var records=await Read(zone,ct);
        var plan=new List<ConsoleRecord>();
        foreach(var prefix in Core){
            var name=Canon(prefix+"."+zone);
            var rr=Addresses(records,name);
            Require(rr.Length==1 && rr[0].Type=="A" && !rr[0].Disabled &&
                (rr[0].Value==cmd.Confirm || rr[0].Value==cmd.Address),"核心记录缺失、停用或冲突："+name);
            if(rr[0].Value!=cmd.Address)
                plan.Add(new(zone,name,"A",cmd.Address!,checked((int)rr[0].Ttl),"update",cmd.Confirm));
        }
        foreach(var step in plan)await Write(step,ct,true);
        return new(cmd.Address!,0,$"{zone} · {cmd.Confirm} → {cmd.Address} · {plan.Count} A");
    }

    internal async Task<IResult> Run(LifecycleCommand cmd,string actor,CancellationToken ct,bool cli=false)
    {
        bool platform=cmd.Action=="primary";
        try{
            await store.Change(cmd.Id,cmd.Action,actor,all=>platform?Primary(cmd,ct):Business(cmd,all,ct),ct);
        }catch(Exception ex){
            bool failed=false;
            while(undo.TryPop(out var inverse)){
                try{
                    var live=Addresses(await Read(inverse.Zone,CancellationToken.None),inverse.Name);
                    if(inverse.Action=="add"?live.Length!=0:live.Length!=1 || live[0].Type!="A" || live[0].Disabled ||
                        live[0].Value!=(inverse.Previous??inverse.Value)){failed=true;continue;}
                    if(await dns.ConsoleRecordsAsync(inverse.Zone,inverse,CancellationToken.None,platform)
                        is not IStatusCodeHttpResult {StatusCode:204})failed=true;
                }catch(Exception){failed=true;}
            }
            log.LogWarning("Lifecycle {Operation} {Id} by {Actor} failed ({Type}), compensation failure {Failed}",
                cmd.Action,cmd.Id,actor,ex.GetType().Name,failed);
            return Results.Conflict(new {error=failed?"DNS 回滚不完整，立即核对解析与服务登记":
                ex is LifecycleConflict?ex.Message:"操作未完成，请刷新核对数据库及 DNS 状态"});
        }
        undo.Clear();
        log.LogInformation("Lifecycle {Operation} {Id} by {Actor}",cmd.Action,cmd.Id,actor);
        if(platform && !cli){
            try{CaLifecycle.MovePolicy(cmd.Confirm,cmd.Address!);}
            catch(Exception){return Results.Ok(new {message="核心 DNS 已更新，终端策略未同步，请在终端管理中心核对并重新发布"});}
        }
        return Results.Ok(new {message=platform?"核心 DNS 已更新，请核对 VPN、管理网段和终端同步":"操作完成，已保留证书与操作历史"});
    }
}
