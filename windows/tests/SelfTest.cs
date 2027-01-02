using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

// No task, installation, live network or credentials. Only simulated transitions
// and disposable files owned by this test process.
internal partial class SelfTest {
    static int tests;
    internal static void Assert(bool condition,string message){
        if(!condition)throw new Exception(message);
        tests++;
    }
    static void Protocol(){
        var fields=Campus.Fields("123456","Test@01!","192.0.2.1","12",
            "0123456789abcdef0123456789abcdef01234567");
        Assert(fields[2]=="1ac0b35866b6ea108f90d931a3894fb2585f701a","SRun compatibility");
        Assert(Campus.Explain(0)!=Campus.Explain(1) && Campus.Explain(23).Contains("暂停"),"labels");
        Assert(Health.Matches(true,"HTTP/1.1 204 No Content\r\n\r\n"),"204");
        Assert(!Health.Matches(true,"HTTP/1.1 302 Moved\r\n\r\n"),"redirect");
        Assert(Health.Matches(false,"HTTP/1.1 200 OK\r\n\r\n<BODY>Success</BODY>"),"success");
        Assert(!Health.Matches(false,"HTTP/1.1 200 OK\r\n\r\n<html>Login</html>"),"captive");
        Assert(!Health.Matches(false,"HTTP/1.1 302 Found\r\n\r\n<BODY>Success</BODY>"),"fake success");
        Assert(Health.Failure(new WebException("ignored",WebExceptionStatus.TrustFailure))=="TLS 异常","cert");
        Assert(Health.Failure(new WebException("ignored",WebExceptionStatus.NameResolutionFailure))==Health.DnsError,"DNS");
        Assert(!Health.Matches(true,"HTTP/1.1 204 No Content\r\n"),"incomplete headers");
        Assert(!Health.Matches(false,"HTTP/1.1 200 OK\r\nX: <body>Success</body>\r\n\r\n"),"marker inside header");
        Assert(Health.Matches(false,"HTTP/1.0 200 OK\r\nX: demo\r\n\r\n<body>Success</body>"),"HTTP 1.0");
        Assert(Health.Failure(new IOException("hidden",new SocketException((int)SocketError.TimedOut)))==Health.Timeout,"nested socket timeout");
        Assert(Health.Failure(new SocketException((int)SocketError.HostNotFound))==Health.DnsError,"host not found");
        Assert(Health.Failure(new WebException("sensitive",WebExceptionStatus.SecureChannelFailure))=="TLS 异常","TLS channel");
        Assert(!Health.Failure(new Exception("sensitive")).Contains("sensitive"),"private diagnostics");
    }
    static void Adapters(){
        var first=IPAddress.Parse("192.0.2.11");
        var second=IPAddress.Parse("192.0.2.12");
        var third=IPAddress.Parse("192.0.2.13");
        var gateway=IPAddress.Parse("192.0.2.1");
        var mask=IPAddress.Parse("255.255.255.0");
        var invalid=new[]{null,IPAddress.Any,IPAddress.Loopback,IPAddress.Broadcast,IPAddress.IPv6Loopback,
            IPAddress.Parse("0.0.0.5"),IPAddress.Parse("127.1.2.3"),IPAddress.Parse("169.254.200.1"),
            IPAddress.Parse("224.0.0.251"),IPAddress.Parse("240.0.0.1")};
        foreach(var addr in invalid)Assert(!Adapter.UsableV4(addr),"invalid IPv4 "+addr);
        Assert(Adapter.UsableV4(first) && Adapter.UsableV4(IPAddress.Parse("10.0.0.2")),"usable unicast");
        Assert(Adapter.SharesSubnet(first,mask,gateway),"gateway subnet");
        Assert(!Adapter.SharesSubnet(first,mask,IPAddress.Parse("192.0.3.1")),"wrong subnet");
        Assert(!Adapter.SharesSubnet(first,IPAddress.Parse("255.255.255.248"),gateway),"partial byte mask");
        Assert(!Adapter.SharesSubnet(first,null,gateway) && !Adapter.SharesSubnet(first,IPAddress.Any,gateway)
            && !Adapter.SharesSubnet(first,mask,IPAddress.IPv6Loopback),"invalid gateway or mask");
        Assert(!Adapter.LooksVirtual(null) && !Adapter.LooksVirtual("Realtek PCIe GbE Family Controller"),"standard NIC");
        Assert(Adapter.LooksVirtual("SANGFOR SSL VPN") && Adapter.LooksVirtual("Hyper-V Ethernet Adapter")
            && Adapter.LooksVirtual("以太网 虚拟网卡"),"virtual NIC hints");
        Assert(Health.Targets(invalid).Length==0 && Health.Targets(new IPAddress[0]).Length==0,"no DNS targets");
        Assert(Health.Targets(new[]{IPAddress.Loopback,first,IPAddress.Parse("192.0.2.11"),second,third})
            .SequenceEqual(new[]{first,second}),"deduplicate and bound fallback addresses");
        Assert(Health.Targets(new[]{first,first}).SequenceEqual(new[]{first}),"no duplicate retry");
        var h=new Health{Vpn="虚拟网卡开",Portal="在线",A=Health.Good,B=Health.Timeout,Route="其他网卡",Action="保留"};
        h.ResetChecks();
        Assert(!h.Internet && !h.Offline && h.A==Health.Skip && h.B==Health.Skip && h.Route==Health.Skip,"reset probes");
        Assert(h.Vpn=="虚拟网卡开"&&h.Portal=="在线"&&h.Action=="保留","reset preserves context");
    }
    static void Cycles(){
        int auth=0,ext=0,fresh=0,login=0;
        var h=new Health();
        Func<int> recover=()=>{login++;return 20;};
        Action next=()=>{fresh++;};
        Action online=()=>{h.A=Health.Good;h.B=Health.Timeout;ext++;};
        Action offline=()=>{h.A=h.B=Health.Timeout;ext++;};
        Func<int> ok=()=>{auth++;return 0;};
        Assert(Cycle.Run(h,ok,online,next,recover)==0 && auth==1 && ext==1 && fresh==0,"one good site");
        Assert(Cycle.Run(h,ok,offline,next,recover)==40 && fresh==1 && login==0,"false online cannot login");
        Assert(Cycle.Run(h,()=>10,offline,next,recover)==10 && ext==3,"missing NIC");
        Assert(Cycle.Run(h,()=>13,online,next,recover)==45 && login==0,"internet without portal");
        h=new Health{Portal=Health.DnsError};
        Assert(Cycle.Run(h,()=>13,offline,next,recover)==46 && login==0,"portal DNS failure");
        h=new Health();int calls=0;
        Assert(Cycle.Run(h,ok,()=>{if(calls++==0)offline();else online();},next,recover)==0 &&
            login==0 && calls==2 && h.Action.Contains("复查恢复"),"transient recovery");
        calls=0;
        Assert(Cycle.Run(h,()=>calls++==0?0:11,offline,next,recover)==20 && login==1,"changed to offline");
        Assert(Cycle.Run(h,()=>11,online,next,recover)==20 && login==2,"offline goes to recheck");
        Assert(!Cycle.Confirmed(11,"a","b") && !Cycle.Confirmed(0,"a","a") &&
            !Cycle.Confirmed(13,"a","a") && Cycle.Confirmed(11,"a","a"),"second confirmation");
        h=new Health{A="DNS 超时",B=Health.DnsError};
        Assert(h.OnlineCode(true)==41,"DNS classification after login");
        h.Route="其他网卡";h.B=Health.Timeout;Assert(h.OnlineCode(false)==42,"routing");
        h.Route="所选网卡";h.A="TLS 异常";Assert(h.OnlineCode(false)==43,"TLS");
        h.B=Health.Good;Assert(h.OnlineCode(true)==1,"real success");
        Assert(new Health().OnlineCode(true)==44,"no unverified success");
    }
    static void Changes(){
        // Interrupt each boundary in turn. A new IP invalidates every observation
        // from the previous IP, even if one of the sites had already succeeded.
        for(int changeAt=1;changeAt<=4;changeAt++){
            int checks=0,submitted=0;
            var h=new Health();
            int code=Cycle.Run(h,()=>0,()=>{h.A=h.B=Health.Timeout;h.Route="所选网卡";},
                ()=>{},()=>{submitted++;return 20;},()=>++checks<changeAt);
            Assert(code==25 && checks==changeAt && submitted==0,"address change "+changeAt);
            Assert(h.A==Health.Skip && h.B==Health.Skip && h.Route==Health.Skip,"stale measurements "+changeAt);
        }
        int calls=0;
        Func<int> noLogin=()=>{throw new Exception("unexpected login");};
        Action noProbe=()=>{throw new Exception("unexpected external probe");};
        var form=new Health();
        Assert(Cycle.Run(form,()=>11,noProbe,noProbe,noLogin,()=>false)==25,"IP change before submit");
        Assert(Cycle.Run(form,()=>10,noProbe,noProbe,noLogin,()=>false)==10,"no NIC takes precedence");
        Assert(!Cycle.Confirmed(11,null,null) && !Cycle.Confirmed(11,"",""),"missing IP");
        var h2=new Health();
        Assert(Cycle.Run(h2,()=>++calls==1?13:0,()=>h2.A=Health.Good,()=>{},noLogin,()=>calls<2)==25 &&
            !h2.Internet,"previous IP success ignored");
        calls=0;
        Assert(Cycle.Run(h2,()=>++calls==1?12:10,()=>h2.A=Health.Good,()=>{},noLogin)==10 &&
            !h2.Internet && !h2.Offline,"unplugged during recheck");
        h2.A=Health.Good;
        Assert(Cycle.Run(h2,()=>10,noProbe,noProbe,noLogin)==10 && !h2.Internet,"unplugged on first check");
        var sequence=new StringBuilder();
        var h3=new Health();
        calls=0;
        int status=Cycle.Run(h3,()=>{sequence.Append("P");return ++calls==1?13:11;},
            ()=>{sequence.Append("E");h3.A=Health.Good;h3.Route="所选网卡";},
            ()=>sequence.Append("F"),()=>{sequence.Append("R");return 21;});
        Assert(status==21 && sequence.ToString()=="PEFPR","recheck order, no second recovery");
        Assert(!h3.Internet && h3.Route==Health.Skip,"discard pre-login result");
        bool expired=false;
        try{Cycle.Run(new Health(),()=>0,()=>{},()=>{throw new TimeoutException();},noLogin);}
        catch(TimeoutException){expired=true;}
        Assert(expired,"timeout must not lead to implicit login");
    }
    static void Limits(){
        long now=DateTime.UtcNow.Ticks;
        var r=new RetryState();
        Assert(r.Load("2026-01-01 09:00:00|0|0|0") && r.Gate(now)==0,"v1.1 online");
        Assert(r.Load("2026-01-01 09:00:00|22|1|"+now) && r.Gate(now)==21,"v1.1 cooldown");
        Assert(r.Gate(now+TimeSpan.FromSeconds(299).Ticks)==21,"wait 5 min");
        Assert(r.Gate(now+TimeSpan.FromMinutes(5).Ticks-1)==21,"one tick before retry");
        Assert(r.Gate(now+TimeSpan.FromMinutes(5).Ticks)==0,"retry");
        Assert(r.Gate(now-1000)==21,"clock moved back");
        Assert(r.Load("2026-01-01 09:00:00|23|3|"+now)&&r.Gate(now+TimeSpan.FromDays(1).Ticks)==23,"lock");
        Assert(!r.Load("damaged") && r.Gate(now)==23,"corrupt state");
        const string prefix="2026-01-01 09:00:00|";
        foreach(var bad in new[]{null,""," ","2026-02-30 00:00:00|0|0|0",prefix+"x|0|0",prefix+"0|0",prefix+"-1|0|0",prefix+"91|0|0",prefix+"48|0|0",
            prefix+"0|0|0|",prefix+"0|0|1",prefix+"0|-1|1",prefix+"0|4|1",prefix+"22|1|0",
            prefix+"23|2|1",prefix+"20|0|0",prefix+"21|0|0",prefix+"22|0|0",prefix+"22|1|-1",
            prefix+"22|1|"+(DateTime.MaxValue.Ticks+1),prefix+"22|1|9223372036854775808"}){
            r.Clear();
            Assert(!r.Load(bad)&&r.Gate(now)==23,"invalid state must lock: "+bad);
        }
        Assert(r.Load(prefix+"22|2|"+(now+TimeSpan.FromDays(1).Ticks))&&r.Gate(now)==21,"future attempt");
        Assert(r.Load(prefix+"23|3|"+now),"load blocked");
        foreach(int code in new[]{10,11,13,25,45}){
            r.Verified(code);
            Assert(r.Attempts==3 && r.Last==now && r.Gate(now)==23,"unconfirmed status cannot unlock "+code);
        }
        r.Verified(0);
        Assert(r.Attempts==0 && r.Last==0 && r.Gate(now)==0,"verified online clears throttle");
        Assert(RetryState.RequiresAttention("验证码") && RetryState.RequiresAttention("E2531")
           && RetryState.RequiresAttention("PASSWORD") && RetryState.RequiresAttention("Captcha")
           && RetryState.RequiresAttention("e2553") && !RetryState.RequiresAttention("busy"),"challenge stop");
        r.Clear();Assert(r.Gate(now)==0,"reset");
    }
    static void Severity(){
        var h=new Health{A=Health.Good,B=Health.Good,Portal="在线",UU="已有连接"};
        Func<int,int> severity=code=>Journal.Severity(Journal.Line(h,code,Journal.Now(),315).Split('\t'));
        Assert(Journal.Severity(null)==2 && Journal.Severity(new string[0])==2 &&
            Journal.Severity(new string[Journal.Columns])==2,"invalid log row");
        Assert(severity(0)==0 && severity(1)==0,"healthy");
        foreach(var route in new[]{"路径不同","无路由","其他网卡"}){
            h.Route=route;Assert(severity(0)==1,"suspect route "+route);
        }
        h.Route="所选网卡";
        foreach(var uu in new[]{"服务停止","未见 TCP"}){
            h.UU=uu;Assert(severity(1)==1,"UU alert "+uu);
        }
        h.UU="已有连接";h.B=Health.Timeout;
        Assert(severity(0)==1 && severity(45)==1,"partially available");
        h.A=Health.DnsError;
        Assert(severity(0)==2 && severity(1)==2 && severity(42)==2,"both checks failed");
        Assert(severity(19)==0 && severity(20)==0,"in progress");
    }
    static void Log(){
        var h=new Health{A=Health.Good,B=Health.Good,Portal="在线",UU="已有连接"};
        var line=Journal.Line(h,0,Journal.Now(),315);
        Assert(!Journal.Warning(line.Split('\t')),"normal");
        h.UU="服务停止";Assert(Journal.Warning(Journal.Line(h,0,Journal.Now(),315).Split('\t')),"UU stopped");
        string a=Path.GetTempFileName(),b=Path.GetTempFileName();
        try{
            for(int i=0;i<60;i++)Journal.Append(a,b,line,500);
            Assert(new FileInfo(a).Length<=500 && new FileInfo(b).Length<=500,"log size");
            Assert(Journal.Read(a).Count>0&&Journal.Read(b).Count>0,"rotation");
            Assert(Journal.Read(a).All(r=>r.Length==Journal.Columns && r[1]=="0" && r[6]=="已有连接"),"row format");
            File.AppendAllText(a,"incomplete");
            Assert(Journal.Read(a).Count>0,"interrupted write");
            File.WriteAllText(a,"incomplete");
            Journal.Append(a,b,line,500);
            Assert(Journal.Read(a).Count==1 && string.Join("\t",Journal.Read(a)[0])==line,"append after interrupted row");
            int bytes=Encoding.UTF8.GetByteCount(line+"\r\n");
            File.WriteAllText(a,"");
            Journal.Append(a,b,line,bytes);
            Assert(new FileInfo(a).Length==bytes,"exact log capacity");
            Journal.Append(a,b,line,bytes);
            Assert(File.ReadAllText(a)==line+"\r\n" && File.ReadAllText(b)==line+"\r\n","rotation on next row");
            bool rejected=false;
            try{Journal.Append(a,b,line,bytes-1);}catch(InvalidDataException){rejected=true;}
            Assert(rejected && File.ReadAllText(a)==line+"\r\n","oversize append preserves file");
            File.WriteAllText(a,"x");
            Journal.Append(a,b,line,bytes+1);
            Assert(Journal.Read(a).Count==1 && File.ReadAllText(b)=="x","partial separator counted during rotation");
            File.WriteAllText(a,line+"\n"+new string('x',701)+"\n"+Journal.Line(h,45,Journal.Now(),123));
            var rows=Journal.Read(a);
            Assert(rows.Count==2 && rows[0][1]=="45" && rows[1][1]=="0","newest first, skip malformed rows");
        }finally{File.Delete(a);File.Delete(b);}
    }
    static void Upgrades(){
        const string stamp="2026-01-01 09:00:00";
        var h=new Health{A=Health.Good,B=Health.Good};
        Func<int,string[]> row=code=>Journal.Line(h,code,stamp,101).Split('\t');
        string state=stamp+"|0|0|0";
        string[] current=row(0);
        Assert(Upgrade.Completed(current,null,state,0),"verified upgrade");
        Assert(Upgrade.Completed(row(10),"older",stamp+"|10|0|0",10),"offline monitor functional");
        Assert(!Upgrade.Completed(current,string.Join("\t",current),state,0),"unchanged log");
        Assert(!Upgrade.Completed(null,null,state,0) && !Upgrade.Completed(new string[2],null,state,0),"missing log");
        Assert(!Upgrade.Completed(current,null,state,1),"task exit mismatch");
        foreach(string invalid in new[]{null,""," ",stamp+"|0|",stamp+"|0|0",stamp+"|0|0|1",
            stamp+"|1|0|0","2026-01-01 09:00:01|0|0|0"})
            Assert(!Upgrade.Completed(current,null,invalid,0),"stale or incomplete state "+invalid);
        foreach(int code in new[]{19,20,30,31})
            Assert(!Upgrade.Completed(row(code),null,stamp+"|"+code+"|1|1234",code),"not complete "+code);
    }
    // The Mac test consumes exactly these rows, with its own journal decoder.
    static void CommonTimeline(){
        string file=File.Exists("tests/timeline.csv")?"tests/timeline.csv":"../tests/timeline.csv";
        DateTime day=new DateTime(2026,12,31,12,0,0);
        int cases=0;
        foreach(string line in File.ReadLines(file)){
            if(line.StartsWith("#"))continue;
            int[] v=line.Split(',').Select(x=>int.Parse(x)).ToArray();
            Assert(v.Length==9,"timeline columns");
            var rows=new System.Collections.Generic.List<Reading>();
            for(int i=0;i<6;i+=2){
                int code=v[i+1];var h=new Health();
                if(code==0||code==1||code==40||code==43){
                    h.Portal="在线";h.A=code==40?Health.Timeout:Health.Good;
                    h.B=code==43?Health.Timeout:h.A;
                }
                rows.Insert(0,new Reading(Journal.Line(h,code,day.AddSeconds(v[i]).ToString(Journal.Stamp),5).Split((char)9)));
            }
            var o=new Outages(rows,day,day.AddHours(1));
            Assert(o.Events.Count==v[6]&&o.Seconds==v[7]&&o.Logins==v[8],"shared timeline "+line);
            cases++;
        }
        Assert(cases>=16,"all shared cases");
        var marker=Journal.Line(new Health(),Journal.Reservation,day.ToString(Journal.Stamp),1).Split((char)9);
        Assert(Journal.Valid(marker)&&!RetryState.Known(Journal.Reservation),"reservation journal only");
        var activity=new Activity(new[]{new Reading(marker)},day.AddMinutes(1));
        Assert(activity.Count==0 && activity.Today.Events.Count==0,"intermediate row excluded");
    }
    public static int Main(){
        try{
            Protocol();Adapters();Cycles();Changes();Limits();Severity();Log();Upgrades();
            StatusFiles();Sources();ViewsAndPrivacy();OverviewCases();RemoteCases();RecoveryScenarios();TransportScenarios();OutageScenarios();GuardCases();MaintenanceTests.Run();CommonTimeline();NetworkTests();
            Console.WriteLine("Offline checks passed: "+tests);return 0;
        }catch(Exception e){
            Console.Error.WriteLine(e);return 1;
        }
    }
}
