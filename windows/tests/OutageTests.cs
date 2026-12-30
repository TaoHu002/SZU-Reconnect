using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;

internal partial class SelfTest {
    // A new object per minute, like separate Task Scheduler processes. No
    // network, system clock changes, settings or saved credentials involved.
    static string Persist(int code,RetryState r,DateTime when){
        return string.Format(CultureInfo.InvariantCulture,"{0}|{1}|{2}|{3}",Stamp(when),code,r.Attempts,r.Last);
    }
    static void StaleChecks(){
        var h=new Health{Portal="在线",Route="所选网卡",A=Health.Timeout,B=Health.Timeout,Action=StaleSession.Sample};
        var rows=Enumerable.Range(1,3).Select(i=>Journal.Line(h,40,Stamp(Noon.AddMinutes(-i)),10500).Split('\t')).ToList();
        var state=rows[0][0]+"|40|0|0";
        Assert(!StaleSession.Eligible(rows,Noon,state),"no prior good signal");
        var good=new Health{Portal="在线",Route="所选网卡",A=Health.Good,B=Health.Good};
        rows.Add(Journal.Line(good,0,Stamp(Noon.AddMinutes(-4)),300).Split('\t'));
        Assert(StaleSession.Eligible(rows,Noon,state),"sustained confirmed dual outage");
        Assert(!StaleSession.Eligible(rows,Noon.AddSeconds(-1),state),"too soon");
        Assert(!StaleSession.Eligible(rows,Noon.AddMinutes(2),state),"gap on resume");
        Assert(!StaleSession.Eligible(rows,Noon,state+"1"),"state mismatch");
        foreach(int c in new[]{0,1,3,4,5,9,10}){
            string old=rows[1][c];rows[1][c]=c==0?Stamp(Noon.AddMinutes(-7)):"其他";
            Assert(!StaleSession.Eligible(rows,Noon,state),"evidence broken "+c);
            rows[1][c]=old;
        }
        h.Note(StaleSession.Marker);
        rows.Add(Journal.Line(h,40,Stamp(Noon.AddHours(-23)),10000).Split('\t'));
        Assert(StaleSession.Eligible(rows,Noon,state),"new incident after a healthy baseline");
        rows[3][4]=Health.Timeout;
        Assert(!StaleSession.Eligible(rows,Noon,state),"cannot borrow a baseline from a prior outage");
        rows[3][4]=Health.Good;
        rows.Last()[0]=Stamp(Noon.AddHours(-25));
        Assert(StaleSession.Eligible(rows,Noon,state),"healthy baseline still required");
        Assert(new Reading(rows.Last()).Action.Contains(StaleSession.Marker),"safe marker in report");
        foreach(var fault in new[]{"其他网卡","无路由","路径不同","未知"}){
            h.Route=fault;
            Assert(!StaleSession.TimedOut(h),"route veto "+fault);
        }
        h.Route="所选网卡";
        foreach(var fault in new[]{Health.Good,Health.DnsError,Health.Skip,"TLS 异常","响应异常"}){
            h.A=fault;
            Assert(!StaleSession.TimedOut(h),"partial failure veto "+fault);
        }
    }
    static void IncidentChecks(){
        var normal=new Health{Portal="在线",Route="所选网卡",A=Health.Good,B=Health.Good};
        var rows=Enumerable.Range(1,3).Select(i=>Journal.Line(normal,0,Stamp(Noon.AddMinutes(-i)),250).Split('\t')).ToList();
        var state=rows[0][0]+"|0|0|0";
        var start=Noon.AddHours(-1).ToUniversalTime().Ticks;
        Assert(StaleSession.Stable(rows,Noon,state,start),"three full minutes restored");
        Assert(!StaleSession.Stable(rows,Noon.AddSeconds(-1),state,start),"still inside recovery window");
        Assert(!StaleSession.Stable(rows,Noon,state,Noon.AddMinutes(-2).ToUniversalTime().Ticks),"no proof before reservation");
        Assert(!StaleSession.Stable(rows,Noon,state+"1",start),"status mismatch");
        Assert(!StaleSession.Stable(rows,Noon.AddMinutes(1),state,start),"sleep gap");
        Assert(!StaleSession.Stable(rows,Noon,state,0),"no active incident");
        Assert(!StaleSession.Stable(rows.Take(2),Noon,state,start),"short recovery");
        foreach(int c in new[]{0,1,3,4,5,9,10}){
            var saved=rows[1][c];rows[1][c]=c==0?Stamp(Noon.AddMinutes(-4)):c==10?"复查恢复":"异常";
            Assert(!StaleSession.Stable(rows,Noon,state,start),"interrupted recovery "+c);
            rows[1][c]=saved;
        }
        rows[2][1]="1";rows[2][10]=StaleSession.Marker;
        Assert(StaleSession.Stable(rows,Noon,state,start),"confirmed login starts recovery window");
        var guard=new GuardState{Available=true,Enabled=true,Reserved=start,Proof=start};
        Assert(new GuardInfo(true,"1.5.1.0",guard,Noon).Cooling,"waiting for health");
        Assert(!new GuardInfo(true,"1.5.1.0",guard,Noon).Summary.Contains("24 小时"),"no daily countdown");
        guard.Reserved=0;
        Assert(!new GuardInfo(true,"1.5.1.0",guard,Noon).Cooling,"armed again");
    }
    static void LongOutage(){
        StaleChecks();IncidentChecks();
        var start=Noon.AddHours(-8);
        string previous=Stamp(start)+"|0|0|0";
        var times=new List<int>();
        int recoveries=0,readOnlySamples=0;
        for(int minute=0;minute<=1080;minute++){
            var when=start.AddMinutes(minute);
            var f=new SyntheticLogin{Now=when.Ticks,After=11,NoInternet=true};
            f.H.Vpn="虚拟网卡开"; f.H.Proxy="发现进程";
            if(!f.Retry.Load(previous))throw new Exception("state lost between ticks "+previous);
            if(minute<35 && minute!=5)f.Reply=LoginReply.Accepted;
            else f.ThrowOnSubmit=new TimeoutException("dummy-sensitive-text");
            if(minute>=1050){
                f.After=0;f.NoInternet=false;f.ThrowOnSubmit=null;
            }
            int code=Cycle.Run(f.H,()=>recoveries==0?11:0,f.External,()=>{},f.Run);
            if(f.Sends>0)times.Add(minute);
            if(f.H.Action.Contains("dummy") || f.Sends>1 || code==23 || f.Reads!=f.Sends)
                throw new Exception("unsafe simulated tick "+minute);
            if(code==21 && f.H.Offline)readOnlySamples++;
            if(code==1)recoveries++;
            if(code==0 || code==1)f.Retry.Verified(0);
            previous=Persist(code,f.Retry,when);
        }
        Assert(times.SequenceEqual(new[]{0,5,15,35,75,135,255,375,495,615,735,855,975}),"long outage pacing");
        Assert(readOnlySamples>55 && recoveries==0,"no login between slots");
        var resumed=new SyntheticLogin{Now=start.AddMinutes(1095).Ticks};
        Assert(resumed.Retry.Load(previous) && resumed.Run()==1 && resumed.Sends==1,"recovery after overnight loss");
        resumed.Retry.Verified(0);
        Assert(resumed.Retry.Last==0 && resumed.Retry.Attempts==0,"retry state cleared on recovery");
    }
    static void OutageScenarios(){
        LongOutage();
        Assert(StateFile.Parse(Stamp(Noon)+"|40|4|1").Attempts==4,"keep backoff while campus online and WAN down");
        var f=new SyntheticLogin{After=11,Late=0,ThrowOnSubmit=new TimeoutException("do-not-export")};
        f.H.Vpn="虚拟网卡开";f.H.Proxy="发现进程";
        Assert(f.Run()==1 && f.Probes==3 && f.Sends==1,"lost reply then delayed campus recovery");
        var late=Reading.Local(f.H,1,4000);
        Assert(late.Action.Contains("超时") && late.Action.Contains("延迟复查") && !late.Brief.Contains("do-not-export"),"safe retry details");
        Assert(late.Matches("VPN") && late.Matches("代理") && late.Matches("虚拟网卡"),"environment search");
        foreach(int status in new[]{403,429,401,400}){
            f=new SyntheticLogin{ThrowOnSubmit=new PortalHttpException(status)};
            Assert(f.Run()==23 && f.Retry.Gate(f.Utc+TimeSpan.FromDays(30).Ticks)==23,"denial pauses "+status);
            Assert(f.Run()==23 && f.Reads==1 && f.Sends==1 && f.Probes==1,"no unlock on wait "+status);
        }
        foreach(int status in new[]{408,500,502,503,504}){
            f=new SyntheticLogin{ThrowOnSubmit=new PortalHttpException(status),After=11};
            Assert(f.Run()==22 && f.Retry.Gate(f.Utc+TimeSpan.FromMinutes(5).Ticks)==0,"temporary HTTP "+status);
        }
        foreach(var reason in new[]{"密码错误","E2531","E2553","验证码","上网终端数超过上限","429 too many requests","账号被锁定","IP登录过于频繁","Account is frozen","需要二次验证","E-NEW-REFUSAL"}){
            var reply=LoginResult.Classify("login_error","fail",reason);
            f=new SyntheticLogin{Reply=reply};
            Assert(f.Run()==23 && f.Retry.Last==f.Utc && f.Sends==1 && f.Reservations.Last()==23,"server protection "+reason);
        }
        Assert(LoginResult.Classify("ok","ok","login_ok")==LoginReply.Accepted,"login response");
        Assert(LoginResult.Classify("error","failed","RADIUS timeout")==LoginReply.Temporary,"gateway timeout");
        Assert(LoginResult.Classify("","ok","需要验证码，稍后再试")==LoginReply.Verification,"challenge priority");
        Assert(LoginResult.Classify("","fail","password timeout")==LoginReply.Account,"credential priority");
        f=new SyntheticLogin{Ready=23};
        Assert(f.Run()==23 && f.Sends==0 && f.Reservations.SequenceEqual(new[]{23}),"reject at challenge");
        f=new SyntheticLogin{After=11,SwitchAt=6};
        Assert(f.Run()==25 && f.Sends==1 && f.Probes==3 && !f.H.Internet,"NIC changed during late check");
        var clock=Noon;
        var retry=new RetryState();
        foreach(int minutes in new[]{5,10,20,40,60,120,120,120}){
            retry.Reserve(clock.Ticks);
            var line=Persist(22,retry,clock);
            var snapshot=StateFile.Parse(line);
            Assert(snapshot!=null && !snapshot.Paused && !snapshot.RetryNote(clock).Contains("暂停"),"do not report backoff as lock");
            Assert(retry.Gate(clock.AddMinutes(minutes).Ticks-1)==21 && retry.Gate(clock.AddMinutes(minutes).Ticks)==0,"exact boundary "+minutes);
            var next=StateFile.Parse(Installation.NextAdapterState(line));
            Assert(next.Last==clock.Ticks && next.Attempts==snapshot.Attempts,"do not shorten after adapter switch");
            Assert(StateFile.Parse(Persist(20,retry,clock))!=null,"durable pre-send state");
            clock=clock.AddMinutes(minutes);
        }
        f=new SyntheticLogin{SlowSave=true};
        f.Retry.Attempts=7;f.Retry.Last=f.Utc-TimeSpan.FromHours(3).Ticks;
        Assert(f.Run()==47 && f.Retry.Attempts==7 && f.Sends==0,"restore saturated stage on no send");
        var old=StateFile.Parse(Stamp(Noon)+"|21|2|"+Noon.Ticks);
        Assert(old.RetryNote(Noon.AddMinutes(6),true).Contains("下一轮") && !old.RetryNote(Noon.AddMinutes(6)).Contains("下一轮"),"legacy wait time");
        foreach(string suffix in new[]{"|21|8|1","|21|7|0","|23|4|1","|48|6|1","|21|04|1","|1|4|1"})
            Assert(StateFile.Parse(Stamp(Noon)+suffix)==null,"invalid phase "+suffix);
        var data=Enumerable.Range(0,90).Select(i=>Sample(21,-i,h=>{h.Portal="未登录";h.A=h.B=Health.Skip;h.Note("按间隔等待重试");})).ToList();
        data.Add(Sample(22,-90,h=>{h.Portal="未登录";h.A=h.B=Health.Skip;h.Note("认证请求超时，间隔 20 分钟，should-not-appear");}));
        var report=new Activity(data,Noon).Report(data,"");
        Assert(report.Contains("认证请求超时") && report.Contains("间隔 20 分钟") && !report.Contains("should-not-appear"),"a long wait cannot hide the incident");
        var fake=Sample(46,0,h=>{h.Portal=Health.DnsError;h.A=h.B=Health.Skip;h.Note("过滤异常解析，网卡 DNS 复查");});
        Assert(fake.Guidance.Contains("VPN") && fake.ConnectionHint.Contains("异常解析"),"filtered address diagnostics");
        var dns=Sample(41,0,h=>h.A=h.B="DNS 异常");
        Assert(dns.Guidance.Contains("非公网"),"synthetic DNS advice");
        var queued=StateFile.Parse(Stamp(Noon)+"|21|7|"+Noon.AddMinutes(-90).ToUniversalTime().Ticks);
        var view=Overview.Describe(true,"1.4.0.0",queued,data[0],Noon,Noon.ToUniversalTime());
        view.ShowCause(queued,data);
        Assert(view.Subtitle.Contains("认证请求超时"),"waiting dashboard links to cause");
        view.Subtitle="unchanged";
        view.ShowCause(queued,new[]{data[0],Sample(1,-2),data.Last()});
        Assert(view.Subtitle=="unchanged","a recovered outage cannot label a new incident");
        Assert(LoginResult.Classify("ok","ok","账号登录成功")==LoginReply.Accepted,"success may mention an account");
        Assert(LoginResult.Classify("ok","fail","unknown")==LoginReply.Denied,"conflicting response");
        Assert(LoginResult.Classify("error","fail","认证失败，服务器超时")==LoginReply.Temporary,"gateway failure");
        foreach(var e in new[]{System.Net.Sockets.SocketError.NoBufferSpaceAvailable,System.Net.Sockets.SocketError.AccessDenied,System.Net.Sockets.SocketError.NetworkUnreachable}){
            var detail=Health.Failure(new System.Net.Sockets.SocketException((int)e));
            var read=Sample(13,0,h=>{h.Portal=detail;h.Note("检查中断："+detail);});
            Assert(detail!="连接失败" && read.Action.Contains(detail) && read.Portal==detail,"network exception class "+e);
        }
        Assert(data[0].UUText!="有 TCP 连接","no remote success on pending login");
        var legacy=Journal.Line(new Health(),23,Stamp(Noon),200).Split('\t');
        legacy[6]="已有连接"; legacy[3]="未登录";
        Assert(new Reading(legacy).UUText.Contains("待核实"),"legacy stale TCP evidence");
    }
}
