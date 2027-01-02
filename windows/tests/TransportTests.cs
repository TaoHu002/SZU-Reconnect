using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;

// Synthetic HTTP, DNS and route changes. No sockets, live adapters or secrets.
internal partial class SelfTest {
    static string PortalReply(string text){
        using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(text)))
            return PortalTransport.ReadResponse(stream);
    }
    static bool TransportRejected<T>(Action call) where T:Exception{
        try{call();}catch(T){return true;}
        return false;
    }
    static void TransportScenarios(){
        const string ok="HTTP/1.1 200 OK\r\n",chunked="Transfer-Encoding: Chunked\r\n\r\n";
        foreach(var malformed in new[]{ok+"Bad@name: value\r\n\r\n",ok+chunked+"0\r\nmissing\r\n\r\n",
            ok+chunked+"0\r\nContent-Length: 1\r\n\r\n",ok+chunked+"0\r\nTransfer-Encoding: gzip\r\n\r\n"})
            Assert(TransportRejected<InvalidDataException>(()=>PortalReply(malformed)),"invalid header or trailer");
        var acl=new System.Security.AccessControl.FileSecurity();
        acl.SetSecurityDescriptorSddlForm("D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FR;;;LS)");
        Assert(Installation.PrivateCredential(acl),"credential ACL: trusted identities");
        acl.SetSecurityDescriptorSddlForm("D:P(A;;FA;;;SY)(A;;FR;;;BU)");
        Assert(!Installation.PrivateCredential(acl),"credential ACL: reject general read");
        var clock=new RetryState{Attempts=2,Last=Noon.AddHours(6).Ticks};
        Assert(clock.Reanchor(Noon.Ticks)&&clock.Gate(Noon.AddMinutes(9).Ticks)==21&&
            !clock.Reanchor(Noon.AddMinutes(10).Ticks)&&clock.Gate(Noon.AddMinutes(10).Ticks)==0,"clock rollback");
        clock.Pause(Noon.AddHours(2).Ticks);
        Assert(!clock.Reanchor(Noon.Ticks)&&clock.Gate(Noon.Ticks)==23,"clock does not clear manual hold");
        Assert(PortalReply(ok+"Content-Length: 6\r\n\r\n深大")=="深大","portal UTF-8 byte length");
        Assert(PortalReply(ok+chunked+"3;a=b\r\n深\r\n3\r\n大\r\n0\r\nFoo: value\r\n\r\n")=="深大","portal fragmented chunked");
        Assert(PortalReply("HTTP/1.0 200 OK\r\n\r\n\uFEFFcontent")=="content","portal close-delimited BOM");
        foreach(int code in new[]{204,301,302,307,401,403,429,500,503}){
            int observed=0;
            try{PortalReply("HTTP/1.1 "+code+" hidden\r\nLocation: https://example.invalid/\r\n\r\n");}
            catch(PortalHttpException e){if(!e.Message.Contains("hidden"))observed=e.StatusCode;}
            Assert(observed==code,"portal reports HTTP "+code+" without redirects");
        }
        foreach(string response in new[]{
            "HTTP/1.1 2000\r\n\r\n","oops\r\n\r\n",ok+"X: "+new string('a',33000)+"\r\n\r\n",
            ok+"Content-Length: 2\r\nContent-Length: 3\r\n\r\nok",
            ok+"Content-Length: 0\r\n"+chunked+"0\r\n\r\n",ok+"Content-Encoding: gzip\r\n\r\n",
            ok+"Transfer-Encoding: gzip,chunked\r\n\r\n",ok+"Content-Length: -1\r\n\r\n",
            ok+"Content-Length: 999999\r\n\r\n",ok+"\r\n"+new string('x',131073),
            ok+chunked+"zz\r\n",ok+chunked+"FFFFFFFF\r\n",ok+chunked+"21000\r\n",
            ok+chunked+"1\r\nxx\r\n0\r\n\r\n",ok+chunked+"0\r\n",ok+"invalid header\r\n\r\n"}){
            Assert(TransportRejected<InvalidDataException>(()=>PortalReply(response)),"malformed/oversized portal response");
        }
        Assert(TransportRejected<EndOfStreamException>(()=>PortalReply(ok+"Content-Length: 42\r\n\r\nshort")),"truncated content length");
        Assert(TransportRejected<EndOfStreamException>(()=>PortalReply(ok+chunked+"10\r\nshort")),"truncated chunk");

        const string probe="cgi-bin/rad_user_info?callback=check",login="cgi-bin/srun_portal?action=login";
        const string challenge="cgi-bin/get_challenge?callback=check",source="192.0.2.10";
        var wired=IPAddress.Parse("10.0.0.2");var alternate=IPAddress.Parse("192.0.2.2");
        var fake=IPAddress.Parse("198.18.0.1");
        Assert(PortalTransport.FakeIp(fake)&&PortalTransport.FakeIp(IPAddress.Parse("198.19.255.255"))&&
            !PortalTransport.FakeIp(IPAddress.Parse("198.20.0.0"))&&!PortalTransport.FakeIp(wired),"TUN fake IP bounds");
        var portal=new PortalTransport();
        int queries=0,sends=0;
        Func<int,int,IPAddress[]> dns=(nic,ms)=>{
            queries++;
            Assert((nic==0||nic==7)&&ms<=1600&&ms>0,"bounded DNS on OS or selected adapter");
            return nic==0?new[]{IPAddress.Loopback,fake}:new[]{IPAddress.Parse(source),wired};
        };
        Func<IPAddress,int,string> success=(address,ms)=>{
            sends++;Assert(wired.Equals(address)&&ms>0&&ms<=6500,"verified campus endpoint");return "ok";
        };
        Func<string,string> run=path=>portal.Execute(path,"card",source,7,6500,dns,success);
        foreach(var path in new[]{null,"//example.invalid/","https://example.invalid/","index_1.html\r\nX: header",
            "cgi-bin/srun_portal?bad#fragment","cgi-bin/other?",login,challenge})
            Assert(TransportRejected<IOException>(()=>run(path)),"unsafe path or missing status probe");
        Assert(sends==0&&queries==0,"no DNS or account operation before valid probe");
        Assert(run(probe)=="ok"&&queries==2&&sends==1&&portal.FilteredFakeIp&&portal.UsedAdapterDns,"TUN address replaced via adapter DNS");
        const string index="index_1.html",page="srun_portal_pc?ac_id=1&theme=proyx";
        Action prepare=()=>{run(index);run(page);run(probe);run(challenge);};
        Assert(TransportRejected<IOException>(()=>run(challenge))&&sends==1,"no challenge before portal verification");
        prepare();
        Assert(run(login)=="ok"&&queries==2&&sends==6,"challenge and login use pinned endpoint");
        prepare();
        Func<IPAddress,int,string> timeout=(address,ms)=>{sends++;throw new TimeoutException();};
        Assert(TransportRejected<TimeoutException>(()=>portal.Execute(login,"card",source,7,6500,dns,timeout))&&
            queries==2&&sends==11,"login timeout never replays");
        Assert(TransportRejected<IOException>(()=>run(login))&&sends==11,"cannot reuse challenge after timeout");
        prepare();
        Assert(TransportRejected<IOException>(()=>portal.Execute(login,"card",source,8,6500,dns,success))&&sends==15,"interface changed before submit");
        run(probe);prepare();
        Assert(TransportRejected<IOException>(()=>portal.Execute(login,"card","192.0.2.11",7,6500,dns,success))&&sends==20,"DHCP changed before submit");
        run(probe);prepare();
        Assert(TransportRejected<IOException>(()=>portal.Execute(login,"other",source,7,6500,dns,success))&&sends==25,"adapter changed before submit");
        Assert(TransportRejected<TimeoutException>(()=>portal.Execute(probe,"card",source,7,100,dns,success))&&sends==25,"out of time before DNS");
        queries=sends=0;
        Func<int,int,IPAddress[]> normal=(nic,ms)=>{queries++;return nic==0?new[]{alternate}:new[]{wired};};
        Assert(portal.Execute(probe,"card",source,7,6500,normal,(address,ms)=>{
            if(address.Equals(alternate)){sends++;throw new SocketException((int)SocketError.NetworkUnreachable);}
            return success(address,ms);
        })=="ok" && queries==2 && sends==2,"one alternate route after anonymous probe failure");
        Assert(TransportRejected<PortalHttpException>(()=>portal.Execute(probe,"card",source,7,6500,normal,
            (address,ms)=>{sends++;throw new PortalHttpException(429);})) && sends==3&&queries==2,"never retry a rate limit");
        Assert(TransportRejected<IOException>(()=>run(login)) && sends==3,"failed probe clears previous endpoint");
        Assert(TransportRejected<AuthenticationException>(()=>portal.Execute(probe,"card",source,7,6500,normal,
            (address,ms)=>{sends++;throw new AuthenticationException();}))&&sends==4&&queries==3,"TLS error stops");
        Assert(TransportRejected<WebException>(()=>portal.Execute(probe,"card",source,7,6500,
            (nic,ms)=>new[]{fake,IPAddress.Loopback,IPAddress.IPv6Loopback},success))&&sends==4,"unusable DNS never sends");
        Assert(portal.Execute(probe,"card",source,7,6500,(nic,ms)=>nic==0?new IPAddress[0]:new[]{wired},success)=="ok"
            &&sends==5,"system DNS unavailable with working interface DNS");
        run(index);run(page);
        int changes=0;
        Assert(TransportRejected<InvalidDataException>(()=>portal.Execute(probe,"card",source,7,6500,
            (nic,ms)=>new[]{alternate},(address,ms)=>{
                changes++;
                if(address.Equals(wired))throw new TimeoutException();
                return "ok";
            }))&&changes==2,"new address invalidates previous site verification");
        Assert(TransportRejected<IOException>(()=>run(challenge))&&TransportRejected<IOException>(()=>run(login))&&sends==7,
            "no account data after an endpoint change");
        // Simulate a complete shared tick at the transport boundary, including
        // bootstrap, transfer between layers, late status and read-back.
        var router=new PortalTransport(true);
        Func<string,string> route=path=>router.Execute(path,"card",source,7,6500,dns,success);
        Action readShared=()=>{
            if(router.NeedsExitCheck){route(index);route(page);}
            route(probe);
        };
        Assert(router.NeedsExitCheck&&TransportRejected<IOException>(()=>route(login)),"router cannot directly submit");
        readShared();
        Action setupShared=()=>{
            route(index);route(page);Assert(!router.NeedsExitCheck,"verified page ready");
            readShared();route(challenge);Assert(!router.NeedsExitCheck,"late status stays on same endpoint");
        };
        setupShared();readShared();
        Assert(route(login)=="ok"&&router.NeedsExitCheck,"shared login end to end");
        readShared();
        Assert(TransportRejected<IOException>(()=>route(login)),"no replay after read-back");
        setupShared();
        Assert(TransportRejected<IOException>(()=>route(login)),"shared always requires last check");
        setupShared();readShared();
        Assert(TransportRejected<IOException>(()=>route("cgi-bin/srun_portal?action=logout")),"shared can never logout");
        setupShared();int attempts=0;
        Assert(TransportRejected<TimeoutException>(()=>router.Execute(probe,"card",source,7,6500,dns,
            (address,ms)=>{attempts++;throw new TimeoutException();}))&&attempts==1&&
            TransportRejected<IOException>(()=>route(login)),"failed late check invalidates challenge without retry");
        var slow=new PortalTransport();
        Func<int,int,IPAddress[]> same=(nic,ms)=>new[]{wired};
        Func<IPAddress,int,string> slowReply=(address,ms)=>{
            if(ms<=3200)throw new TimeoutException();
            return "ok";
        };
        Assert(TransportRejected<TimeoutException>(()=>slow.Execute(probe,"card",source,7,6500,same,slowReply))&&
            slow.Execute(probe,"card",source,7,6500,same,slowReply)=="ok","slow portal gets full budget on fresh recheck");
    }
}
