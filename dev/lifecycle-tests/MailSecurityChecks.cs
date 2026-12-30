using TrustForge.Api;
using System.Security.Cryptography;

internal static class MailSecurityChecks
{
    internal static void Verify()
    {
        const string zone="example.test";
        static ZoneEntry Txt(string name,string value)=>new(name,"TXT",value,300,false);
        using var rsa=RSA.Create(2048);
        var key="v=DKIM1; k=rsa; h=sha256; p="+Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
        var list=new List<ZoneEntry>{
            new(zone,"MX","mail."+zone+".",300,false),new("mail."+zone,"A","192.0.2.12",300,false),
            Txt(zone,"v=spf1 ip4:192.0.2.12 ~all"),Txt("_dmarc."+zone,"v=DMARC1; p=none;"),
            Txt("a._domainkey."+zone,key),Txt("b._domainkey."+zone,"v=DKIM1; k=ed25519; p="+Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)))};
        void Assert(bool valid){if(!valid)throw new Exception("mail security test failed");}
        bool Healthy()=>MailPolicy.Inspect(zone,list).All(c=>c.Status=="ok");
        Assert(Healthy());
        list.Add(Txt("next._domainkey."+zone,key));
        Assert(Healthy());
        list.Add(list[2]); Assert(!Healthy());list.RemoveAt(list.Count-1);
        list[4]=list[4] with {Value=key[..255]}; Assert(!Healthy());
        list[4]=list[4] with {Disabled=true}; Assert(Healthy());
        list[3]=Txt("_dmarc."+zone,"v=DMARC1; p=reject; p=none");Assert(!Healthy());
        list[3]=Txt("_dmarc."+zone,"v=DMARC1; p=reject");Assert(Healthy());
        list[2]=Txt(zone,"v=spf1 +all");Assert(!Healthy());
        Console.WriteLine("Mail security checks passed");
    }
}
