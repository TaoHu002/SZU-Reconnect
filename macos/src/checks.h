#pragma once
#include <stdint.h>
#include <stddef.h>
#include <string.h>

// Only interface addresses in network byte order enter this check.
static inline int usableIPv4(const uint8_t *v){
    return v && v[0]!=0 && v[0]!=127 && v[0]<224 && !(v[0]==169 && v[1]==254);
}

static inline int portalAddress(const uint8_t *v){
    return usableIPv4(v)&&!(v[0]==198&&(v[1]==18||v[1]==19));
}

// Success must describe this interface. A different echoed address is
// inconclusive, including when the reply also says "not online".
static inline int portalResult(const char *reason,const char *echo,const char *local){
    if(!local || !*local)return 10;
    if(!reason)return 12;
    int same=echo && !strcmp(echo,local);
    if(!strcmp(reason,"ok") && same)return 0;
    if(!strcmp(reason,"not_online_error") &&
       (!echo || !*echo || same || !strcmp(echo,"0.0.0.0")))return 11;
    return 12;
}

// curl emits a newline and a three-digit HTTP code after the payload.
// A body without a complete trailer must not be accepted.
enum { MaxBody=65536, Trailer=4 };
static inline int replyOK(const uint8_t *p,size_t n,int expected){
    if(!p || n<Trailer || n>MaxBody+Trailer || memchr(p,0,n))return 0;
    if(expected==204)return n==Trailer && !memcmp(p,"\n204",Trailer);
    return expected==200 && n>Trailer && !memcmp(p+n-Trailer,"\n200",Trailer);
}

enum { CheckDNS=-3, CheckTimeout=-2, CheckRejected=-1, CheckSkipped=0, CheckPassed=1 };
// Stable public status values, with no host, interface or account identifiers.
enum { GuardOK, GuardPath, GuardTime, GuardResolver, GuardTraffic, GuardAccount,
       GuardPreflight, GuardChanged, GuardUnsent };
enum { TickSeconds=58, RecoveryReserveSeconds=28 };
static inline int inRecoveryBudget(uint64_t elapsedNS){
    // The daemon has a 58 s watchdog. Keep 28 s for logout and a fresh login.
    return elapsedNS<(TickSeconds-RecoveryReserveSeconds)*1000000000ULL;
}
static inline int verificationFits(uint64_t elapsedNS,unsigned ms){
    // Leave at least a second for the final durable record.
    unsigned limit=(TickSeconds-1)*1000;
    return ms<limit&&elapsedNS<(limit-ms)*1000000ULL;
}
static inline int publicDestination(const uint8_t *v){
    if(!usableIPv4(v))return 0;
    unsigned a=v[0],b=v[1],c=v[2];
    return a!=10&&!(a==100&&b>=64&&b<=127)&&!(a==172&&b>=16&&b<=31)&&
        !(a==192&&(b==0||b==168||(b==88&&c==99)))&&
        !(a==198&&(b==18||b==19||(b==51&&c==100)))&&!(a==203&&b==0&&c==113);
}

static inline int timeoutPhase(double dns,double tcp,int status){
    if(status!=0||tcp!=0)return CheckRejected;
    if(dns==0)return CheckDNS;
    return dns>0&&dns<=5?CheckTimeout:CheckRejected;
}

static inline int wanCode(int a,int b,int afterLogin){
    if(a==CheckPassed || b==CheckPassed){
        if(afterLogin)return 1;
        return a==CheckPassed && b==CheckPassed ? 0 : 43;
    }
    if(a==CheckTimeout && b==CheckTimeout)return 40;
    if(a==CheckDNS || b==CheckDNS)return 41;
    return 42;
}
static inline int szuHttpStatus(const uint8_t *p,size_t n){
    if(!p || n<Trailer || n>MaxBody+Trailer || p[n-4]!='\n')return 0;
    int v=0;
    for(size_t i=n-3;i<n;i++){
        if(p[i]<'0'||p[i]>'9')return 0;
        v=v*10+p[i]-'0';
    }
    return v;
}
// 429 is an explicit stop on the authentication host only. Do not infer
// congestion from an arbitrary login refusal or an invalid TLS certificate.
static inline int transportCode(int exitCode,int status){
    if(status==429 || status==401 || status==403)return 44;
    if(status==408 || (status>=500 && status<=599) ||
       exitCode==6||exitCode==7||exitCode==28||exitCode==52||
       exitCode==55||exitCode==56)return 45;
    return 0;
}
static inline int nextStage(int stage){return stage>=6 ? 6 : stage+1;}
static inline int delaySeconds(int stage){
    const int delay[]={300,300,600,1200,2400,3600,7200};
    return stage>=0 && stage<=6 ? delay[stage] : 0;
}
static inline long long nextCheck(int attempts,int stage,long long last){
    if(attempts==3 || (!attempts&&!stage))return 0;
    return last+delaySeconds(stage);
}
static inline int retryGate(int attempts,int stage,long long last,long long now){
    if(attempts<0||attempts>3||stage<0||stage>6||last<0||last>253402300799LL||now<=0||
       (attempts==3&&stage)||(!attempts&&!stage)!=(last==0))return 48;
    if(attempts==3)return 23;
    return now<nextCheck(attempts,stage,last)?21:0;
}
