#include "srun.h"
#include <stdio.h>
#include <stdint.h>
#include <string.h>
#include <stdlib.h>
#ifdef _WIN32
// Test-only adapter for running the identical protocol code on Windows.
#include <windows.h>
#include <bcrypt.h>
static int mac(const char *key,const char *data,unsigned char *out){
    BCRYPT_ALG_HANDLE h=NULL;
    if(BCryptOpenAlgorithmProvider(&h,key?BCRYPT_MD5_ALGORITHM:BCRYPT_SHA1_ALGORITHM,
        NULL,key?BCRYPT_ALG_HANDLE_HMAC_FLAG:0))return -1;
    int rc=BCryptHash(h,(PUCHAR)key,key?(ULONG)strlen(key):0,(PUCHAR)data,
                    (ULONG)strlen(data),out,key?16:20);
    BCryptCloseAlgorithmProvider(h,0);return rc;
}
#else
#ifdef BRIDGE
extern void CCHmac(uint32_t, const void *,size_t,const void *,size_t,void *);
extern unsigned char *CC_SHA1(const void *,uint32_t,unsigned char *);
#define kCCHmacAlgMD5 1
#else
#include <CommonCrypto/CommonCrypto.h>
#endif
static int mac(const char *key,const char *data,unsigned char *out){
    if(key)CCHmac(kCCHmacAlgMD5,key,strlen(key),data,strlen(data),out);
    else CC_SHA1(data,(uint32_t)strlen(data),out);
    return 0;
}
#endif

static void hex(char *out,const unsigned char *bytes,size_t n){
    static const char table[]="0123456789abcdef";
    for(size_t i=0;i<n;i++){out[i*2]=table[bytes[i]>>4];out[i*2+1]=table[bytes[i]&15];}
    out[2*n]=0;
}
static int escape(const char *input,char *out){
    if(!input||!*input||strlen(input)>512)return 0;
    for(const unsigned char *s=(const unsigned char *)input;*s;s++){
        if(*s<32)return 0;
        if(*s=='"'||*s=='\\')*out++='\\';
        *out++=(char)*s;
    }
    *out=0;return 1;
}
// SRun SRBX1 serialization. The supported Macs and Windows test host are little-endian.
static void pack(const char *body,const char *token,char *info){
    const char *alphabet="LVoJPiCN2R8G90yg+hmFHuacZ1OWMnrsSTXkYpUq/3dlbfKwv6xztjI7DeBE45QA";
    size_t len=strlen(body),count=(len+3)/4+1;
    uint32_t words[1026]={0},key[4]={0};memcpy(key,token,16);
    memcpy(words,body,len);words[count-1]=(uint32_t)len;
    uint32_t sum=0,z=words[count-1];
    for(size_t n=6+52/count;n;n--){
        sum+=0x9e3779b9u;
        for(size_t j=0;j<count;j++){
            uint32_t y=words[(j+1)%count];
            z=words[j]+=((z>>5)^(y<<2))+(((y>>3)^(z<<4))^(sum^y))+
                        (key[(j^(sum>>2))&3]^z);
        }
    }
    const unsigned char *p=(unsigned char *)words;
    memcpy(info,"{SRBX1}",7);info+=7;
    for(size_t i=0;i<count*4;i+=3){
        size_t left=4*count-i;
        uint32_t v=((uint32_t)p[i]<<16)|(left>1?(p[i+1]<<8):0)|(left>2?p[i+2]:0);
        *info++=alphabet[v>>18];*info++=alphabet[(v>>12)&63];
        *info++=left>1?alphabet[(v>>6)&63]:'=';*info++=left>2?alphabet[v&63]:'=';
    }
    *info=0;
}
int login_fields(const char *user,const char *pass,const char *ip,const char *ac,
                 const char *token,char digest[33],char info[8192],char check[41]){
    char u[1025],p[1025],json[4096],sig[12288];
    unsigned char out[20];
    if(!escape(user,u)||!escape(pass,p)||!ip||!ac||!token||strlen(token)<32||
       strlen(token)>128||strspn(token,"abcdefABCDEF0123456789")!=strlen(token)||
       strlen(ip)>15||!strlen(ip)||strspn(ip,"0123456789.")!=strlen(ip)||
       strlen(ac)>6||!strlen(ac)||strspn(ac,"0123456789")!=strlen(ac))return 0;
    if(mac(token,pass,out))return 0;
    hex(digest,out,16);
    int n=snprintf(json,sizeof json,"{\"username\":\"%s\",\"password\":\"%s\",\"ip\":\"%s\",\"acid\":\"%s\",\"enc_ver\":\"srun_bx1\"}",u,p,ip,ac);
    if(n<0||(size_t)n>=sizeof json)return 0;
    pack(json,token,info);
    n=snprintf(sig,sizeof sig,"%s%s%s%s%s%s%s%s%s200%s0%s%s",token,user,token,digest,token,ac,token,ip,token,token,token,info);
    if(n<0||(size_t)n>=sizeof sig||mac(NULL,sig,out))return 0;
    hex(check,out,20);return 1;
}
int retry_state(int attempts,long long last,long long now){
    if(attempts<0||attempts>3||last<0||now<=0||(attempts==0)!=(last==0))return 48;
    if(attempts==3)return 23;
    if(attempts && (last>now || now-last<300))return 21;
    return 0;
}
