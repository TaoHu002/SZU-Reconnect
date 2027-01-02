using System;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// No URL, headers, account, response text or server address in exceptions.
internal sealed class PortalHttpException : IOException {
    internal readonly int StatusCode;
    internal PortalHttpException(int code):base("Portal HTTP error"){StatusCode=code;}
}

// One short-lived worker, one selected adapter. Only anonymous status or a shared
// portal bootstrap may select another address. The portal, challenge and login all use
// the same verified endpoint. No retries of a request carrying account data.
internal sealed class PortalTransport {
    const string Host="net.szu.edu.cn";
    const SocketOptionName UnicastInterface=(SocketOptionName)31; // IP_UNICAST_IF
    string card,local;
    int index;
    IPAddress endpoint;
    Stopwatch age;
    enum Phase { Start, Index, Page, Rechecked, Challenge, SharedConfirmed }
    readonly bool router;
    internal PortalTransport(bool shared=false){router=shared;}
    internal bool NeedsExitCheck {get{return router&&phase!=Phase.Challenge&&phase!=Phase.Page;}}
    Phase phase;
    internal bool DefaultRouteDiffers {get;private set;}
    internal bool UsedAdapterDns {get;private set;}
    internal bool FilteredFakeIp {get;private set;}
    // Monotonic within this single-threaded worker. After entering Write,
    // a failed or canceled request may already have reached the server.
    internal long WriteSequence {get;private set;}

    // Ask Windows to resolve the one campus name on this interface. The
    // resolver selects the configured servers and enforces system policy.
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct DnsRequest {
        public uint Version;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        public ushort Type;
        public ulong Options;
        public IntPtr Servers;
        public uint InterfaceIndex;
        public IntPtr Callback,Context;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct DnsResult {
        public uint Version,Status;
        public ulong Options;
        public IntPtr Records,Reserved;
    }
    [DllImport("dnsapi.dll",ExactSpelling=true)]
    static extern int DnsQueryEx([In] ref DnsRequest request,ref DnsResult result,IntPtr cancel);
    static IPAddress[] ResolveOnAdapter(int nic){
        if(nic<=0)return new IPAddress[0];
        // Bypass stale cache, no NetBIOS, no multicast, fully qualified name.
        var query=new DnsRequest{Version=1,Name=Host,Type=1,InterfaceIndex=(uint)nic,Options=8|128|2048|4096};
        var result=new DnsResult{Version=1};
        try{
            if(DnsQueryEx(ref query,ref result,IntPtr.Zero)!=0 || result.Status!=0)return new IPAddress[0];
            return Health.ReadARecords(result.Records);
        }finally{if(result.Records!=IntPtr.Zero)Health.DnsRecordListFree(result.Records,1);}
    }
    static IPAddress[] Resolve(int nic,int timeout){
        // Synchronous Windows DNS may finish late. Its only output is a list
        // of IPs. It cannot start a connection after the caller has moved on.
        var lookup=Task.Run(delegate{
            try{return nic==0?Health.Resolve4(Host,false):ResolveOnAdapter(nic);}
            catch{return new IPAddress[0];}
        });
        return lookup.Wait(timeout)?lookup.Result:new IPAddress[0];
    }
    internal static bool FakeIp(IPAddress address){
        if(address==null || address.AddressFamily!=AddressFamily.InterNetwork)return false;
        byte[] b=address.GetAddressBytes();
        return b[0]==198 && (b[1]==18 || b[1]==19); // reserved for benchmarking, common TUN mapping
    }
    static bool ValidPath(string path){
        if(string.IsNullOrEmpty(path)||path.Length>16384 || path.Any(c=>c<33 || c>126 || c=='#' || c=='\\'))return false;
        return path=="index_1.html" || path.StartsWith("srun_portal_pc?",StringComparison.Ordinal) ||
            path.StartsWith("cgi-bin/rad_user_info?",StringComparison.Ordinal) ||
            path.StartsWith("cgi-bin/get_challenge?",StringComparison.Ordinal) ||
            path.StartsWith("cgi-bin/srun_portal?",StringComparison.Ordinal);
    }

    internal string Read(string path,string id,string ip,int budget){
        var watch=Stopwatch.StartNew();
        var nic=Adapter.Find(id);
        if(nic==null || nic.Address!=ip)throw new IOException();
        return Execute(path,id,ip,nic.Index,budget-(int)watch.ElapsedMilliseconds,Resolve,
            (target,ms)=>{
                // This is a diagnostic of the OS default, not the route of the bound socket.
                var cost=Stopwatch.StartNew();
                string route=Health.PathTo(target,nic.Index);
                if(route=="其他网卡" || route=="无路由")DefaultRouteDiffers=true;
                int left=ms-(int)cost.ElapsedMilliseconds;
                if(left<=0)throw new TimeoutException();
                return Fetch(path,id,ip,nic.Index,target,left);
            });
    }
    // Injection boundary for deterministic tests using only synthetic endpoints.
    internal string Execute(string path,string id,string ip,int nic,int budget,
                             Func<int,int,IPAddress[]> resolve,Func<IPAddress,int,string> fetch){
        var watch=Stopwatch.StartNew();
        IPAddress source;
        if(!ValidPath(path)||string.IsNullOrEmpty(id)||nic<=0||
            !IPAddress.TryParse(ip,out source)||!Adapter.UsableV4(source))throw new IOException();
        if(budget<200)throw new TimeoutException();
        if(id!=card || local!=ip || index!=nic || age==null || age.ElapsedMilliseconds>=55000){
            endpoint=null;card=id;local=ip;index=nic;age=Stopwatch.StartNew();
            phase=Phase.Start;
            DefaultRouteDiffers=UsedAdapterDns=FilteredFakeIp=false;
        }
        // Consume the previous phase BEFORE writing. Even a lost response
        // cannot authorize a second submission or reuse of a challenge.
        Phase previous=phase;
        phase=Phase.Start;
        bool probe=path.StartsWith("cgi-bin/rad_user_info?",StringComparison.Ordinal);
        bool bootstrap=router&&path=="index_1.html"&&endpoint==null;
        if(router&&probe&&previous==Phase.Challenge){
            // This is the one late status read. Pin it to the same server.
            // Failure consumes the challenge and cannot trigger DNS failover.
            if(endpoint==null)throw new IOException();
            int available=budget-(int)watch.ElapsedMilliseconds;
            if(available<200)throw new TimeoutException();
            string response=fetch(endpoint,available);
            phase=Phase.SharedConfirmed;return response;
        }
        if(!probe&&!bootstrap){
            if(endpoint==null)throw new IOException();
            Phase next;
            if(path=="index_1.html")next=Phase.Index;
            else if(previous==Phase.Index && path.StartsWith("srun_portal_pc?",StringComparison.Ordinal))next=Phase.Page;
            else if(previous==Phase.Rechecked && path.StartsWith("cgi-bin/get_challenge?",StringComparison.Ordinal))next=Phase.Challenge;
            else if(router&&previous==Phase.SharedConfirmed&&path.StartsWith("cgi-bin/srun_portal?",StringComparison.Ordinal)
                    && Regex.IsMatch(path,@"[?&]action=login(&|$)")&&!path.Contains("action=logout"))next=Phase.Start;
            else if(!router&&previous==Phase.Challenge && path.StartsWith("cgi-bin/srun_portal?",StringComparison.Ordinal)
                    && Regex.IsMatch(path,@"[?&]action=(login|logout)(&|$)"))next=Phase.Start;
            else throw new IOException();
            int available=budget-(int)watch.ElapsedMilliseconds;
            if(available<200)throw new TimeoutException();
            string response=fetch(endpoint,available);
            phase=next;
            return response;
        }

        var tried=endpoint;
        endpoint=null;
        var primary=new IPAddress[0];
        Exception failure=null;
        for(int pass=0;pass<2;pass++){
            int left=budget-(int)watch.ElapsedMilliseconds;
            if(left<200)throw new TimeoutException();
            IPAddress target=pass==0?tried:null;
            if(target==null){
                bool adapter=pass!=0;
                if(adapter)UsedAdapterDns=true;
                var found=resolve(adapter?nic:0,Math.Min(1600,left/2));
                if(found.Any(FakeIp))FilteredFakeIp=true;
                if(!adapter)primary=found;
                target=found.Concat(primary).FirstOrDefault(a=>Adapter.UsableV4(a) && !FakeIp(a) &&
                    !a.Equals(source) && !a.Equals(tried));
                if(target==null)continue;
            }
            left=budget-(int)watch.ElapsedMilliseconds;
            if(left<200)throw new TimeoutException();
            try{
                // Reserve time on the initial probe for the interface lookup.
                // A fresh recheck after that lookup, or a pinned slow server,
                // may use the full remaining request budget.
                bool reserve=pass==0 && tried==null && !UsedAdapterDns;
                string reply=fetch(target,reserve?Math.Min(left,3200):left);
                endpoint=target;
                if(bootstrap)phase=Phase.Index;
                else if(previous==Phase.Page){
                    // A new endpoint invalidates ac_id and the portal checks.
                    // Stop before the caller can unlock the saved account.
                    if(pass!=0)throw new InvalidDataException();
                    phase=Phase.Rechecked;
                }
                return reply;
            }catch(PortalHttpException){throw;}
            catch(AuthenticationException){throw;}
            catch(Exception e){
                if(!(e is SocketException || e is TimeoutException || e is IOException))throw;
                tried=target;failure=e;
            }
        }
        if(failure!=null)throw failure;
        throw new WebException("Portal DNS unavailable",WebExceptionStatus.NameResolutionFailure);
    }

    string Fetch(string path,string id,string ip,int nic,IPAddress target,int timeout){
        var watch=Stopwatch.StartNew();
        using(var client=new TcpClient(AddressFamily.InterNetwork))
        using(var stop=new CancellationTokenSource(timeout)){
            var socket=client.Client;
            // IPv4 IP_UNICAST_IF is a DWORD in *network* byte order. Fail
            // closed if the interface is missing or Windows blocks the route.
            socket.SetSocketOption(SocketOptionLevel.IP,UnicastInterface,IPAddress.HostToNetworkOrder(nic));
            socket.Bind(new IPEndPoint(IPAddress.Parse(ip),0));
            using(stop.Token.Register(delegate{try{socket.Close(0);}catch{}}))
            try{
                var connect=client.BeginConnect(target,443,null,null);
                using(var wait=connect.AsyncWaitHandle)
                    if(!wait.WaitOne(Math.Max(0,timeout-(int)watch.ElapsedMilliseconds)))throw new TimeoutException();
                client.EndConnect(connect);
                using(var tls=new SslStream(client.GetStream(),false)){
                    tls.ReadTimeout=tls.WriteTimeout=timeout;
                    // System trust and hostname validation, with original SNI.
                    var handshake=tls.BeginAuthenticateAsClient(Host,null,SslProtocols.Tls12,
                        ServicePointManager.CheckCertificateRevocationList,null,null);
                    using(var wait=handshake.AsyncWaitHandle)
                        if(!wait.WaitOne(Math.Max(0,timeout-(int)watch.ElapsedMilliseconds)))throw new TimeoutException();
                    tls.EndAuthenticateAsClient(handshake);
                    var current=Adapter.Find(id);
                    if(current==null || current.Index!=nic || current.Address!=ip || !Campus.Bound(current))throw new IOException();
                    var bytes=Encoding.ASCII.GetBytes("GET /"+path+" HTTP/1.1\r\nHost: "+Host+
                        "\r\nUser-Agent: SZUReconnect/"+typeof(PortalTransport).Assembly.GetName().Version.ToString(3)+
                        " (Windows)\r\nAccept-Encoding: identity\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n");
                    if(stop.IsCancellationRequested || watch.ElapsedMilliseconds>=timeout)throw new TimeoutException();
                    WriteSequence++;
                    tls.Write(bytes,0,bytes.Length);
                    using(var input=new BufferedStream(tls)){
                        var text=ReadResponse(input);
                        if(stop.IsCancellationRequested || watch.ElapsedMilliseconds>=timeout)throw new TimeoutException();
                        return text;
                    }
                }
            }catch(PortalHttpException){throw;}
            catch{
                if(stop.IsCancellationRequested)throw new TimeoutException();
                throw;
            }
        }
    }

    // One fresh connection per request, no redirects or automatic replay.
    // Include chunk headers and trailers in the metadata budget.
    static string Line(Stream input,ref int remaining){
        var text=new StringBuilder();
        while(--remaining>=0){
            int c=input.ReadByte();
            if(c==13 && --remaining>=0 && input.ReadByte()==10)return text.ToString();
            if(c<32 && c!=9)throw new InvalidDataException();
            text.Append((char)c);
        }
        throw new InvalidDataException();
    }
    const int BodyLimit=131072;
    static void Copy(Stream input,MemoryStream body,byte[] buffer,int count){
        if(count<0 || body.Length+count>BodyLimit)throw new InvalidDataException();
        while(count>0){
            int read=input.Read(buffer,0,Math.Min(buffer.Length,count));
            if(read==0)throw new EndOfStreamException();
            body.Write(buffer,0,read);count-=read;
        }
    }
    static int HeaderEnd(string line){
        int end=line.IndexOf(':');
        if(end<1)throw new InvalidDataException();
        for(int i=0;i<end;i++){
            char c=line[i];
            if((c>='a'&&c<='z')||(c>='A'&&c<='Z')||(c>='0'&&c<='9')||
                "!#$%&'*+-.^_|~".IndexOf(c)>=0 || c==96)continue;
            throw new InvalidDataException();
        }
        return end;
    }
    internal static string ReadResponse(Stream input){
        int remaining=32768,code;
        string status=Line(input,ref remaining);
        if(!(status.StartsWith("HTTP/1.1 ",StringComparison.Ordinal)||status.StartsWith("HTTP/1.0 ",StringComparison.Ordinal)) ||
            status.Length<12 || (status.Length>12&&status[12]!=' ') ||
            !int.TryParse(status.Substring(9,3),NumberStyles.None,CultureInfo.InvariantCulture,out code) || code<100 || code>599)
            throw new InvalidDataException();
        if(code!=200)throw new PortalHttpException(code);
        int length=-1;
        bool chunked=false;
        string line;
        while((line=Line(input,ref remaining)).Length>0){
            int sep=HeaderEnd(line);
            string key=line.Substring(0,sep).ToLowerInvariant(),value=line.Substring(sep+1).Trim();
            if(key=="content-length"){
                if(length!=-1||chunked||!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out length))
                    throw new InvalidDataException();
            }else if(key=="transfer-encoding"){
                if(chunked||length!=-1||!value.Equals("chunked",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                chunked=true;
            }else if(key=="content-encoding" && !value.Equals("identity",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
        }
        using(var body=new MemoryStream()){
            byte[] buffer=new byte[4096];
            if(chunked){
                while(true){
                    string size=Line(input,ref remaining).Split(';')[0].Trim();
                    int count;
                    if(!int.TryParse(size,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out count))
                        throw new InvalidDataException();
                    if(count==0)break;
                    Copy(input,body,buffer,count);
                    if(Line(input,ref remaining)!="")throw new InvalidDataException();
                }
                while((line=Line(input,ref remaining)).Length!=0){
                    var name=line.Substring(0,HeaderEnd(line)).ToLowerInvariant();
                    if(name=="content-length"||name=="transfer-encoding"||name=="content-encoding")
                        throw new InvalidDataException();
                }
            }else if(length!=-1)Copy(input,body,buffer,length);
            else{
                int read;
                while((read=input.Read(buffer,0,buffer.Length))!=0){
                    if(body.Length+read>BodyLimit)throw new InvalidDataException();
                    body.Write(buffer,0,read);
                }
            }
            return new UTF8Encoding(false,true).GetString(body.GetBuffer(),0,(int)body.Length).TrimStart('\uFEFF');
        }
    }
}
