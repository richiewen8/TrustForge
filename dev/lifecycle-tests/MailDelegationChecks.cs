using TrustForge.Api;
internal static class MailDelegationChecks
{
    internal static void Verify()
    {
        Guid me=Guid.NewGuid(), reviewer=Guid.NewGuid();
        List<MailEvent> events=[];
        MailEvent? Try(string action,Guid actor,Guid request=default,long time=100)=>
            MailDelegation.Decide(events,new(action,me,request),actor,actor==me?"operator":"reviewer","operator",time);
        void Check(bool ok){if(!ok)throw new Exception("Invalid delegation transition");}
        Check(Try("request",reviewer)==null);
        var ticket=Try("request",me)!;
        events.Add(ticket);
        Check(Try("request",me)==null && Try("approve",me,ticket.Request)==null);
        Check(Try("approve",reviewer,Guid.NewGuid())==null && Try("approve",reviewer,ticket.Request,86500)==null);
        events.Add(Try("approve",reviewer,ticket.Request)!);
        Check(MailDelegation.Active(events,me)!=null && Try("approve",reviewer,ticket.Request)==null);
        var removal=Try("remove",me)!;
        events.Add(removal);
        Check(Try("approve",me,removal.Request)==null);
        events.Add(Try("approve",reviewer,removal.Request)!);
        Check(MailDelegation.Active(events,me)==null);
        events.Add(Try("request",me)!);
        events.Add(Try("reject",reviewer,events.Last().Request)!);
        Check(MailDelegation.Pending(events,me,101)==null && MailDelegation.Active(events,me)==null);
        Console.WriteLine("Mail delegation checks passed");
    }
}
