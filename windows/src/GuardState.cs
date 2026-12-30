using System;
using System.Globalization;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;

// Separate from login throttling and rotating local-time history. Only the
// installer creates this file. A damaged record cannot authorize a logout.
internal sealed class GuardState {
    internal static readonly string FileName=Path.Combine(Campus.Dir,"guard.txt");
    internal bool Enabled,Available;
    internal long Proof,Reserved;
    internal int FailStage;
    internal bool Verified {get{return Available && Proof>0;}}
    internal DateTime LastVerified {get{return Local(Proof);}}
    // Only used to display the previous 1.5.0 worker in the new viewer.
    internal DateTime LegacyNextAllowed {get{return Reserved==0?DateTime.MinValue:Local(Reserved+TimeSpan.TicksPerDay);}}
    static DateTime Local(long ticks){
        return ticks==0?DateTime.MinValue:new DateTime(ticks,DateTimeKind.Utc).ToLocalTime();
    }
    internal string Block(long now){
        if(!Available || Proof>now || Reserved>now)return "保护状态异常";
        if(!Enabled)return "保护未开启";
        if(!Verified)return "未确认凭据";
        if(Reserved!=0)return StaleSession.Held;
        return "";
    }
    internal string Encode(){
        string s=string.Format(CultureInfo.InvariantCulture,"1|{0}|{1}|{2}|{3}",Enabled?1:0,Proof,Reserved,FailStage);
        using(var sha=SHA256.Create())return s+"|"+Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(s)));
    }
    internal static GuardState Decode(string s,long now){
        var p=(s??"").Split('|');
        var g=new GuardState();
        int stage;
        long proof,stamp;
        if(p.Length!=6 || !int.TryParse(p[4],out stage) || stage<0 || stage==3 || stage>RetryState.LastStage ||
           !long.TryParse(p[2],NumberStyles.None,CultureInfo.InvariantCulture,out proof) ||
           !long.TryParse(p[3],NumberStyles.None,CultureInfo.InvariantCulture,out stamp) ||
           proof>now || stamp>now || stamp>DateTime.MaxValue.Ticks-TimeSpan.TicksPerDay)return g;
        g.FailStage=stage;g.Enabled=p[1]=="1";g.Proof=proof;g.Reserved=stamp;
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
    static bool Update(bool reserve,bool verified,int stage=-1,long release=0){
        try{
            if(!Installation.Present(FileName))return false;
            using(var file=File.Open(FileName,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)){
                if(file.Length<1 || file.Length>180)return false;
                byte[] raw=new byte[(int)file.Length];
                if(file.Read(raw,0,raw.Length)!=raw.Length)return false;
                long now=DateTime.UtcNow.Ticks;
                var g=Decode(Encoding.ASCII.GetString(raw),now);
                if(!g.Available)return false;
                // Clear only the exact reservation covered by the evidence.
                // A newer incident must survive a late or overlapping worker.
                if(release>0){
                    if(g.Reserved!=release || now-release<TimeSpan.FromSeconds(StaleSession.WindowSeconds).Ticks)return false;
                    g.Reserved=0;
                }else if(stage>=0)g.FailStage=stage;
                else if(reserve){
                    if(g.Block(now)!="")return false;
                    g.Reserved=now;
                }else{g.Proof=verified?now:0;g.FailStage=0;}
                var data=Encoding.ASCII.GetBytes(g.Encode());
                file.Position=0;file.Write(data,0,data.Length);
                file.SetLength(data.Length);file.Flush(true);
                return true;
            }
        }catch{return false;}
    }
    internal static bool Backoff(int stage){return Update(false,false,stage);}
    internal static bool Rearm(long stamp){return stamp>0 && Update(false,false,-1,stamp);}
    internal static bool Reserve(){return Update(true,false);}
    internal static bool Record(bool success){return Update(false,success);}

    // Migrate only a complete successful legacy recovery for the same
    // unchanged credential and adapter, never an ordinary "online" sample.
    internal static GuardState Legacy(bool enabled){
        var g=new GuardState{Available=true,Enabled=enabled};
        if(!enabled)return g;
        bool failed,oldFailed;
        var rows=Journal.Read(Journal.Current,out failed);
        rows.AddRange(Journal.Read(Journal.Previous,out oldFailed));
        var now=DateTime.UtcNow;
        if(failed || oldFailed || rows.Count==0){g.Reserved=now.Ticks;return g;}
        long config=Math.Max(File.GetLastWriteTimeUtc(Campus.Key).Ticks,File.GetLastWriteTimeUtc(Campus.AdapterFile).Ticks);
        bool blocked=false;
        foreach(var r in rows){
            var time=DateTime.ParseExact(r[0],Journal.Stamp,CultureInfo.InvariantCulture);
            if(TimeZoneInfo.Local.IsAmbiguousTime(time) || TimeZoneInfo.Local.IsInvalidTime(time) || time.ToUniversalTime()>now)
                return new GuardState{Available=true,Enabled=enabled,Reserved=now.Ticks};
            long t=time.ToUniversalTime().Ticks;
            if(r[10].Contains(StaleSession.Marker))g.Reserved=Math.Max(g.Reserved,t);
            if(r[1]=="23" || r[1]=="48")blocked=true;
            if(!blocked && t>config && r[1]=="1" && r[3]=="在线" && r[10].Contains(StaleSession.Marker) &&
                r[10].Contains("已尝试注销本机") && r[10].Contains("收到成功响应") && r[10].Contains("已重新认证"))
                g.Proof=Math.Max(g.Proof,t);
        }
        return g;
    }
    internal static void Stage(Installation.Changes changes,GuardState g){
        if(!g.Available)throw new InvalidDataException("保护记录异常，请检查系统时间或重新配置");
        changes.Replace(FileName,t=>File.WriteAllText(t,g.Encode(),Encoding.ASCII));
        var acl=File.GetAccessControl(FileName);
        acl.SetAccessRule(new FileSystemAccessRule(Campus.Account,FileSystemRights.Write,AccessControlType.Allow));
        File.SetAccessControl(FileName,acl);
    }
}
