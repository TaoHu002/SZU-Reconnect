#pragma once
#include <dns_sd.h>
#include <poll.h>
// Ask the system resolver for this interface. Do not send a password or
// retry a submission while resolving. The hostname and TLS checks stay intact.
enum { MaxAddresses=32 };
typedef struct {
    uint32_t index;
    struct in_addr addr[MaxAddresses];
    int count,done,invalid;
} Answer;
static void answer(DNSServiceRef ref,DNSServiceFlags flags,uint32_t index,
    DNSServiceErrorType error,const char *host,const struct sockaddr *address,uint32_t ttl,void *ctx){
    (void)ref;(void)host;(void)ttl;
    Answer *a=ctx;
    a->done=!(flags&kDNSServiceFlagsMoreComing);
    if(error||!(flags&kDNSServiceFlagsAdd)||!address||address->sa_family!=AF_INET||
       (a->index&&index&&index!=a->index)||a->count>=MaxAddresses){
        a->invalid=1;return;
    }
    struct in_addr candidate=((const struct sockaddr_in *)address)->sin_addr;
    if(a->index?portalAddress((const uint8_t *)&candidate):publicDestination((const uint8_t *)&candidate))
        a->addr[a->count++]=candidate;
    else a->invalid=1;
}
// Index zero observes the normal system DNS view for public sites. A mixed,
// incomplete or oversized answer can never authorize a protective logout.
static BOOL boundedLookup(const char *host,uint32_t index,Answer *data){
    *data=(Answer){.index=index};
    DNSServiceRef ref=NULL;
    if(DNSServiceGetAddrInfo(&ref,0,index,kDNSServiceProtocol_IPv4,host,answer,data))return NO;
    struct pollfd event={DNSServiceRefSockFD(ref),POLLIN,0};
    for(int i=0;i<4&&!data->done;i++){
        if(event.fd<0||poll(&event,1,i?100:1400)<=0||!(event.revents&POLLIN)||DNSServiceProcessResult(ref))break;
    }
    DNSServiceRefDeallocate(ref);
    return data->count>0&&(index||(data->done&&!data->invalid));
}
static NSString *scopedAddress(NSString *ip){
    NSString *nic=nil;
    for(NSDictionary *d in interfaces())if(EQ(textval(d,@"ip"),ip)){
        if(nic)return nil;
        nic=textval(d,@"nic");
    }
    if(!nic||!EQ(address(nic),ip))return nil;
    uint32_t index=if_nametoindex(UTF(nic));
    Answer data;
    if(!index||!boundedLookup("net.szu.edu.cn",index,&data))return nil;
    char buf[INET_ADDRSTRLEN];
    if(!inet_ntop(AF_INET,&data.addr[data.count-1],buf,sizeof buf)||!EQ(address(nic),ip))return nil;
    return S(buf);
}
