using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

// Only the scheduled worker can reach this branch. Each process must find
// evidence of an uninterrupted outage and a recent working connection.
internal static class StaleSession {
    internal const int WindowSeconds=180;
    internal const string Held="本次故障已预留重登",Rearmed="网络已连续正常三分钟";
    internal const string Sample="双轮超时观察", Marker="已预留本机重登";
    internal static bool TimedOut(Health h){
        return h.Portal=="在线" && h.A==Health.Timeout && h.B==Health.Timeout && h.Route=="所选网卡";
    }
    // Only collect evidence after a temporary retry gate expires.
    // A manual hold survives indefinitely while Internet access is down.
    internal static bool Observe(int code,Health h,RetryState retry,long utc){
        if(code<40 || code>44 || h.Portal!="在线")return false;
        int gate=retry.Gate(utc);
        if(gate==0 && retry.Attempts!=0){
            retry.Clear();
            h.Note("临时等待已结束，重新观察");
        }
        if(code!=40 || !TimedOut(h) || !h.Action.Contains(Sample))return false;
        if(gate==0)return true;
        h.Action=h.Action.Replace(Sample,gate==23?"等待人工验证":"等待认证间隔");
        return false;
    }
    static bool Healthy(string[] r){
        return (r[1]=="0" || r[1]=="1") && r[3]=="在线" && r[9]=="所选网卡" &&
               r[4]==Health.Good && r[5]==Health.Good;
    }
    // Current check plus at least three earlier good samples. A sleep,
    // missing sample, different path, or clock discontinuity breaks the run.
    internal static bool Stable(IEnumerable<string[]> rows,DateTime now,string previous,long reserved){
        var last=StateFile.Parse(previous);
        if(reserved<=0 || last==null || last.Attempts!=0)return false;
        DateTime newer=now;
        int count=0;
        foreach(var r in rows){
            if(!Healthy(r) || (count==0 && !last.Matches(r)) ||
               (r[1]=="0" && (r[10].Contains("复查恢复") || r[10].Contains("复查认证"))))return false;
            var at=DateTime.ParseExact(r[0],Journal.Stamp,CultureInfo.InvariantCulture);
            double gap=(newer-at).TotalSeconds;
            if(gap<35 || gap>90 || TimeZoneInfo.Local.IsAmbiguousTime(at) ||
               TimeZoneInfo.Local.IsInvalidTime(at) || at.ToUniversalTime().Ticks<reserved)return false;
            if(++count>=3 && (now-at).TotalSeconds>=WindowSeconds)return true;
            newer=at;
        }
        return false;
    }
    internal static void CheckRecovery(GuardState guard,Health h,string previous){
        if(!guard.Available || guard.Reserved==0 || h.Portal!="在线" ||
           h.A!=Health.Good || h.B!=Health.Good || h.Route!="所选网卡" ||
           h.Action.Contains("复查恢复") || h.Action.Contains("复查认证"))return;
        var rows=History();
        if(rows!=null && Stable(rows,DateTime.Now,previous.Trim(),guard.Reserved)){
            h.Note(GuardState.Rearm(guard.Reserved)?Rearmed:"保护状态异常");
        }
    }
    internal static bool Eligible(IEnumerable<string[]> rows,DateTime now,string state){
        int count=0;
        DateTime newer=now;
        bool sustained=false;
        foreach(var r in rows){
            DateTime at=DateTime.ParseExact(r[0],Journal.Stamp,CultureInfo.InvariantCulture);
            if(at>newer || TimeZoneInfo.Local.IsAmbiguousTime(at) ||
               TimeZoneInfo.Local.IsInvalidTime(at))return false;
            if((now-at).TotalHours>=24)break;
            if(r[10].Contains(Marker))return false;
            if(!sustained){
                if(count==0 && state!=r[0]+"|40|0|0")return false;
                double gap=(newer-at).TotalSeconds;
                if(gap<35 || gap>90 || r[1]!="40" || r[3]!="在线" || r[4]!=Health.Timeout ||
                   r[5]!=Health.Timeout || r[9]!="所选网卡" || !r[10].Contains(Sample))return false;
                count++;
                sustained=count>=3 && (now-at).TotalSeconds>=WindowSeconds;
            }else if(Healthy(r))return true; // older incidents precede this working baseline
            newer=at;
        }
        return false;
    }
    static List<string[]> History(){
        bool failed;
        if(!File.Exists(Journal.Current) || !File.Exists(Journal.Previous))return null;
        var rows=Journal.Read(Journal.Current,out failed);
        if(failed)return null;
        rows.AddRange(Journal.Read(Journal.Previous,out failed));
        return failed?null:rows;
    }
    internal static bool Ready(string previous){
        var rows=History();
        return rows!=null && Eligible(rows,DateTime.Now,previous.Trim());
    }

    // These independent TCP checks only veto a reset. DNS, interface and
    // socket errors are inconclusive. A working TCP path vetoes it too.
    static bool Silent(IPAddress target,int index){
        try{
            if(!Health.PublicPeer(target) || Health.PathTo(target,index)!="所选网卡")return false;
            using(var client=new TcpClient(AddressFamily.InterNetwork)){
                var ar=client.BeginConnect(target,443,null,null);
                using(var handle=ar.AsyncWaitHandle){
                    if(handle.WaitOne(3200))return false;
                }
                return !ar.IsCompleted && Health.PathTo(target,index)=="所选网卡";
            }
        }catch{return false;}
    }
    internal static bool Quiet(string id,int index){
        try{
            var nic=NetworkInterface.GetAllNetworkInterfaces().First(card=>card.Id==id);
            var before=nic.GetIPStatistics();
            var a=Task.Run(()=>Health.Resolve4("www.baidu.com",false));
            var b=Task.Run(()=>Health.Resolve4("www.microsoft.com",false));
            if(!Task.WaitAll(new Task[]{a,b},3000) || a.Result.Length==0 || b.Result.Length==0 ||
                a.Result.Concat(b.Result).Any(ip=>!Health.PublicPeer(ip)) ||
                a.Result.Intersect(b.Result).Any())return false;
            var first=Task.Run(()=>Silent(a.Result[0],index));
            var second=Task.Run(()=>Silent(b.Result[0],index));
            if(!Task.WaitAll(new Task[]{first,second},3900) || !first.Result || !second.Result)return false;
            var after=nic.GetIPStatistics();
            long rx=after.BytesReceived-before.BytesReceived,tx=after.BytesSent-before.BytesSent;
            return rx>=0 && tx>=0 && rx<262144 && tx<262144;
        }catch{return false;}
    }
}

static partial class Campus {
    // Verify the session is still the same one and the local credential can
    // be used to build a valid request. Never reuse this challenge for login.
    static int Preflight(string user,long since,out string zone){
        zone=null;
        if(string.IsNullOrWhiteSpace(user) || since<=0 || !SameAddress())return 40;
        var session=new LiveRecovery();
        int status;
        try{
            zone=Portal();
            if(Probe()!=0 || !SameAddress() || onlineUser!=user || onlineSince!=since ||
               transport.DefaultRouteDiffers || transport.FilteredFakeIp)return 40;
            status=session.Prepare(zone,user);
        }catch(PortalHttpException error){
            return Recovery.Rejected(session,health,retry,LoginResult.Http(error.StatusCode),true);
        }catch(Exception){return Recovery.Defer(session,health,retry,13,true);}
        if(status==23){
            health.Note("预检受限");
            return Recovery.Pause(session,health,retry);
        }
        if(status==24 || status==40)return status;
        if(status!=0)return Recovery.Defer(session,health,retry,40,true);
        return !SameAddress() || transport.DefaultRouteDiffers || transport.FilteredFakeIp?40:0;
    }
    static void SignOutHere(string user,string zone){
        Api("srun_portal","action","logout","username",user,"ac_id",zone);
    }
    static int CheckStale(string previous){
        string user=onlineUser;
        long since=onlineSince;
        string zone;
        try{
            string reason=GuardState.Current().Block(DateTime.UtcNow.Ticks);
            if(reason!=""){health.Note(reason);return 40;}
            if(since<=0 || DateTimeOffset.UtcNow.ToUnixTimeSeconds()-since<StaleSession.WindowSeconds ||
               Remaining<30500 || !StaleSession.Ready(previous))return 40;
            if(transport.DefaultRouteDiffers || transport.FilteredFakeIp || !StaleSession.Quiet(selectedId,nicIndex)){
                health.Note("额外复核未通过");return 40;
            }
            int preflight=Preflight(user,since,out zone);
            if(preflight!=0){
                if(preflight==40)health.Note("重登条件不足");
                return preflight;
            }
            if(zone==null || Remaining<22500 || !SameAddress() ||
               StateFile.ReadForWorker(State).Trim()!=previous.Trim()){
                health.Note("重登条件不足");return 40;
            }
            // Reserve even if the reply is lost or the process is killed.
            if(!GuardState.Reserve()){health.Note("保护状态异常");return 40;}
            health.Note(StaleSession.Marker);
            if(!Journal.TryWrite(health,40,Journal.Now(),clock.ElapsedMilliseconds)){
                health.Note("保护记录写入失败");return 40;
            }
        }catch{
            if(retry.Attempts==RetryState.Manual)return 23;
            health.Note("重登条件不足");return 40;
        }
        if(!SameAddress())return Cycle.Changed(health);
        if(Remaining<22000)return 47;
        try{SignOutHere(user,zone);}
        catch{health.Note("注销响应未确认");}
        health.Note("已尝试注销本机");
        health.ResetChecks();
        Thread.Sleep(1800);
        int check=ReadPortalState(health);
        if(!SameAddress())return Cycle.Changed(health);
        if(check==11)return Authenticate();
        External();
        if(!SameAddress())return Cycle.Changed(health);
        if(check==0)health.Note("仍在线，停止重登");
        return check==0?health.OnlineCode(false):health.UnknownCode(check);
    }
}
