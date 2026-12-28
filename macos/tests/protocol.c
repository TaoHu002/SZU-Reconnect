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
    puts("SRun, retry, address, portal and HTTP validation tests passed.");
    return 0;
}
