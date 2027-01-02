#pragma once
#include <fcntl.h>
#include <poll.h>
#include <net/if_dl.h>
#include <sys/socket.h>

// Test kernel route selection without sending data. A source-bound curl
// alone does not tell us whether an active tunnel owns the default path.
static BOOL selectedPath(NSString *ip,const struct sockaddr_in *dest){
    int fd=socket(AF_INET,SOCK_DGRAM,0);
    if(fd<0)return NO;
    struct sockaddr_in local={0};
    socklen_t n=sizeof local;
    struct in_addr expected;
    BOOL ok=inet_pton(AF_INET,UTF(ip),&expected)==1 &&
        !connect(fd,(const struct sockaddr *)dest,sizeof *dest) &&
        !getsockname(fd,(struct sockaddr *)&local,&n)&&local.sin_addr.s_addr==expected.s_addr;
    close(fd);return ok;
}
static struct sockaddr_in webPeer(struct in_addr address){
    return (struct sockaddr_in){.sin_len=sizeof(struct sockaddr_in),.sin_family=AF_INET,
                               .sin_port=htons(443),.sin_addr=address};
}
// Written only on the daemon's scheduler thread after both workers finish.
// These are the actual --resolve peers used in this round, never fixed
// third-party IPs that a split tunnel might route differently.
static struct sockaddr_in wanPeers[2];
static BOOL clearRoute(NSString *ip){
    return wanPeers[0].sin_addr.s_addr&&wanPeers[1].sin_addr.s_addr&&
        wanPeers[0].sin_addr.s_addr!=wanPeers[1].sin_addr.s_addr&&
        selectedPath(ip,&wanPeers[0])&&selectedPath(ip,&wanPeers[1]);
}
static BOOL traffic(NSString *nic,uint64_t *total){
    struct ifaddrs *list=NULL;
    if(getifaddrs(&list))return NO;
    BOOL ok=NO;
    for(struct ifaddrs *p=list;p;p=p->ifa_next){
        if(!p->ifa_addr||p->ifa_addr->sa_family!=AF_LINK||!p->ifa_data||
           strcmp(p->ifa_name,UTF(nic)))continue;
        struct if_data *data=p->ifa_data;
        *total=(uint64_t)data->ifi_ibytes+data->ifi_obytes;
        ok=YES;break;
    }
    freeifaddrs(list);return ok;
}
// Independent TCP checks have veto power only. Require two distinct public
// destinations, a normal path, no socket events and low interface traffic.
static BOOL quietPath(NSString *nic,NSString *ip){
    const char *hosts[]={"www.baidu.com","www.microsoft.com"};
    struct sockaddr_in dst[2]={0};
    uint64_t before=0,after=0;
    if(!traffic(nic,&before))return NO;
    NSMutableSet *seen=[NSMutableSet set];
    for(int i=0;i<2;i++){
        Answer data;
        if(!boundedLookup(hosts[i],0,&data))return NO;
        for(int k=0;k<data.count;k++){
            struct sockaddr_in r=webPeer(data.addr[k]);
            if(!selectedPath(ip,&r)||(i&&[seen containsObject:NUM(r.sin_addr.s_addr)]))return NO;
            if(!i)[seen addObject:NUM(r.sin_addr.s_addr)];
            if(!k)dst[i]=r;
        }
    }
    struct pollfd fds[2]={{-1,POLLOUT,0},{-1,POLLOUT,0}};
    BOOL silent=NO;
    for(int i=0;i<2;i++){
        int fd=fds[i].fd=socket(AF_INET,SOCK_STREAM,0);
        if(fd<0||fcntl(fd,F_SETFL,O_NONBLOCK)<0||
           connect(fd,(struct sockaddr *)&dst[i],sizeof dst[i])==0||errno!=EINPROGRESS)goto done;
    }
    silent=poll(fds,2,3200)==0&&selectedPath(ip,&dst[0])&&selectedPath(ip,&dst[1])&&
           traffic(nic,&after)&&after>=before&&after-before<262144;
done:
    for(int i=0;i<2;i++)if(fds[i].fd>=0)close(fds[i].fd);
    return silent;
}
