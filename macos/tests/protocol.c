#ifdef NDEBUG
#undef NDEBUG
#endif
#include "../src/srun.h"
#include "../src/checks.h"
#include <assert.h>
#ifdef NDEBUG
#error Offline scenario checks must be active
#endif
#include <stdio.h>
#include <string.h>
int main(void){
    char h[33],info[8192],sum[41];
    const char *key="0123456789abcdef0123456789abcdef01234567";
    assert(login_fields("123456","Test@01!","192.0.2.1","12",key,h,info,sum));
    assert(!strcmp(h,"58f77894e75d98bb85bff4fcce3567e9"));
    assert(!strcmp(sum,"1ac0b35866b6ea108f90d931a3894fb2585f701a"));
    assert(!login_fields("u","p","192.0.2.1","12","bad",h,info,sum));
    assert(!login_fields("u","p","192.0.2.1","12&x",key,h,info,sum));
    assert(!login_fields("u","","192.0.2.1","12",key,h,info,sum));
    assert(retry_state(0,0,123)==0);
    assert(retry_state(1,100,399)==21);
    assert(retry_state(2,100,400)==0);
    assert(retry_state(3,100,1000)==23);
    assert(retry_state(1,400,200)==21);
    assert(retry_state(1,0,100)==48);
    assert(retry_state(0,50,100)==48);
    assert(retry_state(-1,0,100)==48);
    assert(retry_state(4,100,100)==48);
    assert(retry_state(0,0,0)==48);
    const uint8_t unicast[]={192,0,2,9};
    const uint8_t invalid[][4]={{0,0,0,0},{0,3,4,5},{127,0,0,1},{169,254,3,4},{224,0,0,1},{255,255,255,255}};
    assert(usableIPv4(unicast)&&!usableIPv4(NULL));
    for(size_t i=0;i<sizeof invalid/sizeof *invalid;i++)assert(!usableIPv4(invalid[i]));
    const char *ip="192.0.2.9",*other="192.0.2.10",*offline="not_online_error";
    assert(portalResult("ok",ip,ip)==0);
    assert(portalResult("ok",other,ip)==12);
    assert(portalResult("ok",NULL,ip)==12);
    assert(portalResult(offline,"",ip)==11);
    assert(portalResult(offline,"0.0.0.0",ip)==11);
    assert(portalResult(offline,ip,ip)==11);
    assert(portalResult(offline,other,ip)==12);
    assert(portalResult(NULL,ip,ip)==12&&portalResult(offline,ip,NULL)==10);
    assert(replyOK((const uint8_t *)"\n204",4,204));
    assert(!replyOK((const uint8_t *)"x\n204",5,204));
    assert(replyOK((const uint8_t *)"hello\n200",9,200));
    assert(!replyOK((const uint8_t *)"test\n302",8,200));
    assert(!replyOK((const uint8_t *)"a\0x\n200",7,200));
    assert(!replyOK((const uint8_t *)"no",2,200));
    assert(!replyOK((const uint8_t *)"\n200",4,200));
    uint8_t longBody[MaxBody+5];
    memset(longBody,'x',sizeof longBody);
    memcpy(longBody+MaxBody,"\n200",4);
    assert(replyOK(longBody,MaxBody+4,200));
    assert(!replyOK(longBody,MaxBody+5,200));
    assert(szuHttpStatus((const uint8_t *)"html\n429",8)==429);
    assert(!szuHttpStatus((const uint8_t *)"x\n40x",5));
    assert(!szuHttpStatus(NULL,0));
    assert(!szuHttpStatus(longBody,MaxBody+5));
    assert(transportCode(0,429)==44 && transportCode(28,403)==44);
    assert(transportCode(0,401)==44 && transportCode(0,503)==45);
    assert(transportCode(6,0)==45 && transportCode(28,0)==45);
    assert(transportCode(60,0)==0 && transportCode(0,302)==0);
    // Any single working site is sufficient. A portal response alone
    // must never count as a successful recovery after submitting a login.
    for(int a=-3;a<=1;a++)for(int b=-3;b<=1;b++){
        if(!a||!b)continue;
        int pass=a==1||b==1;
        int failure=a==-2&&b==-2?40:a==-3||b==-3?41:42;
        assert(wanCode(a,b,0)==(pass?(a==b?0:43):failure));
        assert(wanCode(a,b,1)==(pass?1:failure));
    }
    uint8_t fake[]={198,18,1,1},real[]={10,1,2,3};
    assert(!portalAddress(fake)&&portalAddress(real));fake[1]=19;assert(!portalAddress(fake));
    assert(timeoutPhase(0,0,0)==CheckDNS);
    assert(timeoutPhase(.01,.05,0)==CheckRejected);
    assert(timeoutPhase(.01,0,200)==CheckRejected);
    assert(timeoutPhase(.01,0,0)==CheckTimeout);
    const int delays[]={300,600,1200,2400,3600,7200,7200};
    int stage=0;
    for(int i=0;i<7;i++){
        stage=nextStage(stage);
        assert(delaySeconds(stage)==delays[i]);
        for(int tries=0;tries<3;tries++){
            assert(retryGate(tries,stage,100,100+delays[i]-1)==21);
            assert(retryGate(tries,stage,100,100+delays[i])==0);
            assert(retryGate(tries,stage,100,50)==21);
        }
    }
    assert(retryGate(3,1,100,10000)==48);
    assert(retryGate(0,7,100,10000)==48);
    assert(retryGate(0,1,0,10000)==48);
    assert(retryGate(0,1,INT64_MAX,10000)==48);
    assert(nextCheck(3,0,100)==0 && nextCheck(0,0,0)==0);
    puts("SRun, retry, IPv4, portal, HTTP, transport and dual WAN tests passed.");
    return 0;
}
