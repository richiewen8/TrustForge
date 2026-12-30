using TrustForge.Api;
internal static class PermissionChecks
{
    internal static void Verify()
    {
        var a=Guid.NewGuid();var b=Guid.NewGuid();var c=Guid.NewGuid();
        void Check(bool ok){if(!ok)throw new Exception("Invalid permission transition");}
        var first=new PermissionEvent(Guid.NewGuid(),a,"first","SuperAdmin",true,a,"first","requested",100);
        List<PermissionEvent> events=[first];
        bool Can(PermissionEvent e,Guid who,long time=101)=>PermissionCenter.Allowed(events,e,who,time);
        Check(!Can(first,a)&&Can(first,b)&&!Can(first,b,86500));
        events.Add(first with{Action="approved",Actor=b});
        Check(PermissionCenter.FirstAdmin(events,a)&&!PermissionCenter.FirstAdmin(events,b));
        Check(!PermissionCenter.FirstAdmin([..events,first with{Role="PlatformAdmin",Action="verify"}],a));
        Check(!Can(first,c)&&PermissionCenter.Inherited(events,b)==null);
        var second=first with{Request=Guid.NewGuid(),Target=b,Actor=b};
        events.Add(second);
        Check(!Can(second,a));
        var platform=second with{Request=Guid.NewGuid(),Role="PlatformAdmin"};
        events.Add(platform);
        Check(Can(platform,a));
        events.Add(platform with{Action="approved",Actor=a});
        Check(!PermissionCenter.FirstAdmin(events,a));
        var revoke=platform with{Request=Guid.NewGuid(),Actor=a,Grant=false};
        events.Add(revoke);
        Check(!Can(revoke,a)&&Can(revoke,b)&&Can(revoke,c));
        var resign=revoke with{Request=Guid.NewGuid(),Actor=b};
        events.Add(resign);
        Check(Can(resign,a)&&!Can(resign,b)&&!Can(resign,c));
        var another=platform with{Request=Guid.NewGuid(),Target=c};
        events.Add(another);
        Check(Can(another,a));
        var role=first with{Request=Guid.NewGuid(),Target=c,Role="DnsAdmin",Actor=b};
        events.Add(role);
        Check(!Can(role,b)&&!Can(role,c)&&!Can(role,Guid.NewGuid())&&Can(role,a));
        var last=first with{Request=Guid.NewGuid(),Grant=false};
        events.Add(last);
        Check(!Can(last,b));
        var grant=PermissionCenter.Inherited(events,a);
        Check(grant!=null && MailDelegation.Effective([],a,grant)!=null);
        Check(MailDelegation.Effective([new(Guid.NewGuid(),a,"first",b,"second","revoke",105)],a,grant)==null);
        events.Add(first with{Role="PlatformAdmin",Action="approved",Grant=false});
        Check(PermissionCenter.Inherited(events,a)==null);
        Console.WriteLine("PASS bootstrap, expiry, dual approval, scope, inheritance, revoke, replay and last admin");
    }
}
