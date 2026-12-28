using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

// Preserve the four-field on-disk format used since 1.1. The worker can only
// update pre-created files. In particular it cannot create a temporary file
// next to the installed executable or grant itself additional permissions.
internal sealed class StateFile {
    internal readonly DateTime At;
    internal readonly int Code,Attempts;
    internal readonly long Last;
    internal bool Paused{get{return Attempts==RetryState.Manual;}}
    static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);

    StateFile(DateTime at,int code,RetryState retry){
        At=at;Code=code;Attempts=retry.Attempts;Last=retry.Last;
    }
    internal static StateFile Parse(string line){
        var retry=new RetryState();
        if(!retry.Load(line))return null;
        var fields=line.Split('|');
        return new StateFile(DateTime.ParseExact(fields[0],Journal.Stamp,CultureInfo.InvariantCulture),
            int.Parse(fields[1],CultureInfo.InvariantCulture),retry);
    }
    internal static string Read(string path){
        using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(stream.Length==0 || stream.Length>256)return "";
            using(var reader=new StreamReader(stream,Utf,true,256)){
                try{
                    var chars=new char[257];
                    int count=reader.ReadBlock(chars,0,chars.Length);
                    return count>256?"":new string(chars,0,count).Trim();
                }catch(DecoderFallbackException){return "";}
            }
        }
    }
    internal static string ReadForWorker(string path){
        // An exclusively locked file must never be interpreted as an empty,
        // unthrottled state. Let the next scheduled tick retry a busy file.
        for(int attempt=0;;attempt++){
            try{return Read(path);}
            catch(IOException){if(attempt>=3)throw;Thread.Sleep(75);}
        }
    }
    internal static StateFile Current(){
        try{return Parse(Read(Campus.State));}
        catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
    }
    internal static void Write(string path,string line,bool durable){
        if(Parse(line)==null)throw new InvalidDataException();
        byte[] bytes=Utf.GetBytes(line);
        for(int attempt=0;;attempt++){
            try {
                // Open rather than create/truncate. Flush counted attempts
                // before authenticating. Any damaged line fails closed.
                using(var stream=File.Open(path,FileMode.Open,FileAccess.Write,FileShare.Read)){
                    stream.Write(bytes,0,bytes.Length);
                    stream.SetLength(bytes.Length);
                    stream.Flush(durable);
                }
                return;
            }catch(IOException){if(attempt>=3)throw;Thread.Sleep(75);}
        }
    }
    internal bool Stale(DateTime now){return now-At>TimeSpan.FromMinutes(3);}
    internal bool Ahead(DateTime now){return At-now>TimeSpan.FromMinutes(1);}
    internal bool Matches(string[] row){
        return row!=null && row.Length==Journal.Columns &&
            row[0]==At.ToString(Journal.Stamp,CultureInfo.InvariantCulture) &&
            row[1]==Code.ToString(CultureInfo.InvariantCulture);
    }
    internal string RetryNote(DateTime utc,bool legacy=false){
        if(Attempts==0)return "";
        if(Code==20)return "正在"+(Attempts==RetryState.LastStage?"低频重试":"进行第 "+RetryState.Ordinal(Attempts)+" 次认证");
        if(Paused)return "自动提交已暂停，请手动登录或更新配置";
        if(Last-utc.Ticks>TimeSpan.FromMinutes(1).Ticks)return "重试时间异常，请核对系统时钟";
        long remaining=Last-utc.Ticks+TimeSpan.FromMinutes(legacy?5:RetryState.Interval(Attempts)).Ticks;
        if(remaining<=0)return "等待下一轮确认";
        string delay=remaining<=TimeSpan.FromMinutes(5).Ticks?
            (int)Math.Ceiling(TimeSpan.FromTicks(remaining).TotalSeconds)+" 秒":
            (int)Math.Ceiling(TimeSpan.FromTicks(remaining).TotalMinutes)+" 分钟";
        return "约 "+delay+" 后可重试，持续检测中";
    }
}
