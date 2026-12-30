#pragma once
#include <dns_sd.h>
#include <poll.h>
// Ask the system resolver for this interface. Do not send a password or
// retry a submission while resolving. The hostname and TLS checks stay intact.
typedef struct {uint32_t index;struct in_addr addr;int done;} Answer;
static void answer(DNSServiceRef ref,DNSServiceFlags flags,uint32_t index,
    DNSServiceErrorType error,const char *host,const struct sockaddr *address,uint32_t ttl,void *ctx){
    (void)ref;(void)host;(void)ttl;
    Answer *a=ctx;
    a->done=!(flags&kDNSServiceFlagsMoreComing);
    if(error||!(flags&kDNSServiceFlagsAdd)||!address||address->sa_family!=AF_INET||
       (index&&index!=a->index))return;
    struct in_addr candidate=((const struct sockaddr_in *)address)->sin_addr;
    if(portalAddress((const uint8_t *)&candidate))a->addr=candidate;
}
static NSString *scopedAddress(NSString *ip){
    NSString *nic=nil;
    for(NSDictionary *d in interfaces())if(EQ(textval(d,@"ip"),ip)){
        if(nic)return nil;
        nic=textval(d,@"nic");
    }
    if(!nic||!EQ(address(nic),ip))return nil;
    uint32_t index=if_nametoindex(UTF(nic));
    Answer data={.index=index};
    DNSServiceRef ref=NULL;
    if(!index||DNSServiceGetAddrInfo(&ref,0,index,kDNSServiceProtocol_IPv4,
        "net.szu.edu.cn",answer,&data))return nil;
    struct pollfd event={DNSServiceRefSockFD(ref),POLLIN,0};
    for(int i=0;i<4&&!data.done&&!data.addr.s_addr;i++){
        if(event.fd<0||poll(&event,1,i?100:1400)<=0||!(event.revents&POLLIN)||DNSServiceProcessResult(ref))break;
    }
    DNSServiceRefDeallocate(ref);
    char buf[INET_ADDRSTRLEN];
    if(!data.addr.s_addr||!inet_ntop(AF_INET,&data.addr,buf,sizeof buf)||!EQ(address(nic),ip))return nil;
    return S(buf);
}
