using System;
using System.Globalization;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;

// The guard file is pre-created by the installer. The four-field ordinary
// retry schedule remains independent. Logs are never an authorization source.
internal sealed class GuardState {
    internal static readonly string FileName=Path.Combine(Campus.Dir,"guard.txt");
    internal bool Enabled,Available;
    internal long Proof,Reserved;
    internal int FailStage;
    internal bool Verified {get{return Available && Proof>0;}}
    internal DateTime LastVerified {get{return Local(Proof);}}
    internal DateTime LegacyNextAllowed {get{return Reserved==0?DateTime.MinValue:Local(Reserved+TimeSpan.TicksPerDay);}}
    static DateTime Local(long ticks){
        return ticks==0?DateTime.MinValue:new DateTime(ticks,DateTimeKind.Utc).ToLocalTime();
    }

    long deferred,baseline,first,last;
    string scope="";
    // Positive counts track silence, negative counts track recovery.
    int samples;
    internal DateTime NextPreflight {get{return deferred==0?DateTime.MinValue:Local(deferred+Delay);}}
    long Delay {get{return TimeSpan.FromMinutes(RetryState.Interval(FailStage)).Ticks;}}
    internal bool HasBaseline {get{return Recent(DateTime.UtcNow.Ticks);}}
    internal bool Recent(long now){return baseline>0 && now>=baseline && now-baseline<TimeSpan.TicksPerDay;}
    internal int ObservationSeconds(long now){
        if(samples<=0||now<last||now-last>90*TimeSpan.TicksPerSecond)return -1;
        return (int)Math.Min(StaleSession.WindowSeconds,(last-first)/TimeSpan.TicksPerSecond);
    }
    internal string Block(long now){
        if(!Available || Proof>now || Reserved>now)return "保护状态异常";
        if(!Enabled)return "保护未开启";
        if(!Verified)return "未确认凭据";
        if(Reserved!=0)return StaleSession.Held;
        if(deferred>0 && now-deferred<Delay)return "等待保护预检";
        return "";
    }
    static string Digest(string value){
        using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));
    }
    internal static string Session(string adapter,string address,string user,long since){
        if(string.IsNullOrWhiteSpace(adapter)||string.IsNullOrWhiteSpace(address)||
           string.IsNullOrWhiteSpace(user)||since<=0)return "";
        return Digest(adapter+"\n"+address+"\n"+since.ToString(CultureInfo.InvariantCulture)+"\n"+user);
    }
    internal void ResetEvidence(){baseline=0;scope="";ResetWindow();}
    internal void UseLegacyFormat(){ResetEvidence();deferred=0;}
    void ResetWindow(){first=last=0;samples=0;}
    internal int Defer(long now){
        var r=new RetryState{Attempts=FailStage,Last=deferred};
        if(r.Gate(now)==0){
            r.Reserve(now);
            FailStage=r.Attempts;deferred=now;
        }
        ResetWindow();
        return RetryState.Interval(FailStage);
    }
    internal bool Ready(long now){
        return Block(now)=="" && Recent(now) && samples>=4 && now>=last &&
            now-last<=35*TimeSpan.TicksPerSecond && last-first>=StaleSession.WindowSeconds*TimeSpan.TicksPerSecond;
    }

    // An uninterrupted run needs the previous worker's *completed* status,
    // not just a partial guard write left by a killed process.
    bool Follows(StateFile prior,long now,int direction){
        if(prior==null || prior.Attempts!=0 || Math.Sign(samples)!=direction ||
            now-last<35*TimeSpan.TicksPerSecond || now-last>90*TimeSpan.TicksPerSecond)return false;
        if(direction>0?prior.Code!=40:prior.Code!=0 && prior.Code!=1)return false;
        if(TimeZoneInfo.Local.IsInvalidTime(prior.At)||TimeZoneInfo.Local.IsAmbiguousTime(prior.At))return false;
        long gap=prior.At.ToUniversalTime().Ticks-last;
        return gap>=-TimeSpan.TicksPerSecond && gap<=10*TimeSpan.TicksPerSecond;
    }
    internal void Sample(long now,string key,bool healthy,bool silent,StateFile prior){
        if(deferred>now)deferred=now;
        if(!Enabled || (scope!="" && key!="" && key!=scope) || baseline>now || last>now)ResetEvidence();
        if(!Enabled || key=="" || (!healthy && !silent) || (healthy && silent)){ResetWindow();return;}
        if(healthy){
            FailStage=0;deferred=0;
            baseline=now;scope=key;
            if(Reserved==0){ResetWindow();return;}
        }else if(Block(now)!="" || !Recent(now) || scope!=key){
            ResetWindow();return;
        }
        int direction=healthy?-1:1;
        if(!Follows(prior,now,direction)){first=now;samples=0;}
        last=now;
        samples=direction*Math.Min(4,Math.Abs(samples)+1);
        if(samples<=-4 && first>=Reserved && last-first>=StaleSession.WindowSeconds*TimeSpan.TicksPerSecond){
            Reserved=0;ResetWindow();
        }
    }

    // Keep the v1 wire format for settings-only changes with no new data.
    // A v1 migration inherits holds and proof, but never infers observations.
    internal string Encode(){
        bool legacy=deferred==0 && baseline==0 && samples==0 && scope=="" && first==0 && last==0;
        string s=string.Format(CultureInfo.InvariantCulture,"{0}|{1}|{2}|{3}|{4}",legacy?1:2,Enabled?1:0,Proof,Reserved,FailStage);
        if(!legacy)s+=string.Format(CultureInfo.InvariantCulture,"|{0}|{1}|{2}|{3}|{4}|{5}",deferred,baseline,first,last,samples,scope);
        return s+"|"+Digest(s);
    }
    static bool Number(string text,out long n){
        return long.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out n) && n<=DateTime.MaxValue.Ticks;
    }
    internal static GuardState Decode(string s,long now){
        var p=(s??"").Split('|');
        var g=new GuardState();
        if((p.Length!=6 && p.Length!=12) || !int.TryParse(p[4],out g.FailStage) ||
           g.FailStage<0 || g.FailStage==RetryState.Manual || g.FailStage>RetryState.LastStage ||
           !Number(p[2],out g.Proof)||!Number(p[3],out g.Reserved)||
           g.Proof>now || g.Reserved>now || g.Reserved>DateTime.MaxValue.Ticks-TimeSpan.TicksPerDay)return new GuardState();
        g.Enabled=p[1]=="1";
        if(p.Length==12){
            g.scope=p[10];
            if(!Number(p[5],out g.deferred) || !Number(p[6],out g.baseline) ||
               !Number(p[7],out g.first) || !Number(p[8],out g.last) ||
               !int.TryParse(p[9],out g.samples) || g.samples< -4 || g.samples>4 ||
               g.deferred>DateTime.MaxValue.Ticks-TimeSpan.TicksPerDay || (g.deferred>0 && g.FailStage==0) ||
               (g.baseline==0?g.scope!="":g.scope.Length!=44) ||
               (g.samples==0?g.first!=0||g.last!=0:g.first==0||g.last<g.first||g.baseline==0) ||
               (g.samples>0 && (g.Reserved!=0||g.baseline>g.first)) ||
               (g.samples<0 && (g.Reserved==0||g.Reserved>g.first||g.baseline!=g.last)))return new GuardState();
        }
        g.Available=g.Encode()==s;
        return g.Available?g:new GuardState();
    }
    internal static GuardState Current(){
        try{
#if UI_PREVIEW && !TEST_WORKER
            if(!File.Exists(FileName))return new GuardState{Available=true,Enabled=true,Proof=UiTest.Now.ToUniversalTime().AddHours(-3).Ticks};
#endif
            if(Installation.Present(FileName))return Decode(StateFile.Read(FileName),DateTime.UtcNow.Ticks);
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return new GuardState();
    }
    static bool Update(Func<GuardState,long,bool> change){
        try{
            if(!Installation.Present(FileName))return false;
            using(var file=File.Open(FileName,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)){
                if(file.Length<1 || file.Length>256)return false;
                byte[] raw=new byte[(int)file.Length];
                if(file.Read(raw,0,raw.Length)!=raw.Length)return false;
                long now=DateTime.UtcNow.Ticks;
                string old=Encoding.ASCII.GetString(raw);
                var g=Decode(old,now);
                if(!g.Available || !change(g,now))return false;
                string next=g.Encode();
                if(next==old)return true;
                if(next.Length>256 || !Decode(next,now).Available)return false;
                var data=Encoding.ASCII.GetBytes(next);
                file.Position=0;file.Write(data,0,data.Length);
                file.SetLength(data.Length);file.Flush(true);
                return true;
            }
        }catch{return false;}
    }
    internal static int Backoff(){
        int wait=0;
        return Update((g,t)=>{wait=g.Defer(t);return true;})?wait:0;
    }
    internal static bool Record(bool success){
        return Update((g,t)=>{g.Proof=success?t:0;g.FailStage=0;g.deferred=0;g.ResetEvidence();return true;});
    }
    internal static bool DiscardEvidence(){
        return Update((g,t)=>{g.ResetEvidence();return true;});
    }
    internal static GuardState Capture(string key,bool healthy,bool silent,StateFile prior,Health h,bool changed){
        GuardState snapshot=null;
        bool rearmed=false;
        if(!Update((g,t)=>{
            long held=g.Reserved;
            if(changed)g.ResetEvidence();
            g.Sample(t,key,healthy,silent,prior);
            snapshot=g;
            rearmed=held!=0 && g.Reserved==0;
            return true;
        })){h.Note("保护状态异常");return new GuardState();}
        if(rearmed)h.Note(StaleSession.Rearmed);
        return snapshot;
    }
    internal bool TryReserve(long now,string expected){
        if(!Ready(now) || expected!=Encode())return false;
        Reserved=now;ResetWindow();return true;
    }
    internal static long Reserve(GuardState snapshot){
        long stamp=0;
        return Update((g,t)=>{stamp=t;return g.TryReserve(t,snapshot.Encode());})?stamp:0;
    }
    internal bool CancelUnsent(long stamp){
        if(stamp<=0 || stamp!=Reserved || samples!=0)return false;
        Reserved=0;return true;
    }
    internal static bool ReleaseUnsent(long stamp){
        return Update((g,t)=>g.CancelUnsent(stamp));
    }

    // Pre-guard versions cannot prove a session from structured state.
    // Require a fresh verified login and recovery before any new logout.
    internal static GuardState Legacy(bool enabled){
        return new GuardState{Available=true,Enabled=enabled,Reserved=enabled?DateTime.UtcNow.Ticks:0};
    }
    internal static void Stage(Installation.Changes changes,GuardState g){
        if(!g.Available)throw new InvalidDataException("保护记录异常，请检查系统时间或重新配置");
        changes.Replace(FileName,t=>File.WriteAllText(t,g.Encode(),Encoding.ASCII));
        var acl=File.GetAccessControl(FileName);
        acl.SetAccessRule(new FileSystemAccessRule(Campus.Account,FileSystemRights.Write,AccessControlType.Allow));
        File.SetAccessControl(FileName,acl);
    }
}
