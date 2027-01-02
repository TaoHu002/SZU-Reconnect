// The job is short-lived. UI checks run on isolated worker threads.
// No SSID, gateway or portal address belongs in public status or history.
#include "profile.h"
#ifndef BRIDGE
#import <CoreWLAN/CoreWLAN.h>
#import <SystemConfiguration/SystemConfiguration.h>
#endif
static _Thread_local LinkBinding active;
static _Thread_local int linkIssue;
static int linkMode(void){return bindingMode(&active);}
static NSString *authAddress(NSString *local){
    return linkMode()==2?(active.exitIP[0]?S(active.exitIP):nil):local;
}
int networkKind(NSString *nic){
    if(!boundedText(nic)||!validInterface(UTF(nic)))return -1;
    NSArray *all=(__bridge_transfer NSArray *)SCNetworkInterfaceCopyAll();
    for(id item in all){
        SCNetworkInterfaceRef dev=(__bridge SCNetworkInterfaceRef)item;
        if(!EQ((__bridge NSString *)SCNetworkInterfaceGetBSDName(dev),nic))continue;
        NSString *type=(__bridge NSString *)SCNetworkInterfaceGetInterfaceType(dev);
        if(EQ(type,(__bridge NSString *)kSCNetworkInterfaceTypeIEEE80211))return 1;
        if(EQ(type,(__bridge NSString *)kSCNetworkInterfaceTypeEthernet))return 0;
    }
    return -1;
}
static NSString *currentSSID(NSString *nic){
    CWInterface *dev=[[CWWiFiClient sharedWiFiClient] interfaceWithName:nic];
    NSData *ssid=[dev ssidData];
    if(!ssid.length||ssid.length>32)return nil;
    const unsigned char *bytes=ssid.bytes;char buf[65]={0};
    for(size_t i=0;i<ssid.length;i++)snprintf(buf+i*2,3,"%02x",bytes[i]);
    return S(buf);
}
static NSString *currentGateway(NSString *nic){
    // Per-service IPv4, so a VPN's global gateway cannot replace the LAN.
    NSArray *pattern=@[@"State:/Network/Service/[^/]+/IPv4"];
    NSDictionary *values=(__bridge_transfer NSDictionary *)SCDynamicStoreCopyMultiple(NULL,NULL,(__bridge CFArrayRef)pattern);
    NSString *result=nil;
    for(id obj in [values allValues]){
        if(![obj isKindOfClass:[NSDictionary class]]||!EQ(textval(obj,@"InterfaceName"),nic))continue;
        NSString *gw=textval(obj,@"Router");
        if(!boundedText(gw)||!profileIPv4(UTF(gw))||(result&&!EQ(gw,result)))return nil;
        result=gw;
    }
    return result;
}
static NSString *formattedLink(const LinkBinding *p){
    char text[128];return bindingFormat(p,text)?S(text):nil;
}
NSString *selectLink(NSString *nic,int mode){
    int kind=networkKind(nic);
    if(kind<0||mode<0||mode>2||(mode!=2&&mode!=kind))return nil;
    LinkBinding p={0};strcpy(p.nic,UTF(nic));
    if(kind){
        NSString *wireless=currentSSID(nic);if(!wireless)return nil;
        strcpy(p.ssid,UTF(wireless));
    }
    if(mode==2){
        NSString *gateway=currentGateway(nic);if(!gateway)return nil;
        strcpy(p.gateway,UTF(gateway));
    }
    return formattedLink(&p);
}
// Display only the SSID captured with this selection. Never use its
// display spelling for comparison, DNS, logging or as a format string.
NSString *wirelessLabel(NSString *binding){
    LinkBinding p;
    if(!boundedText(binding)||!bindingParse(UTF(binding),1,&p)||!p.ssid[0])return @"Wi-Fi（待确认）";
    unsigned char raw[32]={0};size_t count=strlen(p.ssid)/2;
    for(size_t i=0;i<count;i++){
        unsigned value;
        if(sscanf(p.ssid+2*i,"%2x",&value)!=1 || value<32 || value==127)return @"Wi-Fi";
        raw[i]=(unsigned char)value;
    }
    NSString *name=STR([NSData dataWithBytes:raw length:count]);
    if(!boundedText(name))return @"Wi-Fi";
    NSRegularExpression *invalid=[NSRegularExpression regularExpressionWithPattern:@"[\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}]" options:0 error:NULL];
    if(!invalid||[invalid firstMatchInString:name options:0 range:NSMakeRange(0,[name length])])return @"Wi-Fi";
    return name;
}
static int linkCheck(const LinkBinding *p,NSString *nic){
    if(!EQ(nic,S(p->nic)))return 16;
    int kind=networkKind(nic);
    return verifyLink(p,kind,kind==1?UTF(currentSSID(nic)):NULL,p->gateway[0]?UTF(currentGateway(nic)):NULL);
}
static NSString *beginLink(NSString *binding,BOOL draft){
    active=(LinkBinding){0};linkIssue=0;
    LinkBinding p;
    if(!boundedText(binding)||!bindingParse(UTF(binding),draft,&p))return nil;
    active=p;return S(p.nic);
}
BOOL verifyLinkSelection(NSString *binding,NSString *nic,NSString *ip){
    LinkBinding previous=active;int oldIssue=linkIssue;
    BOOL ok=EQ(beginLink(binding,NO),nic)&&EQ(address(nic),ip)&&profileIPv4(UTF(ip));
    active=previous;linkIssue=oldIssue;return ok;
}
