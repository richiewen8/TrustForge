using System.Diagnostics;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using TrustForge.Core.CertificateAlerts;

namespace TrustForge.Api;

internal sealed record MailSettings(bool Enabled, string Host, int Port, string Username, string Password,
    string Sender, string Recipients, bool CriticalOnly);

internal static class AdminMail
{
    const string Root="/var/lib/trustforge/notifications";
    const string FilePath=Root+"/smtp.json";
    static readonly object Gate=new();
    static readonly Lazy<IDataProtector> Protector=new(()=>DataProtectionProvider.Create(new DirectoryInfo(Root+"/keys")).CreateProtector("TrustForge.SMTP.v1"));
    static MailSettings Read()=>File.Exists(FilePath)
        ? JsonSerializer.Deserialize<MailSettings>(File.ReadAllBytes(FilePath)) ?? throw new InvalidDataException()
        : new(false,"",465,"","","","",false);

    internal static IResult View(HttpResponse response)
    {
        response.Headers.CacheControl="no-store";
        var c=Read();
        return Results.Ok(new { c.Enabled,c.Host,c.Port,c.Username,c.Sender,c.Recipients,c.CriticalOnly,hasPassword=c.Password.Length>0 });
    }

    internal static bool Valid(MailSettings c)
    {
        static bool Address(string s)=>MailAddress.TryCreate(s,out var a)&&a.Address==s;
        var to=(c.Recipients??"").Split(',',StringSplitOptions.TrimEntries);
        return c.Host is {Length:>0 and <=253} && Uri.CheckHostName(c.Host)==UriHostNameType.Dns &&
            c.Port is 465 or 587 or 25 && c.Username is {Length:<=254} && c.Password is {Length:<=1024} &&
            !c.Username.Any(char.IsControl) && !c.Password.Any(char.IsControl) &&
            c.Sender is not null && Address(c.Sender) && to.Length is >0 and <=20 && to.All(Address);
    }

    internal static IResult Save(MailSettings c)
    {
        if(!Valid(c))return Results.BadRequest(new {error="请核对 SMTP 主机、端口和邮箱，多个收件人用英文逗号分隔"});
        lock(Gate)
        {
            var old=Read();
            var same=old.Host==c.Host && old.Port==c.Port && old.Username==c.Username;
            if(c.Username.Length>0 && c.Password.Length==0 && (!same || old.Password.Length==0))
                return Results.BadRequest(new {error="首次设置或变更服务器、端口、账号时必须输入 SMTP 密码"});
            if(!OperatingSystem.IsLinux())return Results.BadRequest(new {error="请在 Linux 一体机上配置邮件"});
            Directory.CreateDirectory(Root,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
            string secret=c.Username.Length==0?"":c.Password.Length==0?old.Password:Protector.Value.Protect(c.Password);
            var tmp=FilePath+"."+Guid.NewGuid().ToString("N");
            try{
                File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(c with {Password=secret}));
                File.Move(tmp,FilePath,true);
            }finally{File.Delete(tmp);}
        }
        return Results.NoContent();
    }

    internal static async Task TestAsync(CancellationToken ct)
    {
        var c=Read();
        if(!Valid(c))throw new InvalidOperationException("请先保存 SMTP 配置");
        await Send(c,"[TrustForge] 邮件通知测试","这是一封管理员测试邮件。请确认发件人及收件范围。",ct);
    }

    internal static async Task SecurityAlert(string domain,string reason,bool critical,CancellationToken ct)
    {
        var c=Read();
        if(!c.Enabled || (c.CriticalOnly && !critical && reason.Length!=0))return;
        await Send(c,"[TrustForge] 邮件安全 · "+(reason.Length==0?"恢复":"异常"),
            $"{domain}\n{reason}\nUTC {DateTime.UtcNow:u}\n请前往邮件安全管理中心核查。",ct);
    }

    internal static async Task<bool> DatabaseAlert(string problem,CancellationToken ct)
    {
        var c=Read();
        if(!c.Enabled)return false;
        await Send(c,"[TrustForge] PostgreSQL · "+problem,
            $"{problem}\nUTC {DateTime.UtcNow:u}\n请前往系统运维 → 数据库管理中心核查。",ct);
        return true;
    }

    internal static async Task Notify(CertificateAlert alert,CancellationToken ct)
    {
        var c=Read();
        if(!c.Enabled || (c.CriticalOnly && alert.Severity!=CertificateAlertSeverity.Critical))return;
        var kind=alert.Kind switch {
            CertificateAlertKind.JobFailed=>"证书任务失败",CertificateAlertKind.DeploymentRolledBack=>"部署已回滚",
            CertificateAlertKind.RollbackFailed=>"回滚失败",CertificateAlertKind.CertificateExpiring=>"证书即将到期",
            CertificateAlertKind.CertificateRevoked=>"证书已吊销",_=>"证书吊销失败"};
        await Send(c,$"[TrustForge] {alert.Severity} · {kind}",
            $"{kind}\n发生时间 {alert.OccurredAt:u}\n服务 ID {alert.ServiceId}\n告警 ID {alert.Id}\n请登录统一工作台，在告警中心核查相关任务。",ct);
    }

    // Pass secrets only on stdin. Python's standard library supports implicit TLS and mandatory STARTTLS.
    const string Script="""
import json,ssl,smtplib,sys
from email.message import EmailMessage
from email.utils import formatdate,make_msgid
c=json.loads(sys.stdin.buffer.read())
m=EmailMessage()
m['From']=c['Sender']
m['To']='undisclosed-recipients:;'
m['Subject']=c['subject']
m['Date']=formatdate(localtime=True)
m['Message-ID']=make_msgid()
m.set_content(c['body'])
tls=ssl.create_default_context()
args=(c['Host'],c['Port'])
implicit=c['Port']==465
with (smtplib.SMTP_SSL(*args,context=tls,timeout=10) if implicit else smtplib.SMTP(*args,timeout=10)) as server:
    if not implicit: server.starttls(context=tls)
    if c['Username']: server.login(c['Username'],c['password'])
    if server.send_message(m,to_addrs=[a.strip() for a in c['Recipients'].split(',')]): sys.exit(1)
""";

    static async Task Send(MailSettings c,string subject,string body,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try{
            var password=c.Password.Length==0?"":Protector.Value.Unprotect(c.Password);
            var info=new ProcessStartInfo("/usr/bin/python3"){UseShellExecute=false,RedirectStandardInput=true,
                ArgumentList={"-I","-c","import sys;sys.stderr=open('/dev/null','w')\n"+Script}};
            using var proc=Process.Start(info)!;
            try{
                await JsonSerializer.SerializeAsync(proc.StandardInput.BaseStream,new {c.Host,c.Port,c.Username,c.Sender,c.Recipients,password,subject,body},cancellationToken:timeout.Token);
                proc.StandardInput.Close();
                await proc.WaitForExitAsync(timeout.Token);
                if(proc.ExitCode!=0)throw new InvalidOperationException();
            }finally{if(!proc.HasExited)proc.Kill();}
        }catch(Exception) when(!ct.IsCancellationRequested){
            throw new InvalidOperationException("邮件提交失败，请检查 SMTP 地址、TLS 证书、账号和收件人");
        }
    }
}
