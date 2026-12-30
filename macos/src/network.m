#import "common.h"
#include "srun.h"
#include "journal.h"
#include "checks.h"
#include <errno.h>
#include <arpa/inet.h>
#include <ifaddrs.h>
#include <net/if.h>
#include <signal.h>

static BOOL validNIC(const char *n){
    return n && !strncmp(n,"en",2) && n[2] && strlen(n)<IFNAMSIZ && strspn(n+2,"0123456789")==strlen(n+2);
}
NSArray *interfaces(void){
    struct ifaddrs *list=NULL;
    NSMutableArray *out=[NSMutableArray array];
    if(getifaddrs(&list))return out;
    for(struct ifaddrs *a=list;a;a=a->ifa_next){
        if(!a->ifa_addr||a->ifa_addr->sa_family!=AF_INET||!(a->ifa_flags&IFF_UP)||
           !(a->ifa_flags&IFF_RUNNING)||!validNIC(a->ifa_name))continue;
        char ip[INET_ADDRSTRLEN];
        const struct in_addr *raw=&((struct sockaddr_in *)a->ifa_addr)->sin_addr;
        if(!usableIPv4((const uint8_t *)raw)||!inet_ntop(AF_INET,raw,ip,sizeof ip))continue;
        [out addObject:@{@"nic":S(a->ifa_name),@"ip":S(ip)}];
    }
    freeifaddrs(list);return out;
}
NSString *address(NSString *nic){
    NSArray *choices=interfaces();
    NSString *selected=nil;
    for(unsigned long i=0;i<[choices count];i++){
        NSDictionary *d=[choices objectAtIndex:i];
        if(!EQ(textval(d,@"nic"),nic))continue;
        NSString *candidate=textval(d,@"ip");
        if(selected&&!EQ(selected,candidate))return nil;
        selected=candidate;
    }
    return selected;
}
#include "resolve.h"
static NSString *escaped(NSString *s){
    static const char *b="0123456789ABCDEF";
    const unsigned char *p=(const unsigned char *)UTF(s);
    if(!p||strlen((const char *)p)>8192)return nil;
    char out[24577],*q=out;
    for(;*p;p++){
        if((*p>='0'&&*p<='9')||(*p>='a'&&*p<='z')||(*p>='A'&&*p<='Z')||strchr("._~-",*p))*q++=*p;
        else {*q++='%';*q++=b[*p>>4];*q++=b[*p&15];}
    }
    *q=0;return S(out);
}
// URL (including any authentication parameters) is sent through a private pipe,
// never the command line. No redirects, cookies, user .curlrc, proxy or logs.
// Each UI check uses its own thread. Keep response metadata separate from
// the (sensitive) payload and never let an external probe set a login hold.
static _Thread_local int transfer, httpCode, authSignal;
static _Thread_local int scoped,timeoutKind;
static NSString *bindingKey(void){return @"szu.portal.ipv4";}
static NSString *fetch(NSString *ip,NSString *url,int expected){
    transfer=-1;httpCode=0;authSignal=0;timeoutKind=CheckRejected;
    if(!ip||!url||[url containsString:@"\n"]||[url containsString:@"\r"]||[url containsString:@"\""])return nil;
    NSData *config=DATA(F(@"url = \"%@\"\n",url));
    if(!config||[config length]>12000)return nil;
    NSTask *task=[NSTask new];
    NSPipe *input=[NSPipe pipe],*output=[NSPipe pipe];
    [task setLaunchPath:@"/usr/bin/curl"];
    NSMutableArray *args=[@[@"-q",@"-4",@"--silent",@"--max-time",@"5",@"--max-filesize",@"65536",
        @"--noproxy",@"*",@"--interface",ip,@"--proto",@"=https",@"-w",@"\n%{http_code}\n%{time_namelookup} %{time_connect}",@"--config",@"-"] mutableCopy];
    NSString *peer=NSThread.currentThread.threadDictionary[bindingKey()];
    if(peer&&[url hasPrefix:HOST]){
        [args addObject:@"--resolve"];[args addObject:F(@"net.szu.edu.cn:443:%@",peer)];
    }
    [task setArguments:args];
    [task setEnvironment:@{@"PATH":@"/usr/bin:/bin",@"LC_ALL":@"C"}];
    [task setStandardError:[NSFileHandle fileHandleWithNullDevice]];
    [task setStandardInput:input];[task setStandardOutput:output];
    if(![task launchAndReturnError:NULL])return nil;
    NSError *error=nil;
    BOOL wrote=[[input fileHandleForWriting] writeData:config error:&error];
    [[input fileHandleForWriting] closeFile];
    // Also enforce the limit on chunked responses with no Content-Length.
    NSFileHandle *reader=[output fileHandleForReading];
    uint8_t bytes[MaxBody+Trailer+64];
    size_t used=0;
    while(used<sizeof bytes){
        ssize_t n=read([reader fileDescriptor],bytes+used,sizeof bytes-used);
        if(n<0&&errno==EINTR)continue;
        if(n<0){wrote=NO;break;}
        if(n==0)break;
        used+=(size_t)n;
    }
    [reader closeFile];[task waitUntilExit];
    if(!wrote)return nil;
    transfer=[task terminationStatus];
    // curl code 28 covers DNS, TCP, TLS and reads. Only unanswered
    // connections count towards an outage, never a slow DNS or HTTPS reply.
    if(used>=sizeof bytes)return nil;
    size_t split=used;
    while(split&&bytes[split-1]!='\n')--split;
    if(!split||used-split>48||memchr(bytes+split,0,used-split))return nil;
    char times[50]={0};memcpy(times,bytes+split,used-split);
    double dns=0,tcp=0;char extra;
    if(sscanf(times,"%lf %lf%c",&dns,&tcp,&extra)!=2)return nil;
    used=split-1;
    httpCode=szuHttpStatus(bytes,used);
    if(transfer==28)timeoutKind=timeoutPhase(dns,tcp,httpCode);
    if(transfer||!replyOK(bytes,used,expected))return nil;
    return STR([NSData dataWithBytes:bytes length:used-Trailer]);
}
static NSString *readPage(NSString *ip,NSString *path){
    NSString *body=path?fetch(ip,[HOST stringByAppendingString:path],200):nil;
    authSignal=transportCode(transfer,httpCode);
    return body;
}
static NSDictionary *api(NSString *ip,NSString *op,NSArray *params){
    authSignal=0;
    NSMutableString *q=[NSMutableString stringWithFormat:@"cgi-bin/%@?callback=check&ip=%@&_=%lld",op,ip,(long long)time(NULL)*1000];
    for(unsigned long i=0;i<[params count];i+=2){
        NSString *v=escaped([params objectAtIndex:i+1]);if(!v)return nil;
        [q appendFormat:@"&%@=%@",[params objectAtIndex:i],v];
    }
    NSString *r=[readPage(ip,q) stringByTrimmingCharactersInSet:[NSCharacterSet whitespaceAndNewlineCharacterSet]];
    if([r hasSuffix:@";"])r=[r substringToIndex:[r length]-1];
    if(![r hasPrefix:@"check("]||![r hasSuffix:@")"]||[r length]<9)return nil;
    NSDictionary *result=decode(DATA([r substringWithRange:NSMakeRange(6,[r length]-7)]));
    authSignal=authResponse(result);
    return result;
}
static NSString *capture(NSString *s,NSString *pattern){
    if(!s)return nil;
    NSRegularExpression *re=[NSRegularExpression regularExpressionWithPattern:pattern options:0 error:NULL];
    NSTextCheckingResult *match=[re firstMatchInString:s options:0 range:NSMakeRange(0,[s length])];
    return match?[s substringWithRange:[match rangeAtIndex:1]]:nil;
}
static NSString *portal(NSString *ip){
    NSString *hint=capture(readPage(ip,@"index_1.html"),@"srun_portal_pc\\?ac_id=([0-9]{1,6})");
    if(!hint)return nil;
    NSString *html=readPage(ip,F(@"srun_portal_pc?ac_id=%@&theme=proyx",hint));
    if(![html containsString:@"深圳大学"]||!EQ(capture(html,@"\\bip\\s*:\\s*\"([0-9.]+)\""),ip))return nil;
    return capture(html,@"\\bacid\\s*:\\s*\"([0-9]{1,6})\"");
}
#ifdef DAEMON
#include "path.h"
static NSString *onlineUser;
static long long onlineSince;
static uint64_t started;
static BOOL enoughTime(void){
    if(scoped!=1)return NO;
    return clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW)-started<30000000000ULL;
}
#endif
static int probe(NSString *ip){
#ifdef DAEMON
    onlineUser=nil;onlineSince=0;
#endif
    authSignal=0;
    if(!ip)return 10;
    NSMutableDictionary *cache=NSThread.currentThread.threadDictionary;
    if(!scoped&&!cache[bindingKey()]){
        NSString *peer=scopedAddress(ip);
        if(peer){cache[bindingKey()]=peer;scoped=1;}
    }
    NSDictionary *d=api(ip,@"rad_user_info",nil);
    // Only a read-only status request may fall back. No credential has
    // been sent and a successful scoped lookup is kept for the full tick.
    if(!d&&scoped==1&&authSignal!=44&&(transfer==6||transfer==7||transfer==28)){
        [cache removeObjectForKey:bindingKey()];scoped=-1;
        d=api(ip,@"rad_user_info",nil);
    }
    if(!d||authSignal)return 13;
    NSString *err=textval(d,@"error"),*echo=textval(d,@"online_ip");
    if(!boundedText(err) || (GET(d,@"online_ip")&&![GET(d,@"online_ip") isKindOfClass:[NSString class]]) ||
       ([echo length]&&!boundedText(echo)))return 12;
    int result=portalResult(UTF(err),UTF(echo),UTF(ip));
#ifdef DAEMON
    if(!result){
        onlineUser=textval(d,@"user_name");
        NSString *since=integerField(d,@"add_time")?F(@"%lld",VAL(d,@"add_time")):textval(d,@"add_time");
        if(boundedText(since)&&[since length]<=12&&strspn(UTF(since),"0123456789")==strlen(UTF(since)))
            onlineSince=[since longLongValue];
    }
#endif
    return result;
}
int checkNIC(NSString *nic){
    NSString *ip=address(nic);int code=probe(ip);
    if(code!=0&&code!=11)return code;
    if(!portal(ip))return 13;
    return EQ(address(nic),ip)?code:10;
}
static int wanProbe(NSString *ip,int index){
    NSString *page=index?fetch(ip,@"https://www.apple.com/library/test/success.html",200):
                         fetch(ip,@"https://connectivitycheck.platform.hicloud.com/generate_204",204);
    if(page && (!index || [page containsString:@"<body>Success</body>"]))return CheckPassed;
    if(transfer==6)return CheckDNS;
    if(transfer==28)return timeoutKind;
    return CheckRejected;
}
#ifndef DAEMON
static NSString *wanText(int result){
    return result==CheckPassed?@"通过":result==CheckTimeout?@"请求超时":
           result==CheckDNS?@"域名解析失败":@"响应未通过验证";
}
// This UI-only path has no password, keychain or service dependency.
NSDictionary *diagnoseNIC(NSString *nic,NSString *expected){
    NSDictionary *changed=@{@"title":@"请刷新网卡列表",
        @"detail":@"所选接口或地址已变化，也可能有多个 IPv4 地址。本次检测结果已丢弃。"};
    if(!expected || !EQ(address(nic),expected))return changed;
    int code=probe(expected);
    if(!EQ(address(nic),expected))return changed;
    int a=wanProbe(expected,0);
    if(!EQ(address(nic),expected))return changed;
    int b=wanProbe(expected,1);
    if(!EQ(address(nic),expected))return changed;
    BOOL first=a==1,second=b==1;
    NSString *title=code==11?@"校方显示尚未登录":
        code!=0?(first||second?@"外网可用，认证待确认":@"暂时无法确认网络"):
        first&&second?@"校园认证和外网正常":first||second?@"网络可用，单站异常":@"认证在线，外网未通过";
    NSString *advice=code==11?@"请核对校园网登录状态。如已启用自动重连，可等待下一轮检查。":
        code!=0?@"请检查所选网卡和深大认证页。":
        first&&second?@"两项外网检查都通过了。":first||second?@"另一个站点可访问，可稍后复查。":
        @"请检查 DNS、VPN 与校园网出口。";
    NSString *detail=F(@"校园认证    %@\n华为检测    %@\nApple 检测   %@\n\n%@\n\n此次检测未使用密码，也未改动后台配置。",
        code==0?@"在线":code==11?@"未登录":@"待确认",wanText(a),wanText(b),advice);
    return @{@"title":title,@"detail":detail};
}
#endif
#ifdef DAEMON
static BOOL saveStatus(NSDictionary *d){
    if(scoped==1){
        NSMutableDictionary *annotated=[d mutableCopy];
        annotated[@"events"]=NUM(VAL(d,@"events")|32);d=annotated;
    }
    if(![JSON(d) writeToFile:@STATUS atomically:YES]||chmod(STATUS,0644))return NO;
    if(VAL(d,@"code")!=20){
        NSArray *rows=appendCheck(readChecks(),d);
        if([JSON(rows) writeToFile:@JOURNAL atomically:YES])chmod(JOURNAL,0644);
    }
    return YES;
}
static NSString *loadInterface(void){
    NSData *saved=[NSData dataWithContentsOfFile:@NETFILE];
    return saved?STR(saved):nil;
}
#include "scheduler.inc"
int tick(void){
    started=clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW);
    alarm(58);
    return checkOnce(state());
}
#endif
