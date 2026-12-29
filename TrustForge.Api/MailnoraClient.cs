using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TrustForge.Api;

internal sealed record MailConfig(string Domain, string Token, bool Automatic)
{
    internal const string FileName = "/etc/trustforge/mailnora.json";
    internal static MailConfig? Load()
    {
        if (!File.Exists(FileName)) return null;
        var c = JsonSerializer.Deserialize<MailConfig>(File.ReadAllBytes(FileName))!;
        if (Uri.CheckHostName(c.Domain) != UriHostNameType.Dns || !c.Domain.Contains('.') ||
            c.Domain != c.Domain.ToLowerInvariant() || c.Token.Length != 64 || !c.Token.All(char.IsAsciiHexDigit))
            throw new InvalidDataException();
        return c;
    }
}

internal sealed class MailProblem(string code) : Exception(code);
internal sealed record MailAccount(uint Id, long? Limit, bool Frozen, bool Bound, bool Suspended);

// The scoped provisioning credential must never be sent to a URL supplied by a browser or a redirect.
internal sealed class MailnoraClient(HttpClient http, MailConfig config)
{
    private async Task<JsonObject> Call(string action, string name, CancellationToken ct, int? quota=null,
        SignatureProfile? profile=null,uint? mailboxId=null,bool signatureCheck=false)
    {
        var body = new JsonObject { ["action"]=action, ["email"]=name+"@"+config.Domain };
        if (quota!=null) body["quota_mib"]=quota;
        if(profile!=null){
            body["mailbox_id"]=mailboxId;
            body["profile"]=new JsonObject {["name"]=profile.Name, ["department"]=profile.Department,
                ["title"]=profile.Title, ["phone"]=profile.Phone};
        }
        using var req = new HttpRequestMessage(HttpMethod.Post,"https://mail."+config.Domain+"/api/mailboxes")
        {
            Content=JsonContent.Create(body)
        };
        req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",config.Token);
        using var result=await http.SendAsync(req,ct);
        if(signatureCheck || profile!=null){
            if(result.StatusCode!=HttpStatusCode.OK)throw new MailProblem(result.StatusCode switch {
                HttpStatusCode.NotFound=>"sigMissing", HttpStatusCode.Conflict=>"sigConflict",
                HttpStatusCode.BadRequest=>"sigInvalid", HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized=>"sigForbidden",
                HttpStatusCode.ServiceUnavailable=>"sigRetry", _=>"sigFailed"
            });
        }
        if(result.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) throw new MailProblem("credentials");
        if(result.StatusCode==HttpStatusCode.TooManyRequests)throw new MailProblem("limited");
        if(result.Content.Headers.ContentType?.MediaType!="application/json")throw new MailProblem("unsupported");
        var json=await result.Content.ReadFromJsonAsync<JsonObject>(ct) ?? throw new MailProblem("unsupported");
        if(result.StatusCode==HttpStatusCode.OK && !json.ContainsKey("error"))return json;
        throw new MailProblem(((string?)json["error"],result.StatusCode) switch {
            ("not_found",HttpStatusCode.NotFound) when action=="status" => "missing",
            ("invalid_domain",_) => "domain", ("invalid_mailbox",_) => "protected",
            ("sso_unavailable",_) => "sso", ("invalid_quota",_) => "quota",
            ("already_exists" or "conflict",_) => "changed",
            _ => "unsupported"
        });
    }

    internal async Task Check(string issuer,CancellationToken ct)
    {
        var sso=await http.GetFromJsonAsync<JsonObject>("https://mail."+config.Domain+"/api/sso",ct);
        if (string.IsNullOrEmpty(issuer) || (string?)sso?["issuer"]!=issuer || (string?)sso?["client_id"] is not ("tf-mailnora" or "tf-stalwart"))
            throw new MailProblem("sso");
        // Older installations can expose /api/sso without a provisioning API.
        await Find("tf-probe-"+Guid.NewGuid().ToString("N"),ct);
    }

    internal async Task<MailAccount?> Find(string name,CancellationToken ct,bool signatureCheck=false)
    {
        JsonObject row;
        try { row=await Call("status",name,ct,signatureCheck:signatureCheck); }
        catch(MailProblem ex) when(ex.Message=="missing") { return null; }
        if((string?)row["email"]!=name+"@"+config.Domain)throw new MailProblem("changed");
        return new(row["id"]!.GetValue<uint>(),(long?)row["quota_mib"],row["frozen"]!.GetValue<bool>(),
            row["bound"]!.GetValue<bool>(),row["suspended"]!.GetValue<bool>());
    }

    internal async Task SaveSignature(string name,uint id,SignatureProfile profile,CancellationToken ct)
    {
        if(!profile.Valid())throw new MailProblem("sigInvalid");
        var reply=await Call("signature_profile",name,ct,profile:profile,mailboxId:id);
        if(reply["id"] is not JsonValue value || !value.TryGetValue<uint>(out var actual) || actual!=id)
            throw new MailProblem("sigConflict");
        if(reply["saved"] is not JsonValue saved || !saved.TryGetValue<bool>(out var ok) || !ok)
            throw new MailProblem("sigFailed");
    }

    internal async Task<uint> Create(string name,CancellationToken ct)
    {
        var result=await Call("create",name,ct);
        if((bool?)result["created"]!=true)throw new MailProblem("create");
        return result["id"]!.GetValue<uint>();
    }

    internal async Task Modify(string name,string action,int quota,CancellationToken ct)
    {
        if(action=="quota" && quota is <1 or >1048576)throw new MailProblem("quota");
        var result=await Call(action,name,ct,action=="quota"?quota:null);
        if((bool?)result["ok"]!=true)throw new MailProblem("update");
    }
}
