#pragma once
#include "checks.h"
#include <stdio.h>
#include <string.h>
// Fixed-size, private interface selector. Validate again in the helper and
// on every launch. Blank + carrier signals an unconfirmed local selection.
typedef struct { char nic[16],ssid[65],gateway[16],exitIP[16]; } LinkBinding;
static inline int validInterface(const char *name){
    return name&&!strncmp(name,"en",2)&&name[2]&&strlen(name)<16&&strspn(name+2,"0123456789")==strlen(name+2);
}
static inline int profileIPv4(const char *s){
    uint8_t bytes[4];
    if(!s)return 0;
    for(int i=0;i<4;i++){
        unsigned value=0,count=0;
        if(*s=='0'&&s[1]>='0'&&s[1]<='9')return 0;
        while(*s>='0'&&*s<='9'){
            if(++count>3)return 0;
            value=10*value+(*s++-'0');
        }
        if(!count||value>255||*s!=(i==3?0:'.'))return 0;
        bytes[i]=(uint8_t)value;
        if(i<3)s++;
    }
    return portalAddress(bytes);
}
static inline int bindingFormat(const LinkBinding *p,char out[128]){
    if(!validInterface(p->nic))return 0;
    int n=p->ssid[0]||p->gateway[0]?snprintf(out,128,"N1|%s|%s|%s|%s",p->nic,p->ssid,p->gateway,p->exitIP):
        snprintf(out,128,"%s",p->nic);
    return n>0&&n<128;
}
static inline int bindingParse(const char *s,int draft,LinkBinding *p){
    *p=(LinkBinding){0};
    if(!s||strlen(s)>=128)return 0;
    if(validInterface(s)){strcpy(p->nic,s);return 1;}
    if(strncmp(s,"N1|",3))return 0;
    const char *start=s+3;
    char *fields[]={p->nic,p->ssid,p->gateway,p->exitIP};
    size_t limits[]={sizeof p->nic,sizeof p->ssid,sizeof p->gateway,sizeof p->exitIP};
    for(unsigned i=0;i<4;i++){
        const char *end=i==3?start+strlen(start):strchr(start,'|');
        if(!end||(size_t)(end-start)>=limits[i])return 0;
        memcpy(fields[i],start,(size_t)(end-start));start=end+1;
    }
    size_t n=strlen(p->ssid);
    if(!validInterface(p->nic)||n%2||strspn(p->ssid,"0123456789abcdef")!=n)return 0;
    if(!p->gateway[0])return n&&!p->exitIP[0];
    return profileIPv4(p->gateway)&&((draft&&!p->exitIP[0])||
        (profileIPv4(p->exitIP)&&strcmp(p->gateway,p->exitIP)));
}
static inline int bindingMode(const LinkBinding *p){return p->gateway[0]?2:p->ssid[0]?1:0;}
static inline int confirmExit(LinkBinding *p,const char *local,const char *observed){
    if(!profileIPv4(local)||!profileIPv4(observed))return 0;
    if(!p->gateway[0])return !strcmp(local,observed);
    if(!strcmp(observed,local)||!strcmp(observed,p->gateway)||
       (p->exitIP[0]&&strcmp(p->exitIP,observed)))return 0;
    strcpy(p->exitIP,observed);return 1;
}
static inline int verifyLink(const LinkBinding *p,int kind,const char *ssid,const char *gateway){
    if(kind<0||!!p->ssid[0]!=kind)return 16;
    if(kind&&(!ssid||!*ssid))return 15;
    if(kind&&strcmp(p->ssid,ssid))return 16;
    if(p->gateway[0]&&(!gateway||strcmp(p->gateway,gateway)))return 16;
    return 0;
}
