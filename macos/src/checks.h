#pragma once
#include <stdint.h>
#include <stddef.h>
#include <string.h>

// Only interface addresses in network byte order enter this check.
static inline int usableIPv4(const uint8_t *v){
    return v && v[0]!=0 && v[0]!=127 && v[0]<224 && !(v[0]==169 && v[1]==254);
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
