#pragma once
#include <netdb.h>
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
static BOOL clearRoute(NSString *ip){
    struct sockaddr_in r={.sin_len=sizeof r,.sin_family=AF_INET,.sin_port=htons(443)};
    r.sin_addr.s_addr=htonl(0x01010101);
    if(!selectedPath(ip,&r))return NO;
    r.sin_addr.s_addr=htonl(0xdf050505);
    return selectedPath(ip,&r);
}
static BOOL publicPeer(uint32_t raw){
    uint32_t v=ntohl(raw),a=v>>24,b=(v>>16)&255;
    return a&&a!=10&&a!=127&&a<224&&!(a==100&&b>=64&&b<=127)&&
        !(a==169&&b==254)&&!(a==172&&b>=16&&b<=31)&&
        !(a==192&&(b==0||b==168||(v>>8)==0xc05863))&&
        !(a==198&&(b==18||b==19||(v>>8)==0xc63364))&&(v>>8)!=0xcb0071;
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
    struct addrinfo hints={.ai_family=AF_INET,.ai_socktype=SOCK_STREAM};
    struct sockaddr_in dst[2]={0};
    uint64_t before=0,after=0;
    if(!traffic(nic,&before))return NO;
    NSMutableSet *seen=[NSMutableSet set];
    for(int i=0;i<2;i++){
        struct addrinfo *list=NULL;
        if(getaddrinfo(hosts[i],"443",&hints,&list)||!list)return NO;
        BOOL ok=YES;
        for(struct addrinfo *p=list;p;p=p->ai_next){
            struct sockaddr_in *r=(struct sockaddr_in *)p->ai_addr;
            if(!r||p->ai_addrlen!=sizeof *r||!publicPeer(r->sin_addr.s_addr)||!selectedPath(ip,r)||
               (i&&[seen containsObject:NUM(r->sin_addr.s_addr)])){ok=NO;break;}
            if(!i)[seen addObject:NUM(r->sin_addr.s_addr)];
            if(p==list)dst[i]=*r;
        }
        freeaddrinfo(list);if(!ok)return NO;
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
