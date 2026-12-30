using System;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// Check the status and both paths before deciding what to do. A probe failure
// alone must never authorize a login, logout or network configuration change.
internal static class Cycle {
    internal static int Run(Health h,Func<int> probe,Action external,Action fresh,Func<int> recover,Func<bool> same=null){
        int code=probe();
        if(code==10){h.ResetChecks();return code;}
        if(same!=null&&!same())return Changed(h);
        if(code==11)return recover();
        external();
        bool firstTimeout=code==0 && StaleSession.TimedOut(h);
        if(same!=null&&!same())return Changed(h);
        if(code==0 && h.Internet)return h.OnlineCode(false);
        h.Note(code==0?"认证在线但外网未通":"复查认证");
        if(h.Offline)h.Note("首次 "+h.A+"/"+h.B);
        fresh();
        code=probe();
        if(code==10){h.ResetChecks();return code;}
        if(same!=null&&!same())return Changed(h);
        if(code==11){h.ResetChecks();return recover();}
        if(!h.Internet){
            h.ResetChecks();
            external();
        }
        if(same!=null&&!same())return Changed(h);
        if(code!=0)return h.UnknownCode(code);
        if(h.Internet)h.Note("复查恢复");
        else if(firstTimeout && StaleSession.TimedOut(h))h.Note(StaleSession.Sample);
        else h.Note("保持连接，下分钟再查");
        return h.OnlineCode(false);
    }
    internal static int Changed(Health h){
        h.ResetChecks();h.Portal="待复查";h.Note("地址变化，本轮作废");return 25;
    }
    internal static bool Confirmed(int result,string original,string current){
        return result==11 && !string.IsNullOrEmpty(original) && original==current;
    }
}

static partial class Campus {
    static readonly RetryState retry=new RetryState();
    static readonly Health health=new Health();
    static readonly Stopwatch clock=new Stopwatch();
    static int nicIndex;
    static bool persistedBlock;
    static string initialIP;
    static bool SameAddress(){
        var current=Adapter.Find(selectedId);
        return current!=null && ip==initialIP && initialIP==current.Address && current.Index==nicIndex;
    }
    static int Remaining {get{return 51000-(int)clock.ElapsedMilliseconds;}}
    static int RequestBudget(){
        if(!clock.IsRunning)return 6500;
        if(Remaining<1200)throw new TimeoutException();
        return Math.Min(6500,Remaining-400);
    }
    static void RecordTransport(Health h){
        if(transport.DefaultRouteDiffers && !h.Action.Contains("认证默认路由异常"))h.Note("认证默认路由异常");
        if(transport.FilteredFakeIp && !h.Action.Contains("过滤异常解析"))h.Note("过滤异常解析");
        if(transport.UsedAdapterDns && !h.Action.Contains("网卡 DNS 复查"))h.Note("网卡 DNS 复查");
    }
    static int ReadPortalState(Health h,bool handleLimits=false){
        try{
            int code=Probe();
            h.Portal=Health.AuthText(code);return code;
        }catch(PortalHttpException){h.Portal="响应异常";if(handleLimits)throw;return 13;}
        catch(Exception e){h.Portal=Health.Failure(e);return 13;}
        finally{RecordTransport(h);}
    }
    static void External(){
        if(Remaining>=6600)health.Check(ip,nicIndex);
        else health.Note("本轮时间不足");
    }
    static void Fresh(){
        if(Remaining<7000)throw new TimeoutException();
        health.RetryDns(health.Portal==Health.DnsError || health.Portal==Health.Timeout);
        // New requests do not follow redirects, retain connections or consult the proxy.
        Thread.Sleep(1050);
    }
    static void Store(int code){
        RecordTransport(health);
        string stamp=Journal.Now();
        string status=string.Format(CultureInfo.InvariantCulture,"{0}|{1}|{2}|{3}",stamp,code,retry.Attempts,retry.Last);
        StateFile.Write(State,status,retry.Attempts>0 || code==48);
        Journal.TryWrite(health,code,stamp,clock.ElapsedMilliseconds);
    }
    sealed class LiveRecovery : IRecoverySteps {
        string username,zone;
        internal bool SubmittedProof;
        internal bool Matches{get{return SubmittedProof && !string.IsNullOrEmpty(username) && username==onlineUser;}}
        string[] fields;
        public int Budget {get{return Remaining;}}
        public long Utc {get{return DateTime.UtcNow.Ticks;}}
        public string Address {get{return ip;}}
        public bool Stable(){return SameAddress();}
        public string CheckSite(){return Portal();}
        public int Probe(){return ReadPortalState(health,true);}
        public void Wait(int milliseconds){Thread.Sleep(milliseconds);}
        public void External(){Campus.External();}
        public void Save(int code){
            Store(code);
            if(code==23){
                persistedBlock=true;
                GuardState.Record(false);
            }
        }
        public int Prepare(string ac){return Prepare(ac,null);}
        public int Prepare(string ac,string expected){
            string[] pair;
            try{pair=Unlock();}catch{health.Note("无法读取保存的配置");return 24;}
            if(expected!=null && (expected.Length==0 || pair[0]!=expected)){health.Note("当前账号与配置不符");return 40;}
            username=pair[0];zone=ac;
            var challenge=Api("get_challenge","username",username);
            var refusal=LoginResult.ProtectedReason(Message(challenge));
            if(refusal.HasValue){health.Note(LoginResult.Label(refusal.Value));return 23;}
            string error=Field(challenge,"error");
            string res=Field(challenge,"res");
            if((error!="" && error!="ok" && error!="success") || res=="fail" || res=="error" || res=="denied"){
                var issue=LoginResult.Classify(error,res,Message(challenge));
                health.Note(LoginResult.Label(issue));
                return LoginResult.Stops(issue)?23:13;
            }
            string token=Field(challenge,"challenge"),client=Field(challenge,"client_ip");
            if(!Regex.IsMatch(token,@"\A[a-fA-F0-9]{32,128}\z") || (client!="" && client!=ip))return 14;
            fields=Fields(username,pair[1],ip,zone,token);
            return 0;
        }
        static string Message(System.Collections.Generic.Dictionary<string,object> data){
            return Field(data,"error_msg")+" "+Field(data,"ecode")+" "+Field(data,"msg")+" "+
                Field(data,"message")+" "+Field(data,"res")+" "+Field(data,"error");
        }
        public LoginReply Submit(){
            var response=Api("srun_portal","action","login","username",username,"password",fields[0],"os","Windows 11","name","Windows",
                "double_stack","0","chksum",fields[2],"info",fields[1],"ac_id",zone,"n","200","type","0");
            string error=Field(response,"error"),result=Field(response,"res");
            var reply=LoginResult.Classify(error,result,Message(response));
            SubmittedProof=reply==LoginReply.Accepted && LoginResult.ConfirmedLogin(error,result);
            return reply;
        }
    }
    static int Authenticate(){
        var session=new LiveRecovery();
        int result=Recovery.Run(session,health,retry);
        if((result==1 || (result>=40 && result<=44)) && session.Matches && health.Portal=="在线"){
            if(!GuardState.Record(true))health.Note("保护状态异常");
        }
        return result;
    }
    static int Tick(string previous){
        clock.Start();
        if(!retry.Load(previous)){health.Note("重试状态损坏，暂停认证");return 48;}
        if(retry.Reanchor(DateTime.UtcNow.Ticks))health.Note("时间回拨，重新计时");
        health.Inspect();
        try{selectedId=File.ReadAllText(AdapterFile).Trim();}catch{return 26;}
        Guid guid;if(!Guid.TryParse(selectedId,out guid))return 26;
        var nic=Adapter.Find(selectedId);
        if(nic==null){health.Portal="无网卡";health.Note(Adapter.Absence(selectedId));return 10;}
        nicIndex=nic.Index;initialIP=nic.Address;
        int code=Cycle.Run(health,()=>ReadPortalState(health),External,Fresh,Authenticate,SameAddress);
        if(StaleSession.Observe(code,health,retry,DateTime.UtcNow.Ticks))code=CheckStale(previous);
        // Waiting for Internet access must not clear an existing manual hold.
        if(code==0 || code==1){
            retry.Verified(0);
            var guard=GuardState.Current();
            if(guard.FailStage>0)GuardState.Backoff(0);
            if(code==0)StaleSession.CheckRecovery(guard,health,previous);
        }
        return code;
    }
    static int RunTick(){
        if(!System.Security.Principal.WindowsIdentity.GetCurrent().User.Equals(Account))return 30;
        try{
            int code;
            string previous=StateFile.ReadForWorker(State);
            try{code=Tick(previous);}
            catch(TimeoutException){code=47;health.Note("到达执行时限");}
            catch(Exception ex){
                code=13;
                health.Note("检查中断："+Health.Failure(ex));
            }
            if(!persistedBlock)Store(code);
            return code;
        }catch{return 31;}
    }

    // Manual read-only check: use the selected interface, with no call to
    // Unlock, Authenticate, a scheduled task or configuration writes.
    internal static int Diagnose(string id,Health h){
        var watch=Stopwatch.StartNew();
        h.Inspect();
        var nic=Adapter.Find(id);
        if(nic==null){h.Portal="无网卡";h.Note(Adapter.Absence(id));return 10;}
        selectedId=id;
        transport=new PortalTransport();
        int code=ReadPortalState(h);
        if(code==10){h.ResetChecks();return code;}
        if(ip!=nic.Address)return Cycle.Changed(h);
        h.Check(nic.Address,nic.Index);
        var after=Adapter.Find(id);
        if(after==null || after.Index!=nic.Index || nic.Address!=after.Address)return Cycle.Changed(h);
        h.Note("手动检测 "+watch.ElapsedMilliseconds+" ms");
        return code==0?h.OnlineCode(false):code==11?11:h.UnknownCode(code);
    }
}
