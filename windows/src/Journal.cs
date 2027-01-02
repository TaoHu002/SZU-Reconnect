using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Text;
using System.Globalization;

internal static class Journal {
    internal static readonly string Current=Path.Combine(Campus.Dir,"history.log");
    internal static readonly string Previous=Path.Combine(Campus.Dir,"history.prev.log");
    internal static readonly string[] Files={Current,Previous};
    internal const int Limit=1024*1024;
    internal const int Columns=12;
    internal const int Reservation=50; // Journal only. Not a completed tick or retry status.
    internal const string Stamp="yyyy-MM-dd HH:mm:ss";
    static readonly UTF8Encoding Utf=new UTF8Encoding(false);
    internal static string Now(){return DateTime.Now.ToString(Stamp,CultureInfo.InvariantCulture);}

    // Only an administrator provisions the two regular files. Local Service
    // can update them but cannot create executable files or replace the app.
    internal static void Prepare(){
        foreach(string path in Files){
            if(!File.Exists(path))using(File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            var acl=File.GetAccessControl(path);
            acl.SetAccessRule(new FileSystemAccessRule(Campus.Account,FileSystemRights.Write,AccessControlType.Allow));
            File.SetAccessControl(path,acl);
        }
    }
    internal static string Line(Health h,int code,string stamp,long ms){
        // No name, address, DNS answer, proxy endpoint, process ID, arguments,
        // exception message, raw server reply or request data in this format.
        return string.Join("\t",stamp,code.ToString(CultureInfo.InvariantCulture),Health.Result(code),h.Portal,h.A,h.B,
            h.UUForLog,h.Vpn,h.Proxy,h.Route,h.Action.Length==0?"常规检查":h.Action,ms.ToString(CultureInfo.InvariantCulture)+" ms");
    }
    internal static bool TryWrite(Health h,int code,string stamp,long ms){
        string line=Line(h,code,stamp,ms);
        for(int attempt=0;attempt<3;attempt++){
            try{Append(Current,Previous,line,Limit);return true;}
            catch(IOException e){
                // Retry sharing violations only. Never duplicate a partially written row.
                if((e.HResult&0xffff)!=32 && (e.HResult&0xffff)!=33)return false;
                System.Threading.Thread.Sleep(65);
            }catch(UnauthorizedAccessException){return false;}
        }
        return false;
    }
    internal static void Append(string current,string previous,string line,int limit){
        byte[] row=Utf.GetBytes(line+"\r\n");
        if(row.Length>limit)throw new InvalidDataException();
        using(var file=File.Open(current,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)){
            bool partial=file.Length>0;
            if(partial){
                file.Position=file.Length-1;
                partial=file.ReadByte()!=10;
                file.Position=0;
            }
            if(file.Length+row.Length+(partial?1:0)>limit){
                using(var old=File.Open(previous,FileMode.Open,FileAccess.Write,FileShare.Read)){
                    old.SetLength(0);
                    if(file.Length<=limit)file.CopyTo(old);
                }
                file.SetLength(0);partial=false;
            }
            file.Seek(0,SeekOrigin.End);
            if(partial)file.WriteByte(10);
            file.Write(row,0,row.Length);
            if(line.Contains(StaleSession.Marker))file.Flush(true);
        }
    }
    internal static List<string[]> Read(string file){
        bool unavailable;
        return Read(file,out unavailable);
    }
    internal static List<string[]> Read(string file,out bool unavailable){
        unavailable=false;
        var list=new List<string[]>();
        try{
            using(var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(stream.Length>Limit){unavailable=true;return list;}
                using(var reader=new StreamReader(stream,Utf)){
                    string line;
                    while((line=reader.ReadLine())!=null){
                        if(line.Length>700)continue;
                        var parts=line.Split('\t');
                        if(Valid(parts))list.Add(parts);
                    }
                }
            }
        }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        catch(IOException){unavailable=true;}catch(UnauthorizedAccessException){unavailable=true;}
        list.Reverse();
        return list;
    }
    internal static bool Valid(string[] parts){
        int code,ms;DateTime at;
        if(parts==null || parts.Length!=Columns || parts.Any(string.IsNullOrEmpty))return false;
        if(!DateTime.TryParseExact(parts[0],Stamp,CultureInfo.InvariantCulture,DateTimeStyles.None,out at) ||
           !int.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out code) ||
           (!RetryState.Known(code) && code!=Reservation) || parts[1]!=code.ToString(CultureInfo.InvariantCulture))return false;
        var elapsed=parts[11];
        if(elapsed.Length>13 || !elapsed.EndsWith(" ms",StringComparison.Ordinal) ||
           !int.TryParse(elapsed.Substring(0,elapsed.Length-3),NumberStyles.None,CultureInfo.InvariantCulture,out ms))
            return false;
        for(int i=2;i<10;i++)if(parts[i].Length>40)return false;
        foreach(string field in parts)foreach(char c in field)if(char.IsControl(c) || c=='\uFFFD')return false;
        return true;
    }
    internal static int Severity(string[] row){
        int code;
        if(row==null || row.Length!=Columns || !int.TryParse(row[1],out code))return 2;
        if(code==19 || code==20 || code==Reservation)return 0;
        if(code==45)return 1;
        if(code!=0 && code!=1)return 2;
        if(row[4]!=Health.Good && row[5]!=Health.Good)return 2;
        return Warning(row)?1:0;
    }
    internal static bool Warning(string[] row){
        if(row==null || row.Length!=Columns)return true;
        if(row[1]=="19" || row[1]=="20")return false;
        return (row[1]!="0" && row[1]!="1")||row[4]!=Health.Good||row[5]!=Health.Good||
               row[6]=="服务停止" || row[6]=="未见 TCP" || row[6]=="服务切换" || row[9]=="其他网卡" || row[9]=="路径不同" || row[9]=="无路由";
    }
}
