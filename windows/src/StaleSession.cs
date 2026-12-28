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
    internal const string Sample="双轮超时观察", Marker="已预留本机重登";
    internal static bool TimedOut(Health h){
        return h.Portal=="在线" && h.A==Health.Timeout && h.B==Health.Timeout && h.Route=="所选网卡";
    }
    internal static bool Eligible(IEnumerable<string[]> rows,DateTime now,string state){
        int count=0;
        DateTime newer=now;
        bool sustained=false,baseline=false;
        foreach(var r in rows){
            DateTime at=DateTime.ParseExact(r[0],Journal.Stamp,CultureInfo.InvariantCulture);
            if(at>newer)return false;
            if((now-at).TotalHours>=24)break;
            if(r[10].Contains(Marker))return false;
            if(!sustained){
                if(count==0 && state!=r[0]+"|40|0|0")return false;
                double gap=(newer-at).TotalSeconds;
                if(gap<35 || gap>90 || r[1]!="40" || r[3]!="在线" || r[4]!=Health.Timeout ||
                   r[5]!=Health.Timeout || r[9]!="所选网卡" || !r[10].Contains(Sample))return false;
                count++;
                sustained=count>=10 && (now-at).TotalSeconds>=600;
            }else if((r[1]=="0" || r[1]=="1") && r[3]=="在线" && r[9]=="所选网卡" &&
                     r[4]==Health.Good && r[5]==Health.Good)baseline=true;
            newer=at;
        }
        return sustained && baseline;
    }
    internal static bool Ready(string previous){
        bool failed;
        var rows=Journal.Read(Journal.Current,out failed);
        if(failed || !File.Exists(Journal.Previous))return false;
        rows.AddRange(Journal.Read(Journal.Previous,out failed));
        return !failed && Eligible(rows,DateTime.Now,previous.Trim());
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
    static string Preflight(string user,long since){
        if(string.IsNullOrWhiteSpace(user) || since<=0 || !SameAddress())return null;
        string zone=Portal();
        if(ReadPortalState(health)!=0 || !SameAddress() || onlineUser!=user ||
           onlineSince!=since || transport.DefaultRouteDiffers || transport.FilteredFakeIp)return null;
        if(new LiveRecovery().Prepare(zone,user)!=0 || !SameAddress())return null;
        return zone;
    }
    static void SignOutHere(string user,string zone){
        Api("srun_portal","action","logout","username",user,"ac_id",zone);
    }
    static int CheckStale(string previous){
        string user=onlineUser;
        long since=onlineSince;
        string zone;
        try{
            if(since<=0 || DateTimeOffset.UtcNow.ToUnixTimeSeconds()-since<600 ||
               Remaining<30500 || !StaleSession.Ready(previous))return 40;
            if(transport.DefaultRouteDiffers || transport.FilteredFakeIp || !StaleSession.Quiet(selectedId,nicIndex)){
                health.Note("额外复核未通过");return 40;
            }
            zone=Preflight(user,since);
            if(zone==null || Remaining<22500 || !SameAddress() ||
               StateFile.ReadForWorker(State).Trim()!=previous.Trim()){
                health.Note("重登条件不足");return 40;
            }
            // Reserve even if the reply is lost or the process is killed.
            health.Note(StaleSession.Marker);
            if(!Journal.TryWrite(health,40,Journal.Now(),clock.ElapsedMilliseconds)){
                health.Note("保护记录写入失败");return 40;
            }
        }catch{health.Note("重登条件不足");return 40;}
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
