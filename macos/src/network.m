#import "common.h"
#include "srun.h"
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
static NSString *fetch(NSString *ip,NSString *url,int expected){
    transfer=-1;httpCode=0;authSignal=0;
    if(!ip||!url||[url containsString:@"\n"]||[url containsString:@"\r"]||[url containsString:@"\""])return nil;
    NSData *config=DATA(F(@"url = \"%@\"\n",url));
    if(!config||[config length]>12000)return nil;
    NSTask *task=[NSTask new];
    NSPipe *input=[NSPipe pipe],*output=[NSPipe pipe];
    [task setLaunchPath:@"/usr/bin/curl"];
    [task setArguments:@[@"-q",@"-4",@"--silent",@"--max-time",@"5",@"--max-filesize",@"65536",
        @"--noproxy",@"*",@"--interface",ip,@"--proto",@"=https",@"-w",@"\n%{http_code}",@"--config",@"-"]];
    [task setEnvironment:@{@"PATH":@"/usr/bin:/bin",@"LC_ALL":@"C"}];
    [task setStandardError:[NSFileHandle fileHandleWithNullDevice]];
    [task setStandardInput:input];[task setStandardOutput:output];
    if(![task launchAndReturnError:NULL])return nil;
    NSError *error=nil;
    BOOL wrote=[[input fileHandleForWriting] writeData:config error:&error];
    [[input fileHandleForWriting] closeFile];
    // Also enforce the limit on chunked responses with no Content-Length.
    NSFileHandle *reader=[output fileHandleForReading];
    uint8_t bytes[MaxBody+Trailer+1];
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
    httpCode=httpStatus(bytes,used);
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
static int probe(NSString *ip){
    authSignal=0;
    if(!ip)return 10;
    NSDictionary *d=api(ip,@"rad_user_info",nil);
    if(!d||authSignal)return 13;
    NSString *err=textval(d,@"error"),*echo=textval(d,@"online_ip");
    if(!boundedText(err) || (GET(d,@"online_ip")&&![GET(d,@"online_ip") isKindOfClass:[NSString class]]) ||
       ([echo length]&&!boundedText(echo)))return 12;
    return portalResult(UTF(err),UTF(echo),UTF(ip));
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
    if(transfer==28)return CheckTimeout;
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
// A short-lived launchd invocation observes one interface. Only a healthy
// portal AND external check clears the retry or manual intervention latch.
static int attempts,stage,hold,a,b;
static long long last,healthy;
static int report(int code){
    long long now=time(NULL);
    if(code==0||code==1||code==43){attempts=stage=hold=0;last=0;healthy=now;}
    NSDictionary *d=record(now,code,attempts,last,stage,hold,healthy,a,b);
    if(!validState(d)||![JSON(d) writeToFile:@STATUS atomically:YES])return 31;
    return chmod(STATUS,0644)==0?code:31;
}
static int stopLogin(int why){
    hold=why;attempts=3;stage=0;last=time(NULL);
    return report(why);
}
static int waitForService(void){
    if(hold)return report(hold);
    stage=nextStage(stage);last=time(NULL);
    return report(45);
}
static int online(NSString *nic,NSString *ip,BOOL submitted){
    int first=wanProbe(ip,0);
    if(!EQ(address(nic),ip))return report(10);
    int second=wanProbe(ip,1);
    if(!EQ(address(nic),ip))return report(10);
    a=first;b=second;
    return report(wanCode(a,b,submitted));
}
static int observed(int code,NSString *nic,NSString *ip){
    if(code==0)return online(nic,ip,NO);
    if(hold)return report(hold);
    if(authSignal==44)return stopLogin(44);
    if(authSignal==45){
        if(retryGate(attempts,stage,last,time(NULL)))return report(21);
        return waitForService();
    }
    return report(code);
}
int tick(void){
    alarm(58);
    NSDictionary *old=state();
    a=b=stage=hold=attempts=0;last=healthy=0;
    if(!validState(old)){attempts=3;last=time(NULL);hold=48;}
    else {
        attempts=(int)VAL(old,@"attempts");last=VAL(old,@"last");
        stage=(int)VAL(old,@"stage");healthy=VAL(old,@"healthy");hold=holdReason(old);
    }
    NSData *saved=[NSData dataWithContentsOfFile:@NETFILE];
    NSString *nic=saved?STR(saved):nil;
    if(!boundedText(nic)||!validNIC(UTF(nic)))return report(hold?hold:10);
    NSString *ip=address(nic);
    int code=probe(ip);
    if(ip&&!EQ(address(nic),ip))return report(10);
    if(code!=11)return observed(code,nic,ip);
    if(hold)return report(hold);
    code=retryGate(attempts,stage,last,time(NULL));if(code)return report(code);
    NSString *ac=portal(ip);if(!ac)return observed(13,nic,ip);
    usleep(1600000);
    if(!EQ(address(nic),ip))return report(10);
    code=probe(ip);
    if(!EQ(address(nic),ip))return report(10);
    if(code!=11)return observed(code,nic,ip);
    NSDictionary *cred=secrets();
    NSString *u=textval(cred,@"user"),*pw=textval(cred,@"password");
    if(!boundedText(u)||!boundedText(pw))return report(24);
    NSDictionary *challenge=api(ip,@"get_challenge",@[@"username",u]);
    NSString *token=textval(challenge,@"challenge"),*match=textval(challenge,@"client_ip");
    char h[33],info[8192],sum[41];
    if(authSignal||!boundedText(token) ||
       (GET(challenge,@"client_ip")&&![GET(challenge,@"client_ip") isKindOfClass:[NSString class]]) ||
       ([match length]&&!EQ(match,ip)) || !login_fields(UTF(u),UTF(pw),UTF(ip),UTF(ac),UTF(token),h,info,sum))return observed(14,nic,ip);
    if(!EQ(address(nic),ip))return report(10);
    // Persist a conservative attempt before sending credentials. An
    // interrupted third submission must not turn into a fourth on restart.
    long long prior=last;int priorStage=stage;
    attempts++;last=time(NULL);stage=0;hold=attempts==3?23:0;
    if(report(20)!=20)return 31;
    if(!EQ(address(nic),ip)){attempts--;last=prior;stage=priorStage;hold=0;return report(10);}
    api(ip,@"srun_portal",@[@"action",@"login",@"username",u,@"password",F(@"{MD5}%s",h),
        @"os",@"Mac OS",@"name",@"Macintosh",@"double_stack",@"0",@"chksum",S(sum),@"info",S(info),
        @"ac_id",ac,@"n",@"200",@"type",@"0"]);
    if(authSignal==44)return stopLogin(44);
    // Only an explicit transport/server failure refunds the attempt.
    // A broken follow-up query cannot erase a possible password refusal.
    BOOL transient=authSignal==45;
    if(transient){
        attempts--;stage=nextStage(priorStage);hold=0;last=time(NULL);
        if(report(45)!=45)return 31;
    }
    usleep(2200000);
    if(!EQ(address(nic),ip))return report(10);
    code=probe(ip);
    if(!EQ(address(nic),ip))return report(10);
    if(authSignal==44)return stopLogin(44);
    if(code==0)return online(nic,ip,YES);
    return report(transient?45:hold?hold:22);
}
#endif
