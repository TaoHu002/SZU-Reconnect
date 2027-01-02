using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Text;

internal partial class SelfTest {
    static readonly DateTime Noon=new DateTime(2026,12,27,12,30,0);
    static string Stamp(DateTime value){return value.ToString(Journal.Stamp,CultureInfo.InvariantCulture);}
    static Reading Sample(int code,int offset,Action<Health> adjust=null){
        var h=new Health{Portal="在线",A=Health.Good,B=Health.Good,UU="已有连接",Route="所选网卡"};
        if(adjust!=null)adjust(h);
        return new Reading(Journal.Line(h,code,Stamp(Noon.AddMinutes(offset)),353).Split('\t'));
    }
    static void StatusFiles(){
        string path=Path.GetTempFileName();
        string ok=Stamp(Noon)+"|0|0|0",attempt=Stamp(Noon)+"|20|1|"+Noon.Ticks;
        try{
            StateFile.Write(path,attempt,true);
            Assert(StateFile.ReadForWorker(path)==attempt,"durable reservation");
            StateFile.Write(path,ok,false);
            Assert(StateFile.Read(path)==ok,"shorter state truncates old bytes");
            File.WriteAllText(path,ok,Encoding.UTF8);
            Assert(StateFile.Read(path)==ok,"read BOM state");
            using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                bool refused=false;
                try{StateFile.ReadForWorker(path);}catch(IOException){refused=true;}
                Assert(refused,"locked state is not new state");
                bool unreachable;
                Assert(Journal.Read(path,out unreachable).Count==0 && unreachable,"temporary journal failure");
            }
            Assert(StateFile.Read(path)==ok,"locked state preserved");
            bool rejected=false;
            try{StateFile.Write(path,"broken",false);}catch(InvalidDataException){rejected=true;}
            Assert(rejected && StateFile.Read(path)==ok,"malformed state cannot be written");
            File.WriteAllText(path,new string('1',5000));
            Assert(StateFile.Read(path)=="","limit state read");
            File.WriteAllBytes(path,new byte[]{0xff,0xd0,0xe8});
            Assert(StateFile.Parse(StateFile.Read(path))==null,"bad encoding");
        }finally{File.Delete(path);}
        var good=StateFile.Parse(ok);
        Assert(!good.Stale(Noon.AddMinutes(3)) && good.Stale(Noon.AddMinutes(3).AddSeconds(1)),"3 min freshness");
        Assert(good.Ahead(Noon.AddMinutes(-10)) && !good.Ahead(Noon.AddSeconds(-30)),"clock correction");
        Assert(good.Matches(Journal.Line(new Health(),0,Stamp(Noon),0).Split('\t')),"synchronized");
        Assert(!good.Matches(Journal.Line(new Health(),1,Stamp(Noon),0).Split('\t')),"wrong code");
        Assert(!good.Matches(null)&&!good.Matches(new string[0]),"bad metadata");
        foreach(string suffix in new[]{"|00|0|0","|0|0|00","|0| 0|0","|0|0|+0","|20|1|1313abc","|a|0|0","|0|0|0|","|0|-0|0"})
            Assert(StateFile.Parse(Stamp(Noon)+suffix)==null,"reject noncanonical "+suffix);
        Assert(good.RetryNote(Noon)=="","no retry");
        Assert(StateFile.Parse(attempt).RetryNote(Noon).Contains("第 1 次"),"reservation text");
        var waiting=StateFile.Parse(Stamp(Noon)+"|21|1|"+Noon.Ticks);
        Assert(waiting.RetryNote(Noon.AddSeconds(61)).Contains("239"),"remaining cooldown");
        Assert(waiting.RetryNote(Noon.AddMinutes(5)).Contains("下一轮"),"eligible");
        Assert(waiting.RetryNote(Noon.AddDays(-1)).Contains("时钟"),"future time");
        Assert(StateFile.Parse(Stamp(Noon)+"|13|3|"+Noon.Ticks).RetryNote(Noon).Contains("暂停"),"pause during later timeout");
        Assert(Upgrade.Offered("1.2.1.0") && Upgrade.Offered("1.3.0.0") && Upgrade.Offered("1.4.0.0") && Upgrade.Offered("1.4.1.0") && Upgrade.Offered("1.5.0.0") && Upgrade.Offered("1.5.1.0") && Upgrade.Offered("1.6.0.0") && Upgrade.Offered("1.6.1.0") && !Upgrade.Offered("1.7.0.0") && !Upgrade.Offered("2.0.0.0"),"upgrade sources");
        Assert(Upgrade.Supported("5FE8CDF5C8721B4FF83C03A27A5D30B8833BB3E7836BE638093EB12525E8415B"),"1.2.1 release");
        Assert(Upgrade.Supported("0D6B0FE63ADF9361BCABDEDDA12B38A56D8EB9FFAD7F18812FD8150BF575141E"),"1.3.0 release");
    }
    static void Sources(){
        const string ip="192.0.2.12";
        Assert(Campus.PortalCode("ok",ip,ip)==0,"valid online reply");
        Assert(Campus.PortalCode("ok","192.0.2.13",ip)==12,"online other IP");
        Assert(Campus.PortalCode("not_online_error","192.0.2.13",ip)==12,"conflicting offline reply");
        Assert(Campus.PortalCode("not_online_error",null,ip)==11,"offline");
        Assert(Campus.PortalCode("not_online_error",ip,ip)==11,"echoed IP");
        Assert(Campus.PortalCode("not_online_error","0.0.0.0",ip)==11,"offline placeholder");
        Assert(Campus.PortalCode(null,null,ip)==12 && Campus.PortalCode("ok",null,null)==10,"missing fields");
        foreach(string response in new[]{"验证码","账户冻结","账号被锁定","Too many attempts","ACCOUNT IS DISABLED","欠费","频繁登录"})
            Assert(RetryState.RequiresAttention(response),"stop limited login "+response);
        Assert(!RetryState.RequiresAttention(null) && !RetryState.RequiresAttention("timeout"),"transient reason");
        Assert(Adapter.LinkHint(OperationalStatus.Down,false,false,false).Contains("链路"),"no link");
        Assert(Adapter.LinkHint(OperationalStatus.LowerLayerDown,true,false,false).Contains("链路"),"disconnected first");
        Assert(Adapter.LinkHint(OperationalStatus.Up,true,true,false).Contains("冲突"),"DAD failed");
        Assert(Adapter.LinkHint(OperationalStatus.Up,false,true,false).Contains("本地"),"link-local");
        Assert(Adapter.LinkHint(OperationalStatus.Up,false,false,false).Contains("分配"),"address pending");
        Assert(Adapter.LinkHint(OperationalStatus.Up,false,true,true).Contains("稳定"),"usable address");
        Assert(!Health.Matches(true,null) && !Health.Matches(false,""),"missing HTTP body");
        Assert(new Health{A=Health.Timeout,B=Health.Timeout,Route="路径不同"}.OnlineCode(false)==42,"split route failure");
    }
    static void ViewsAndPrivacy(){
        var examples=new List<Reading>{
            Sample(0,0),Sample(45,-1,h=>h.Portal=Health.Timeout),Sample(0,-2,h=>h.B=Health.Timeout),
            Sample(0,-3,h=>h.UU="未见 TCP"),Sample(1,-4),Sample(20,-4),Sample(41,-11,h=>h.A=h.B=Health.DnsError),
            Sample(10,-12,h=>{h.A=h.B=Health.Skip;h.Note("检测到 IPv4 地址冲突");}),
            Sample(0,-1441)
        };
        var a=new Activity(examples,Noon);
        Assert(a.Count==7 && a.Attention==5 && a.Reconnections==1,"exclude history outside calendar chart");
        Assert(a.Recent.Count==8 && a.Recent.Last()==examples[0],"recent excludes progress");
        Assert(a.Gaps.Count==2 && a.GapCount==2 && a.Hours.Last().Gap,"long gaps");
        Assert(a.Hours.Last().Count==7 && a.Hours.Last().Level==2,"worst event by hour");
        Assert(a.Hours.First().Count==0 && a.Hours.First().Gap,"missing samples in between");
        Assert(a.Hours.Last().Key==examples[0].Hour && a.Hours.Last().Hint.Contains("7 次"),"hour drilldown");
        Assert(examples[1].Headline.Contains("外网可用") && examples[1].Level==1,"portal timeout not disconnection");
        Assert(examples[2].Guidance.Contains("Apple") && examples[2].Partial,"separate station failure");
        Assert(examples[3].UuWarning && examples[3].Headline.Contains("UU"),"remote indicator");
        Assert(examples[7].Summary=="地址冲突" && !examples[7].Tested,"absent adapter");
        var zero=new Activity(new Reading[0],Noon);
        Assert(zero.Hours.All(h=>h.Count==0 && !h.Gap),"empty timeline");
        Assert(zero.Report(new Reading[0],"").Contains("暂无完整"),"empty report");
        var backwards=new Activity(new[]{Sample(0,0),Sample(0,10)},Noon);
        Assert(backwards.Gaps.Count==1 && backwards.Gaps[0].Backward && backwards.Count==1,"clock change");
        var old=new Activity(new[]{Sample(0,-4)},Noon);
        Assert(old.GapCount==1,"missing end interval");
        Assert(new Activity(new[]{Sample(0,-3)},Noon).GapCount==0,"short delay");
        Assert(new Activity(new[]{Sample(0,-1)},Noon).Hours.Count(x=>x.Gap)==0,"no warnings before first measurement");
        var dense=Enumerable.Range(0,180).Select(i=>Sample(0,-i)).ToList();
        var many=new Activity(dense,Noon);
        Assert(many.Recent.Count==60 && many.GapCount==0 && many.Count==180,"dense history");
        Assert(many.Report(dense,"2026-12-27 11").Contains("完整检查  60 次"),"specific hour");
        var report=a.Report(examples,"");
        Assert(examples[6].Matches("dns") && examples[6].Matches("#41") && !examples[6].Matches("#4"),"search exact code");
        Assert(examples[3].Matches("未见 TCP") && examples[0].Matches("12:30") && !examples[0].Matches("12:31"),"search event or time");
        Assert(!examples[0].Matches("#") && !examples[0].Matches(".*"),"literal search");
        Assert(a.Report(examples,"9999-12-31 23").Contains("晚于"),"invalid clock at end of calendar");
        var corrected=new[]{Sample(0,1),Sample(0,0)};
        Assert(a.Report(corrected,"2026-12-27 12").Contains("完整检查  1 次"),"current-hour report cutoff");
        Assert(report.Contains("外网至少一站通过  5 / 6") && report.Contains("需关注  5 次"),"measured denominator only");
        Assert(report.Contains("记录间隔")&&report.Contains("时间")&&report.Contains("Apple"),"report context");
        string token="dummy-secret-user@192.0.2.2";
        var row=Journal.Line(new Health(),13,Stamp(Noon),100).Split('\t');
        for(int i=2;i<=10;i++)row[i]=token;
        var poisoned=new Reading(row);
        Assert(!poisoned.Matches(token) && !poisoned.Brief.Contains(token) && !a.Report(new[]{poisoned},"").Contains(token),"report allowlist");
        row[10]="常规检查\r\n"+token;
        Assert(!Journal.Valid(row),"reject control characters");
        row[10]="常规检查";row[11]="3";
        Assert(!Journal.Valid(row),"partial duration");
        row[11]="4 ms";row[1]="5000000";
        Assert(!Journal.Valid(row),"unknown code");
        foreach(int code in Enumerable.Range(0,51).Where(RetryState.Known)){
            var item=Sample(code,0);
            Assert(!string.IsNullOrWhiteSpace(item.Guidance) && !string.IsNullOrWhiteSpace(item.Headline),"message "+code);
        }
    }
}
