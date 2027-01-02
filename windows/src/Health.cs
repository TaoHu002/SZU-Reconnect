using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

// All external requests are anonymous. Never pass a portal URL, an account
// identifier, a cookie or a server response to the connectivity checks or log.
internal sealed class Health {
    internal const string Skip="未测", Good="通过", DnsError="DNS 失败", Timeout="超时";
    internal string Portal="未测", A=Skip, B=Skip, Vpn="未知", Proxy="未知", UU="未知", Route="未测";
    internal string Action="";
    internal bool DualTimeout,Rechecked;
    internal bool Internet { get {return A==Good || B==Good;} }
    internal bool Offline { get {return A!=Skip && B!=Skip && !Internet;} }
    // Established TCP rows can survive an outage. Log only the service state
    // unless a recent matching network check also found a usable connection.
    internal string UUForLog {get{return UU=="已有连接" && (Portal!="在线" || !Internet)?"服务运行":UU;}}
    internal void ResetChecks(){A=B=Route=Skip;}
    internal void Note(string text){ Action=Action.Length==0?text:Action+"，"+text; }
    internal static string Result(int code){
        switch(code){
            case 0:return "网络正常";
            case 1:return "重连成功";
            case 10:return "网卡未就绪";
            case 15:return "等待 Wi-Fi";
            case 16:return "网络已变化";
            case 17:return "出口不匹配";
            case 11:return "未认证";
            case 12:return "认证状态未知";
            case 13:return "认证访问异常";
            case 14:return "认证条件未确认";
            case 19:return "等待检查";
            case 20:return "正在重连";
            case 21:return "等待重试";
            case 22:return "重连失败";
            case 23:return "暂停认证";
            case 24:return "凭据异常";
            case 25:return "网卡已变化";
            case 26:return "配置缺失";
            case 40:return "外网未通";
            case 41:return "DNS 异常";
            case 42:return "路由异常";
            case 43:return "外网验证异常";
            case 44:return "外网未确认";
            case 45:return "认证未知 · 外网通";
            case 46:return "认证解析失败";
            case 47:return "检查超时";
            case 48:return "状态文件异常";
            case 49:return "记录写入异常";
            case Journal.Reservation:return "重登预留中";
            default:return "检查异常";
        }
    }
    internal int OnlineCode(bool relogged){
        if(Internet)return relogged?1:0;
        if(!Offline)return 44;
        if(A.StartsWith("DNS",StringComparison.Ordinal) && B.StartsWith("DNS",StringComparison.Ordinal))return 41;
        if(Route=="其他网卡"||Route=="无路由"||Route=="路径不同")return 42;
        if(A=="响应超时"||B=="响应超时"||A=="TLS 异常"||B=="TLS 异常"||A=="响应异常"||B=="响应异常")return 43;
        return 40;
    }
    internal int UnknownCode(int code){
        if(Internet)return 45;
        return Portal==DnsError?46:code;
    }
    internal static string AuthText(int code){
        switch(code){
            case 0:return "在线";
            case 10:return "无网卡";
            case 11:return "未登录";
            case 12:return "未确认";
            default:return "访问失败";
        }
    }
    internal static string Failure(Exception e){
        var web=e as WebException;
        if(web!=null){
            switch(web.Status){
                case WebExceptionStatus.NameResolutionFailure:return DnsError;
                case WebExceptionStatus.Timeout:return Timeout;
                case WebExceptionStatus.SecureChannelFailure:
                case WebExceptionStatus.TrustFailure:return "TLS 异常";
                case WebExceptionStatus.ProtocolError:return "响应异常";
            }
        }
        if(e is System.TimeoutException)return Timeout;
        if(e is AuthenticationException)return "TLS 异常";
        var so=e as SocketException;
        if(so!=null){
            if(so.SocketErrorCode==SocketError.TimedOut)return Timeout;
            if(so.SocketErrorCode==SocketError.NoBufferSpaceAvailable)return "网络资源不足";
            if(so.SocketErrorCode==SocketError.AccessDenied)return "连接被限制";
            if(so.SocketErrorCode==SocketError.NetworkUnreachable || so.SocketErrorCode==SocketError.HostUnreachable)return "路径不可达";
            if(so.SocketErrorCode==SocketError.HostNotFound || so.SocketErrorCode==SocketError.NoData ||
               so.SocketErrorCode==SocketError.TryAgain)return DnsError;
        }
        return e.InnerException==null?"连接失败":Failure(e.InnerException);
    }

    [DllImport("iphlpapi.dll")]
    static extern int GetBestInterface(uint destination,out uint index);
    [DllImport("dnsapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int DnsQuery_W(string host,ushort type,uint flags,IntPtr servers,out IntPtr records,IntPtr reserved);
    [DllImport("dnsapi.dll",ExactSpelling=true)]
    internal static extern void DnsRecordListFree(IntPtr records,int freeType);

    // Ask only the configured Windows resolver to re-query an A record.
    // Do not replace system DNS, flush unrelated names, or trust a hardcoded IP.
    // The fixed DNS_RECORDW header ends at the Data union.
    [StructLayout(LayoutKind.Sequential)]
    struct DnsHeader {
        public IntPtr Next,Name;
        public ushort Type,Size;
        public uint Flags,Ttl,Reserved;
    }
    internal static IPAddress[] Resolve4(string host,bool fresh){
        IntPtr records=IntPtr.Zero;
        try{
            int status=DnsQuery_W(host,1,fresh?8u:0u,IntPtr.Zero,out records,IntPtr.Zero);
            return status==0?ReadARecords(records):new IPAddress[0];
        }finally{if(records!=IntPtr.Zero)DnsRecordListFree(records,1);}
    }
    // Caller owns the DNS_RECORD list, both for DnsQuery_W and DnsQueryEx.
    internal static IPAddress[] ReadARecords(IntPtr records){
        var addresses=new List<IPAddress>();
        int size=Marshal.SizeOf(typeof(DnsHeader));
        IntPtr item=records;
        for(int i=0;item!=IntPtr.Zero && i<128;i++){
            var header=(DnsHeader)Marshal.PtrToStructure(item,typeof(DnsHeader));
            if(header.Type==1 && header.Size==4 && (header.Flags&3)==1){
                byte[] bytes=new byte[4];Marshal.Copy(IntPtr.Add(item,size),bytes,0,4);
                var address=new IPAddress(bytes);
                if(!addresses.Contains(address))addresses.Add(address);
            }
            item=header.Next;
        }
        return addresses.ToArray();
    }
    static bool Refresh(string host){
        try{return Resolve4(host,true).Any(a=>Adapter.UsableV4(a) && !PortalTransport.FakeIp(a));}catch{return false;}
    }
    bool refreshExternal;
    internal void RetryDns(bool portal){
        refreshExternal=true;
        if(!portal)return;
        var query=Task.Run(()=>Refresh("net.szu.edu.cn"));
        Note(query.Wait(2400) && query.Result?"认证 DNS 复查通过":"认证 DNS 复查未通过");
    }

    const string First="connectivitycheck.platform.hicloud.com";
    const string Second="www.apple.com";
    internal static bool Matches(bool first,string response){
        if(string.IsNullOrEmpty(response))return false;
        int separator=response.IndexOf("\r\n\r\n",StringComparison.Ordinal);
        if(separator<0)return false;
        if(first)return response.StartsWith("HTTP/1.1 204 ",StringComparison.Ordinal) ||
                         response.StartsWith("HTTP/1.0 204 ",StringComparison.Ordinal);
        return (response.StartsWith("HTTP/1.1 200 ",StringComparison.Ordinal) ||
                response.StartsWith("HTTP/1.0 200 ",StringComparison.Ordinal)) &&
                response.Substring(separator+4).IndexOf("<body>Success</body>",StringComparison.OrdinalIgnoreCase)>=0;
    }
    internal sealed class Answer {
        internal volatile string Status="DNS 超时", Route=Skip;
        internal void Add(string status,string route){
            if(Status==Good)return;
            if(status==Good){Route=route;Status=status;return;}
            Route=Route==Skip?route:Route==route?route:"路径不同";
            if(Status=="DNS 超时" || Status==Timeout || status=="TLS 异常")Status=status;
        }
    }
    internal static string PathTo(IPAddress addr,int localIndex){
        try{
            uint index;
            if(GetBestInterface(BitConverter.ToUInt32(addr.GetAddressBytes(),0),out index)!=0)return "无路由";
            if(localIndex>0)return index==localIndex?"所选网卡":"其他网卡";
        }catch{}
        return "未知";
    }
    // A late DNS result must never start a new socket after this check ends.
    // All addresses share the same deadline. Abort pending connect/TLS/read
    // operations on expiry; never change OS DNS, proxy or route settings.
    const int ProbeBudget=6100;
    internal static IPAddress[] Targets(IEnumerable<IPAddress> candidates){
        return (candidates??Enumerable.Empty<IPAddress>()).Where(Adapter.UsableV4).Distinct().Take(2).ToArray();
    }
    // Conservative evidence filter for public probes and UU peers only.
    // Campus addresses and the local NIC may legitimately be private.
    internal static bool PublicPeer(IPAddress address){
        if(address==null)return false;
        if(address.IsIPv4MappedToIPv6)address=address.MapToIPv4();
        var b=address.GetAddressBytes();
        if(address.AddressFamily==AddressFamily.InterNetworkV6){
            return (b[0]&0xe0)==0x20 &&
                !(b[0]==0x20 && b[1]==1 && (b[2]<2 || (b[2]==0x0d && b[3]==0xb8))) &&
                !(b[0]==0x3f && b[1]==0xff && b[2]<16);
        }
        return Adapter.UsableV4(address) && b[0]!=10 &&
            !(b[0]==100 && b[1]>=64 && b[1]<=127) &&
            !(b[0]==172 && b[1]>=16 && b[1]<=31) &&
            !(b[0]==192 && (b[1]==168 || (b[1]==0 && (b[2]==0 || b[2]==2)))) &&
            !PortalTransport.FakeIp(address) && !(b[0]==198 && b[1]==51 && b[2]==100) &&
            !(b[0]==203 && b[1]==0 && b[2]==113);
    }
    static void Probe(Answer answer,bool first,string ip,int index,bool fresh,
                      Stopwatch clock,CancellationToken cancel){
        string host=first?First:Second;
        string path=first?"/generate_204":"/library/test/success.html";
        try{
            if(cancel.IsCancellationRequested||clock.ElapsedMilliseconds>=ProbeBudget)return;
            var addresses=Resolve4(host,fresh);
            if(cancel.IsCancellationRequested||clock.ElapsedMilliseconds>=ProbeBudget)return;
            if(addresses.Length==0){answer.Status=DnsError;return;}
            var targets=Targets(addresses.Where(PublicPeer));
            if(targets.Length==0){
                // A local proxy or VPN can return synthetic addresses. Keep
                // the resolver/route hint, but never contact such an endpoint.
                answer.Route=PathTo(addresses[0],index);
                answer.Status="DNS 异常";return;
            }
            // Publish a timeout only after every selected address completed.
            // A canceled, partial round has no evidentiary value for logout.
            var combined=new Answer();
            if(addresses.Any(x=>!PublicPeer(x)))combined.Add("DNS 异常",Skip);
            foreach(var target in targets){
                int remaining=ProbeBudget-(int)clock.ElapsedMilliseconds;
                if(cancel.IsCancellationRequested || remaining<150)return;
                string route=PathTo(target,index);
                string status;
                try{status=Fetch(ip,target,host,path,first,cancel,clock);}
                catch(Exception e){status=Failure(e);}
                if(cancel.IsCancellationRequested || clock.ElapsedMilliseconds>=ProbeBudget)return;
                if(route!=PathTo(target,index))route="路径不同";
                combined.Add(status,route);
                if(combined.Status==Good)break;
            }
            answer.Route=combined.Route;
            answer.Status=combined.Status;
        }catch(Exception e){if(!cancel.IsCancellationRequested)answer.Status=Failure(e);}
    }
    static string Fetch(string ip,IPAddress target,string host,string path,bool first,
                        CancellationToken cancel,Stopwatch clock){
        using(var tcp=new TcpClient(new IPEndPoint(IPAddress.Parse(ip),0))){
            var socket=tcp.Client;
            using(cancel.Register(delegate{try{socket.Close(0);}catch{}})){
                int remaining=ProbeBudget-(int)clock.ElapsedMilliseconds;
                if(cancel.IsCancellationRequested || remaining<=0)return Timeout;
                tcp.SendTimeout=tcp.ReceiveTimeout=Math.Min(2600,remaining);
                var ar=tcp.BeginConnect(target,443,null,null);
                using(var wait=ar.AsyncWaitHandle){if(!wait.WaitOne(Math.Min(2200,remaining)))return Timeout;}
                tcp.EndConnect(ar);
                // A completed TCP handshake is evidence of connectivity even
                // when HTTPS subsequently times out. Never count it as silence.
                try{
                    if(cancel.IsCancellationRequested || clock.ElapsedMilliseconds>=ProbeBudget)return "响应超时";
                    using(var ssl=new SslStream(tcp.GetStream(),false)){
                        ssl.ReadTimeout=ssl.WriteTimeout=Math.Min(2600,remaining);
                        ssl.AuthenticateAsClient(host,null,SslProtocols.Tls12,ServicePointManager.CheckCertificateRevocationList);
                        if(cancel.IsCancellationRequested || clock.ElapsedMilliseconds>=ProbeBudget)return "响应超时";
                        byte[] req=Encoding.ASCII.GetBytes("GET "+path+" HTTP/1.1\r\nHost: "+host+
                            "\r\nUser-Agent: SZUReconnect/"+typeof(Health).Assembly.GetName().Version.ToString(2)+
                            "\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n");
                        ssl.Write(req,0,req.Length);
                        byte[] bytes=new byte[8192];int used=0;
                        while(used<bytes.Length){
                            if(cancel.IsCancellationRequested || clock.ElapsedMilliseconds>=ProbeBudget)return "响应超时";
                            int n=ssl.Read(bytes,used,bytes.Length-used);
                            if(n==0)break;
                            used+=n;
                            var data=Encoding.ASCII.GetString(bytes,0,used);
                            if(Matches(first,data))return Good;
                            if(first && data.Contains("\r\n\r\n"))break;
                        }
                        return "响应异常";
                    }
                }catch(Exception e){if(Failure(e)==Timeout)return "响应超时";throw;}
            }
        }
    }
    internal void Check(string ip,int index){
        ResetChecks();
        if(string.IsNullOrEmpty(ip))return;
        var a=new Answer();var b=new Answer();
        bool fresh=refreshExternal;
        var clock=Stopwatch.StartNew();
        using(var stop=new CancellationTokenSource()){
            var cancel=stop.Token;
            var t1=Task.Run(()=>Probe(a,true,ip,index,fresh,clock,cancel));
            var t2=Task.Run(()=>Probe(b,false,ip,index,fresh,clock,cancel));
            bool complete=false;
            try{
                complete=Task.WaitAll(new Task[]{t1,t2},Math.Max(0,ProbeBudget-(int)clock.ElapsedMilliseconds));
            }finally{stop.Cancel();}
            A=complete || t1.IsCompleted?a.Status:"探测未完成";
            B=complete || t2.IsCompleted?b.Status:"探测未完成";
        }
        Route=a.Route==Skip?b.Route:b.Route==Skip||b.Route==a.Route?a.Route:"路径不同";
    }
    internal static string UserProxy(){
        try{
            using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings")){
                if(k==null)return "未知";
                if(Convert.ToInt32(k.GetValue("ProxyEnable",0))!=0)return "代理已设置";
                if(!string.IsNullOrEmpty(k.GetValue("AutoConfigURL","") as string))return "已配置 PAC";
                return "未设手动代理";
            }
        }catch{return "未知";}
    }
    internal void Inspect(){
        // The service does not access interactive users' registry hives. Only
        // observe app/adapter presence; these are hints, not a routing verdict.
        try{
            bool vpn=false, proxy=false;var workers=new HashSet<int>();
            foreach(var p in Process.GetProcesses()){
                using(p)try{
                    switch(p.ProcessName.ToLowerInvariant()){
                        case "easyconnect":case "openvpn":case "wireguard":case "vpnui":
                            vpn=true;break;
                        case "flclash":case "flclashcore":case "clash for windows":case "clash-win64":
                        case "clash-verge":case "mihomo":case "v2rayn":case "sing-box":proxy=true;break;
                        case "gameviewerserver":workers.Add(p.Id);break;
                    }
                }catch{}
            }
            Proxy=proxy?"发现进程":"未见";
            Vpn=vpn?"发现进程":"未见";
            var local=new HashSet<IPAddress>();
            try{
                foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
                    if(nic.OperationalStatus!=OperationalStatus.Up)continue;
                    try{foreach(var u in nic.GetIPProperties().UnicastAddresses)local.Add(u.Address);}
                    catch(NetworkInformationException){}catch(NotSupportedException){}
                    string desc=(nic.Description+" "+nic.Name).ToLowerInvariant();
                    if(nic.NetworkInterfaceType==NetworkInterfaceType.Ppp ||
                      new[]{"vpn","sangfor","wintun","wireguard","tap-windows","clash","tun2socks","mihomo","sing-box","tailscale"}.Any(desc.Contains)){
                        Vpn="虚拟网卡开";
                    }
                }
            }catch{}
            try{
                using(var svc=new ServiceController("GameViewerService")){
                    if(svc.Status==ServiceControllerStatus.Running)
                        UU=workers.Count==0?"服务运行":UuConnections(workers,local);
                    else UU=svc.Status==ServiceControllerStatus.Stopped?"服务停止":"服务切换";
                }
            }catch(InvalidOperationException ex){
                var win=ex.InnerException as System.ComponentModel.Win32Exception;
                UU=win!=null && win.NativeErrorCode==1060?"未安装":"未知";
            }
        }catch{}
    }

    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedTcpTable(IntPtr table,ref int bytes,bool order,int family,int kind,uint reserved);
    // Read only the two documented MIB_*ROW_OWNER_PID layouts for active
    // connections. Dual-mode UU sockets often appear in the IPv6 table.
    static string UuConnections(HashSet<int> workers,HashSet<IPAddress> local){
        bool? ip4=Connected(workers,local,false);
        if(ip4==true)return "已有连接";
        bool? ip6=Connected(workers,local,true);
        if(ip6==true)return "已有连接";
        return ip4==false && ip6==false?"未见 TCP":"服务运行";
    }
    static bool? Connected(HashSet<int> workers,HashSet<IPAddress> local,bool v6){
        IntPtr table=IntPtr.Zero;
        try{
            int bytes=0,family=v6?23:2,size=v6?56:24;
            if(GetExtendedTcpTable(IntPtr.Zero,ref bytes,false,family,4,0)!=122 || bytes<4 || bytes>16777216)
                return null;
            table=Marshal.AllocHGlobal(bytes);
            if(GetExtendedTcpTable(table,ref bytes,false,family,4,0)!=0)return null;
            int n=Marshal.ReadInt32(table);
            if(n<0||n>(bytes-4)/size)return null;
            for(int i=0;i<n;i++){
                int row=4+i*size;
                if(Marshal.ReadInt32(table,row+(v6?48:0))!=5 ||
                   !workers.Contains(Marshal.ReadInt32(table,row+size-4)))continue;
                var buffer=new byte[v6?16:4];
                Marshal.Copy(IntPtr.Add(table,row+(v6?24:12)),buffer,0,buffer.Length);
                var remote=new IPAddress(buffer);
                if(v6 && remote.IsIPv4MappedToIPv6)remote=remote.MapToIPv4();
                if(!local.Contains(remote) && PublicPeer(remote))return true;
            }
            return false;
        }catch{return null;}
        finally{if(table!=IntPtr.Zero)Marshal.FreeHGlobal(table);}
    }
}
