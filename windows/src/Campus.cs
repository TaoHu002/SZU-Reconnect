using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Net.Sockets;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Principal;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;
using System.Drawing;
using System.Web.Script.Serialization;
using System.Threading;

[assembly: AssemblyTitle("SZU Reconnect")]
[assembly: AssemblyDescription("深圳大学校园网自动重连工具（非官方）")]
[assembly: AssemblyVersion("1.7.0.0")]
[assembly: AssemblyFileVersion("1.7.0.0")]

static partial class Campus {
    internal const string Name = "SZU-Ethernet-Reconnect";
#if UI_PREVIEW
    internal static readonly string Dir=UiTest.Sandbox;
#else
    internal static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"SZUReconnect");
#endif
    internal static readonly string Vault=Path.Combine(Dir,"Private");
    internal static string Key {get{return Maintenance.Key(Vault,Maintenance.Active(Vault));}}
    internal static readonly string State=Path.Combine(Dir,"status.txt");
    internal static readonly string Binary=Path.Combine(Dir,"SZUReconnect.exe");
    internal static readonly SecurityIdentifier Account=new SecurityIdentifier("S-1-5-19");
    internal static string AdapterFile {get{return Maintenance.Adapter(Vault,Maintenance.Active(Vault));}}
    static string selectedId;
    static NetworkProfile network;
    static bool shared {get{return network!=null&&network.Shared;}}
    static string AuthIP {get{return shared?network.Exit:ip;}}
    internal static bool Bound(Adapter nic){return network!=null&&network.Matches(nic);}
    static void SelectNetwork(NetworkProfile profile){
        network=profile;selectedId=profile.Id;transport=new PortalTransport(profile.Shared);
    }
    static string ip;
    static JavaScriptSerializer json=new JavaScriptSerializer();
    static readonly Encoding utf=Encoding.UTF8;
    internal static string GetIP(){
        var nic = Adapter.Find(selectedId);
        return Bound(nic)?nic.Address:null;
    }

    // Installation and --probe use the same read-only check. No credentials are needed.
    internal static int CheckAdapter(NetworkProfile profile){
#if UI_PREVIEW
        throw new InvalidOperationException("UI tests do not contact the campus network.");
#else
        try {
            if(profile==null)return 15;
            SelectNetwork(profile);
            int status = Probe();
            if(!shared && (status==0 || status==11))Portal();
            return status;
        } catch(NetworkMismatch){return 17;} catch { return 13; }
#endif
    }
    static PortalTransport transport=new PortalTransport();
    static string Read(string path) {
#if UI_PREVIEW
        throw new InvalidOperationException("No live requests in previews.");
#else
        return transport.Read(path,selectedId,ip,RequestBudget());
#endif
    }
    static Dictionary<string,object> Api(string op,params string[] args){
        var q=new StringBuilder("cgi-bin/"+op+"?callback=check&ip="+Uri.EscapeDataString(AuthIP)+"&_="+DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        for(int i=0;i<args.Length;i+=2)q.Append("&"+args[i]+"="+Uri.EscapeDataString(args[i+1]));
        string r=Read(q.ToString()).Trim().TrimEnd(';');
        if(!r.StartsWith("check(")||!r.EndsWith(")"))throw new IOException();
        return json.Deserialize<Dictionary<string,object>>(r.Substring(6,r.Length-7));
    }
    static string Field(Dictionary<string,object> o,string key){return o!=null && o.ContainsKey(key)?Convert.ToString(o[key]):"";}
    static string onlineUser;
    static long onlineSince;
    static int Probe(){
        onlineUser=null;onlineSince=0;
        ip=GetIP(); if(ip==null)return 10;
        if(transport.NeedsExitCheck)Portal();
        var result=Api("rad_user_info");
        string err=Field(result,"error");
        if(LoginResult.ProtectedReason(err+" "+Field(result,"error_msg")+" "+Field(result,"ecode")+" "+
            Field(result,"message")+" "+Field(result,"msg"))==LoginReply.Limited)throw new PortalHttpException(429);
        int code=PortalCode(err,Field(result,"online_ip"),AuthIP);
        if(code==0){
            onlineUser=Field(result,"user_name");
            long.TryParse(Field(result,"add_time"),out onlineSince);
        }
        return code;
    }
    internal static int PortalCode(string error,string onlineIP,string localIP){
        if(string.IsNullOrWhiteSpace(localIP))return 10;
        if(error=="ok" && onlineIP==localIP)return 0;
        // A contradictory "not online" reply is not proof of logout.
        if(error=="not_online_error" && (string.IsNullOrEmpty(onlineIP) ||
           onlineIP==localIP || onlineIP=="0.0.0.0"))return 11;
        return 12;
    }
    static string Config(string key,string page){
        return Regex.Match(page,@"\b"+key+"\\s*:\\s*\"([.0-9]+)\"").Groups[1].Value;
    }
    static string Portal(){
        var index=Read("index_1.html");
        var id=Regex.Match(index,@"srun_portal_pc\?ac_id=(\d{1,6})").Groups[1].Value;
        if(id=="")throw new IOException();
        string page=Read("srun_portal_pc?ac_id="+id+"&theme=proyx");
        string acid=Config("acid",page);
        if(!Regex.IsMatch(acid,@"^\d{1,6}$") || !page.Contains("深圳大学"))throw new IOException();
        if(!network.Confirm(ip,Config("ip",page)))throw new NetworkMismatch();
        return acid;
    }
    // Standard SZU SRun request format. Only encode this user's own login, never log requests.
    static string Hex(byte[] data){return BitConverter.ToString(data).Replace("-","").ToLowerInvariant();}
    static string Encode(string plain,string token){
        const string src="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        const string dst="LVoJPiCN2R8G90yg+hmFHuacZ1OWMnrsSTXkYpUq/3dlbfKwv6xztjI7DeBE45QA";
        byte[] data=utf.GetBytes(plain);
        int size=(data.Length+3)/4+1;
        uint[] v=new uint[size], k=new uint[4];
        Buffer.BlockCopy(data,0,v,0,data.Length);v[size-1]=(uint)data.Length;
        Buffer.BlockCopy(utf.GetBytes(token),0,k,0,16);
        unchecked{
            uint sum=0, prev=v[size-1];
            for(int round=0;round<6+52/size;round++){
                sum+=0x9e3779b9u;
                int mask=(int)(sum>>2)&3;
                for(int i=0;i<size;i++){
                    uint next=v[(i+1)%size];
                    uint inc=((prev>>5)^(next<<2))+(((next>>3)^(prev<<4))^(sum^next))+(k[(i&3)^mask]^prev);
                    prev=v[i]+=inc;
                }
            }
        }
        var enc=new byte[4*size]; Buffer.BlockCopy(v,0,enc,0,enc.Length);
        var result=new StringBuilder("{SRBX1}");
        foreach(char c in Convert.ToBase64String(enc))result.Append(c=='='?'=':dst[src.IndexOf(c)]);
        return result.ToString();
    }
    internal static string[] Fields(string user,string pass,string addr,string ac,string token){
        string digest;
        using(var h=new HMACMD5(utf.GetBytes(token)))digest=Hex(h.ComputeHash(utf.GetBytes(pass)));
        string body=json.Serialize(new {username=user,password=pass,ip=addr,acid=ac,enc_ver="srun_bx1"});
        string info=Encode(body,token);
        string signature=token+string.Join(token,new[]{user,digest,ac,addr,"200","0",info});
        using(var h=SHA1.Create())return new[]{"{MD5}"+digest,info,Hex(h.ComputeHash(utf.GetBytes(signature)))};
    }
    static string[] Unlock(){
        byte[] raw=Installation.LoadCredential();
        try {
            var pair=utf.GetString(raw).Split('\0');
            if(pair.Length!=2||pair.Any(string.IsNullOrEmpty))throw new InvalidDataException();
            return pair;
        } finally {Array.Clear(raw,0,raw.Length);}
    }
    internal static string Explain(int c){
        switch(c){
            case 0:return "认证在线，外网检测通过";
            case 1:return "已重新认证，外网检测通过";
            case 10:return "等待网卡取得地址";
            case 12:return "认证状态未知，未提交密码";
            case 13:return "暂时无法核实深大认证服务，稍后重试";
            case 14:return "认证页面或服务响应未通过检查，暂不登录";
            case 15:return "等待读取已绑定的 Wi-Fi，请检查连接和定位权限";
            case 16:return "当前网络与绑定不符，已停止本轮认证";
            case 17:return "认证出口不符，请核对连接方式并重新验证";
            case 19:return "等待首次检查";
            case 20:return "正在重新认证";
            case 21:return "重试间隔内仍会检查校园网，期满后复查再登录";
            case 22:return "登录尚未确认，稍后自动复查并按间隔重试";
            case 23:return "自动认证已暂停，请打开校园网认证页核实账号并手动登录";
            case 24:return "本机凭据不可用，请重新设置";
            case 11:return "校园网未登录";
            case 25:return "本轮网卡地址发生变化，等待下次检查";
            case 26:return "没有找到已保存的网卡配置，请重新设置";
            case 40:return "认证在线，但两项外网检测均未通过";
            case 41:return "外网域名解析失败，请检查 DNS 和 VPN";
            case 42:return "外网未通，系统路由与所选网卡不一致或不可用";
            case 43:return "外网响应异常，请核对认证页和网络";
            case 44:return "认证在线，等待确认外网";
            case 45:return "外网可用，暂时无法确认校园网认证";
            case 46:return "认证域名解析失败，稍后自动复查";
            case 47:return "检查超时，下分钟自动再试";
            case 48:return "重试状态异常，已暂停自动登录";
            case 49:return "最近一次检查未写入历史记录";
            default:return "等待任务首次检查";
        }
    }
    internal static bool ReadStatus(out int code,out DateTime when){
        var state=StateFile.Current();
        code=state==null?-1:state.Code;
        when=state==null?DateTime.MinValue:state.At;
        return state!=null;
    }
    internal static bool Installed {get{return File.Exists(Binary)&&File.Exists(State);}}
    internal const string Version="1.7.0";
    internal static string InstalledVersion(){
        try{return FileVersionInfo.GetVersionInfo(Binary).FileVersion??"";}catch{return "";}
    }
    internal static bool IsAdmin(){return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);}
    [STAThread] static int Main(string[] args){
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        ServicePointManager.DnsRefreshTimeout=0;
        if(args.Length==1 && args[0]=="--tick"){
            try{using(Maintenance.Worker(Dir))return RunTick();}
            catch(IOException){return 31;}
            catch(UnauthorizedAccessException){return 31;}
        }
        if(args.Length==1 && args[0]=="--upgrade")return Upgrade.Apply();
        if((args.Length==1 && args[0]=="--history") || (args.Length==0 && Installed)){
            Application.EnableVisualStyles();Ui.LoadAppearance();
            Application.Run(new HistoryView(null));return 0;
        }
        if(args.Length==1 && args[0]=="--probe"){
            try {
                var choices = Adapter.Available();
                if(choices.Length == 0 || choices[0].IsVirtual) return 10;
                return CheckAdapter(NetworkProfile.Select(choices[0],false));
            } catch(NetworkMismatch){return 17;} catch { return 13; }
        }
        if(args.Length!=0 && !(args.Length==1 && args[0]=="--settings"))return 64;
        Application.EnableVisualStyles();Ui.LoadAppearance();
        if(!IsAdmin()){
            try{Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--settings"){UseShellExecute=true,Verb="runas"});}catch{}
            return 0;
        }
        if(!Installation.MatchingVersion()){
            MessageBox.Show("此设置程序与已安装的后台版本不一致。请打开已安装的程序修改设置，或先在概览中单独升级后台。","版本不一致",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 4;
        }
        Application.Run(new Setup());
        return 0;
    }
}
