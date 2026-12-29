using System.Text.Json;

namespace TrustForge.Api;

internal sealed record DatabaseRow(string Name,bool Online,long Size,int Connections,int Limit,int Version);
internal sealed record VerifiedBackup(string Id,long Verified,long Size);
internal sealed record DatabaseReport(long Updated,DatabaseRow[] Databases,VerifiedBackup[] History,bool Failed,long Free);

internal sealed class DatabaseMonitor(ILogger<DatabaseMonitor> logger):BackgroundService
{
    const string Root="/var/lib/trustforge-db";
    static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web);
    internal static DatabaseReport? Read()
    {
        try {
            return JsonSerializer.Deserialize<DatabaseReport>(File.ReadAllBytes(Root+"/status.json"),Options);
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    internal static string Problem(DatabaseReport? data,long now)
    {
        if(data?.Databases is not {Length:3} || data.History is null || data.Updated<now-300 || data.Updated>now+60)
            return "监测数据缺失或过期";
        if(data.Databases.Any(d=>!d.Online || d.Version/10000!=17))return "数据库不可用或版本异常";
        if(data.Failed)return "备份或恢复验证失败";
        if(data.History.Length==0 || data.History[0].Verified<now-93600)return "超过 26 小时没有可验证的备份";
        if(data.Free<1073741824)return "备份分区可用空间不足 1 GiB";
        return "";
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var previous="";
        long next=0;
        while(!stoppingToken.IsCancellationRequested){
            await Task.Delay(TimeSpan.FromMinutes(1),stoppingToken);
            if(!Directory.Exists(Root))continue;
            try{
                var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var current=Problem(Read(),now);
                if(current==previous && (current=="" || now<next))continue;
                if(await AdminMail.DatabaseAlert(current==""?"监测恢复正常":current,stoppingToken)){
                    previous=current;
                    next=now+21600;
                }
            }catch(Exception) when(!stoppingToken.IsCancellationRequested){
                logger.LogWarning("PostgreSQL monitoring notification failed");
            }
        }
    }
}
