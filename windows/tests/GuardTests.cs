using System;
using System.IO;

internal partial class SelfTest {
    static Health SilentSample(){
        return new Health{Portal="在线",A=Health.Timeout,B=Health.Timeout,Route="所选网卡",Action=StaleSession.Sample};
    }
    static void GuardCases(){
        long now=Noon.ToUniversalTime().Ticks;
        var guard=new GuardState{Available=true,Proof=now-1,Reserved=now-TimeSpan.TicksPerDay,Enabled=true};
        string good=guard.Encode();
        var g=GuardState.Decode(good,now);
        Assert(g.Verified && g.Block(now)==StaleSession.Held && g.Block(now+TimeSpan.TicksPerDay)==StaleSession.Held,"no rearm by time alone");
        Assert(g.Block(now-1)==StaleSession.Held && g.Block(now-2)=="保护状态异常","clock rollback");
        foreach(string bad in new[]{null,"","1|1|0|0|0",good+" ",good.Substring(1),good.Replace("|1|","|0|"),
                 new GuardState{FailStage=3}.Encode(),new GuardState{Proof=now+1}.Encode(),
                 new GuardState{Reserved=now+1}.Encode(),new GuardState{Reserved=long.MaxValue}.Encode()}){
            var damaged=GuardState.Decode(bad,now);
            Assert(!damaged.Available && !damaged.Verified && damaged.FailStage==0 && damaged.Block(now)!="","guard integrity");
        }
        for(int n=0;n<good.Length;n++)Assert(!GuardState.Decode(good.Substring(0,n),now).Available,"interrupted guard write");
        g.Enabled=false;
        Assert(g.Block(now)=="保护未开启","opt out");
        g.Enabled=true;g.Proof=0;
        Assert(g.Block(now)=="未确认凭据","fresh credentials");
        Assert(!LoginResult.ConfirmedLogin("ip_already_online_error","ok") && !LoginResult.ConfirmedLogin("ok","fail") &&
               LoginResult.ConfirmedLogin("ok","login_ok"),"credential evidence");
        Assert(LoginResult.Classify("login_error","","认证失败，请稍后再试")==LoginReply.Account,"refusal precedence");
        Assert(LoginResult.ProtectedReason("429")==LoginReply.Limited,"API rate limit");
        foreach(string reason in new[]{"TLS 异常","响应异常","响应超时","路径不可达","网络资源不足","DNS 异常","连接被限制"}){
            foreach(bool first in new[]{true,false}){
                var a=new Health.Answer();
                a.Add(first?reason:Health.Timeout,"其他网卡");
                a.Add(first?Health.Timeout:reason,"所选网卡");
                Assert(a.Status==reason && a.Route=="路径不同","retain mixed evidence "+reason);
                a.Add(Health.Good,"所选网卡");
                Assert(a.Status==Health.Good && a.Route=="所选网卡","healthy address takes precedence");
            }
        }
        foreach(int stage in new[]{1,2,3,4,5,6,7}){
            var retry=new RetryState{Attempts=stage,Last=now};
            var h=SilentSample();
            Assert(!StaleSession.Observe(40,h,retry,now) && !h.Action.Contains(StaleSession.Sample),"no evidence during wait");
            string line=Stamp(Noon)+"|40|"+stage+"|"+now;
            var retained=StateFile.Parse(Installation.ConfigState(true,line));
            Assert(retained.Attempts==stage && retained.Last==now && retained.Code==19,"unchanged credentials");
            Assert(StateFile.Parse(Installation.ConfigState(false,line)).Attempts==0,"new credentials");
            h=SilentSample();
            bool observe=StaleSession.Observe(40,h,retry,now+TimeSpan.FromHours(3).Ticks);
            Assert(observe==(stage!=3) && retry.Attempts==(stage==3?3:0),"release expired timer only");
        }
        Assert(StateFile.Parse(Installation.ConfigState(true,"malformed")).Paused,"damaged retry state");
        foreach(int http in new[]{401,403,429,503,408}){
            var f=new SyntheticLogin{ThrowOnPrepare=new PortalHttpException(http)};
            int result=f.Run();bool pause=http<500 && http!=408;
            Assert(result==(pause?23:13) && f.Sends==0 && f.Retry.Attempts==(pause?3:1),"preflight HTTP "+http);
            Assert(f.Run()==(pause?23:21) && f.Reads==1,"preflight not replayed");
        }
        var malformed=new SyntheticLogin{Ready=14};
        Assert(malformed.Run()==14 && malformed.Run()==21 && malformed.Reads==1,"challenge backoff");
        var timeout=new SyntheticLogin{ThrowOnPrepare=new TimeoutException()};
        Assert(timeout.Run()==13 && timeout.Run()==21 && timeout.Sends==0,"timeout backoff");
        var rejected=new SyntheticLogin{ThrowOnProbe=new PortalHttpException(429)};
        Assert(rejected.Run()==23 && rejected.Reads==0,"limited during confirmation");
        foreach(string v in new[]{"1.4.0.0","1.4.1.0","1.5.0.0"})
            Assert(!Overview.FixedInterval(v),"staged countdown "+v);
        Assert(Overview.FixedInterval("1.3.0.0"),"legacy countdown");
    }
}
