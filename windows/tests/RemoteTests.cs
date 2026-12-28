using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Net;

internal partial class SelfTest {
    static void OverviewCases(){
        var state=StateFile.Parse(Stamp(Noon)+"|0|0|0");
        var good=Sample(0,0);
        Func<bool,StateFile,Reading,int,Overview> get=(installed,record,last,mins)=>
            Overview.Describe(installed,"1.3.0.0",record,last,Noon.AddMinutes(mins),Noon.AddMinutes(mins));
        Assert(get(false,state,good,0).Headline.Contains("尚未"),"uninstalled");
        Assert(get(true,null,good,0).Item==null,"unreadable state hides results");
        Assert(get(true,state,good,-4).Headline.Contains("时间") && get(true,state,good,-4).Item==null,"future state");
        Assert(get(true,state,good,4).Headline.Contains("过期") && get(true,state,good,4).Item==null,"stale state");
        Assert(get(true,state,Sample(1,0),0).Item==null,"code mismatch");
        Assert(get(true,state,Sample(0,-1),0).Item==null,"timestamp mismatch");
        Assert(get(true,state,good,0).Item==good && get(true,state,good,0).Level==0,"live display");
        Assert(get(true,state,Sample(0,0,h=>h.A=Health.Timeout),0).Level==1,"one blocked site");
        Assert(get(true,StateFile.Parse(Stamp(Noon)+"|19|0|0"),good,0).Headline.Contains("首次"),"starting");
        Assert(get(true,StateFile.Parse(Stamp(Noon)+"|20|1|"+Noon.Ticks),Sample(20,0),0).Level==1,"auth in progress");
        Assert(Overview.Describe(true,"1.1.0.0",state,good,Noon,Noon).Item==null,"old version");
        foreach(int count in new[]{0,1,2,3}){
            int code=count==0?0:count==3?23:22;
            string reservation=Stamp(Noon)+"|"+code+"|"+count+"|"+(count==0?0:Noon.Ticks);
            var after=StateFile.Parse(Installation.NextAdapterState(reservation));
            Assert(after.Code==19 && after.Attempts==count && (count==0?after.Last==0:after.Last==Noon.Ticks),"switch keeps throttle "+count);
        }
        bool refused=false;
        try{Installation.NextAdapterState("invalid");}catch(InvalidDataException){refused=true;}
        Assert(refused,"adapter change does not unlock damaged status");
    }
    static void RemoteCases(){
        foreach(string host in new[]{"0.0.0.0","10.0.0.5","127.17.2.9","100.64.0.1","100.127.255.254","169.254.1.1",
            "172.16.10.2","172.31.255.255","192.168.1.8","192.0.2.33","198.18.0.1","198.19.255.254","203.0.113.5",
            "224.0.0.1","255.255.255.255","::1","::ffff:127.0.0.1","::ffff:198.18.1.2","fd00::1","fe80::1","2001:db8::1"})
            Assert(!Health.PublicPeer(IPAddress.Parse(host)),"ignore local, synthetic and reserved peers "+host);
        foreach(string host in new[]{"1.1.1.1","::ffff:8.8.8.8","2001:4860:4860::8888","2606:4700:4700::1111"})
            Assert(Health.PublicPeer(IPAddress.Parse(host)),"accept candidate public peer "+host);
        Assert(Health.ReadARecords(IntPtr.Zero).Length==0,"null DNS answer list");
        var good=Sample(0,0);
        var state=StateFile.Parse(Stamp(Noon)+"|0|0|0");
        var local=new Health{UU="已有连接"};
        var ac=new PowerPlan{Source="接通电源",Sleep=0,Hibernate=0};
        var clean=RemoteCheck.Evaluate(Noon,state,good,local,"自动",ac);
        Assert(clean.Items.Count==5 && clean.Issues==0 && clean.Headline.Contains("通过"),"healthy system");
        Assert(clean.Summary.Contains("未从外部"),"no end-to-end claim");
        Assert(RemoteCheck.Evaluate(Noon.AddMinutes(10),state,good,local,"自动",ac).Issues==3,"stale network cannot confirm UU");
        Assert(RemoteCheck.Evaluate(Noon,null,null,local,"未知",new PowerPlan()).Issues==5,"missing state cannot confirm UU");
        Assert(RemoteCheck.Evaluate(Noon,state,Sample(1,0),local,"自动",ac).Issues==3,"mismatched remote evidence");
        Assert(RemoteCheck.Evaluate(Noon,state,Sample(0,0,h=>h.A=Health.Timeout),local,"自动",ac).Issues==1,"degraded path");
        var waiting=StateFile.Parse(Stamp(Noon)+"|21|1|"+Noon.Ticks);
        Assert(RemoteCheck.Evaluate(Noon,waiting,Sample(21,0,h=>h.A=h.B=Health.Skip),local,"自动",ac).Issues==3,"waiting cannot confirm UU");
        var backoff=StateFile.Parse(Stamp(Noon)+"|21|4|"+Noon.Ticks);
        var scheduled=RemoteCheck.Evaluate(Noon,backoff,Sample(21,0,h=>h.Portal="未登录"),local,"自动",ac);
        Assert(backoff!=null && scheduled.Items[0].Level==1 && scheduled.Items[0].Status=="等待确认","temporary failures stay eligible for recovery");
        var paused=StateFile.Parse(Stamp(Noon)+"|23|3|"+Noon.Ticks);
        Assert(RemoteCheck.Evaluate(Noon,paused,Sample(23,0),local,"自动",ac).Items[0].Level==2,"pause visible");
        Assert(RemoteCheck.Evaluate(Noon,paused,Sample(23,0),local,"自动",ac).Items[1].Level!=0,"blocked status cannot appear healthy");
        var outage=Sample(40,0,h=>{h.A=h.B=Health.Timeout;h.Vpn="虚拟网卡开";});
        var during=RemoteCheck.Evaluate(Noon,StateFile.Parse(Stamp(Noon)+"|40|0|0"),outage,local,"自动",ac);
        Assert(outage.UU=="服务运行" && during.Items[2].Level==1 && during.Items[2].Status.Contains("待核实"),"outage invalidates stale TCP");
        var offline=Sample(23,0,h=>{h.Portal="未登录";h.A=h.B=Health.Skip;});
        var detached=RemoteCheck.Evaluate(Noon,paused,offline,local,"自动",ac);
        Assert(offline.UU=="服务运行" && detached.Items[1].Status=="校园网未登录" && detached.Items[2].Level==1,"prioritize captive portal");
        var routed=RemoteCheck.Evaluate(Noon,state,Sample(0,0,h=>h.Route="其他网卡"),local,"自动",ac);
        Assert(routed.Items[1].Advice.Contains("VPN") && routed.Items[2].Level!=0,"route mismatch needs remote verification");
        var synthetic=Sample(41,0,h=>h.A=h.B="DNS 异常");
        var fake=RemoteCheck.Evaluate(Noon,StateFile.Parse(Stamp(Noon)+"|41|0|0"),synthetic,local,"自动",ac);
        Assert(fake.Items[1].Advice.Contains("非公网") && fake.Items[2].Level!=0,"synthetic DNS advice");
        var pack=new PowerPlan{Source="使用电池",Sleep=900,Hibernate=7200};
        Assert(RemoteCheck.Evaluate(Noon,state,good,local,"自动",pack).Issues==1,"sleep enabled");
        foreach(var mode in new[]{"手动","已禁用","未知"})
            Assert(RemoteCheck.Evaluate(Noon,state,good,local,mode,ac).Issues==1,"startup "+mode);
        foreach(var mark in new[]{"服务停止","未见 TCP","服务切换","未安装","未知","服务运行"})
            Assert(RemoteCheck.Evaluate(Noon,state,good,new Health{UU=mark},"自动",ac).Issues==1,"UU "+mark);
        Assert(PowerPlan.Delay(null)=="未知" && PowerPlan.Delay(0)=="从不","unknown vs never");
        Assert(PowerPlan.Delay(120)=="2 分钟" && PowerPlan.Delay(7200)=="2 小时" && PowerPlan.Delay(7)=="7 秒","policy units");
    }
}
