#pragma once
#ifdef BRIDGE
#include "macbridge.h"
#else
#import <Cocoa/Cocoa.h>
#import <Security/Security.h>
#endif
#include <sys/types.h>
#include <sys/stat.h>
#include <unistd.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include "checks.h"
#ifdef BRIDGE
@interface NSFileHandle (SZUFileDescriptor)
-(int)fileDescriptor;
@end
@interface NSNumber (SZUStateTypes)
-(const char *)objCType;
@end
@interface NSPopUpButton (SZUSelect)
-(void)selectItemAtIndex:(long)index;
@end
#endif

#define BASE "/Library/Application Support/SZUReconnect"
#define TOOL BASE "/SZUReconnect"
#define LABEL "io.szunet.reconnect"
#define PLIST "/Library/LaunchDaemons/" LABEL ".plist"
#define JOURNAL BASE "/checks.json"
#define STATUS BASE "/status.json"
#define NETFILE BASE "/interface"
#define SERVICE "io.szunet.reconnect.credentials.v1"
#define ITEM "campus"
#define HOST @"https://net.szu.edu.cn/"
#define S(x) [NSString stringWithUTF8String:(x)]
#define F(...) [NSString stringWithFormat:__VA_ARGS__]
#define EQ(x,y) [(x) isEqualToString:(y)]
#define UTF(x) [(x) UTF8String]
#define DATA(x) [(x) dataUsingEncoding:4]
#define STR(x) [[NSString alloc] initWithData:(x) encoding:4]
#define GET(d,k) [(d) objectForKey:(k)]
#define NUM(x) [NSNumber numberWithLongLong:(long long)(x)]
#define VAL(d,k) [GET((d),(k)) longLongValue]
#define JSON(d) [NSJSONSerialization dataWithJSONObject:(d) options:0 error:NULL]
static inline NSString *textval(id d, NSString *key){
    id x=GET(d,key);
    return [x isKindOfClass:[NSString class]] ? x : @"";
}
static inline BOOL boundedText(NSString *s){
    if(![s length]||[s length]>512)return NO;
    NSData *data=DATA(s);const char *bytes=UTF(s);
    return bytes && [data length]>0 && [data length]<=512 && [data length]==strlen(bytes);
}
static inline NSDictionary *decode(NSData *data){
    if(!data || [data length]==0 || [data length]>65536)return nil;
    id obj=[NSJSONSerialization JSONObjectWithData:data options:0 error:NULL];
    return [obj isKindOfClass:[NSDictionary class]] ? obj : nil;
}
// Classify only explicit API error fields. Never include this text in the
// public status file. Credential and rate-limit messages take precedence.
static inline int authResponse(NSDictionary *reply){
    if(!reply)return 0;
    NSString *why=F(@"%@ %@ %@ %@ %@ %@ %@",GET(reply,@"error"),GET(reply,@"error_msg"),
                   GET(reply,@"res"),GET(reply,@"ecode"),GET(reply,@"message"),GET(reply,@"suc_msg"),GET(reply,@"msg"));
    NSString *patterns[]={
        @"(?i)(密码|验证码|欠费|冻结|锁定|被锁|禁用|受限|频繁|次数过多|次数超限|并发|已达上限|用户不存在|二次验证|人机验证|扫码|动态口令|账号错误|帐号错误|password|captcha|locked|disabled|frozen|too many|rate.?limit|\\b429\\b|E2531|E2553)",
        @"(?i)(服务繁忙|系统繁忙|服务不可用|服务器超时|连接超时|server busy|service unavailable|gateway timeout|timed? ?out)"
    };
    for(int i=0;i<2;i++){
        NSRegularExpression *re=[NSRegularExpression regularExpressionWithPattern:patterns[i] options:0 error:NULL];
        if([re firstMatchInString:why options:0 range:NSMakeRange(0,[why length])])return 44+i;
    }
    NSRegularExpression *denial=[NSRegularExpression regularExpressionWithPattern:
        @"(?i)(认证失败|登录失败|login_error|login.failed|auth.failed|invalid.user|verification.code|too.many|\\botp\\b)"
        options:0 error:NULL];
    if([denial firstMatchInString:why options:0 range:NSMakeRange(0,[why length])])return 44;
    return 0;
}
static inline BOOL confirmedReply(NSDictionary *d){
    NSString *error=textval(d,@"error").lowercaseString,*res=textval(d,@"res").lowercaseString;
    BOOL accepted=EQ(res,@"ok")||EQ(res,@"success")||EQ(res,@"login_ok");
    return (EQ(error,@"ok")||EQ(error,@"success"))?(!res.length||accepted):(!error.length&&accepted);
}
static inline int challengeSignal(NSDictionary *d){
    int known=authResponse(d);if(known)return known;
    NSString *error=textval(d,@"error").lowercaseString,*result=textval(d,@"res").lowercaseString;
    if((error.length&&!EQ(error,@"ok")&&!EQ(error,@"success"))||
       EQ(result,@"fail")||EQ(result,@"error")||EQ(result,@"denied"))return 44;
    return 0;
}
static inline int loginSignal(NSDictionary *d){
    if(!d)return 0;
    int signal=authResponse(d);if(signal)return signal;
    if(confirmedReply(d)||EQ(textval(d,@"error"),@"ip_already_online_error"))return 0;
    return GET(d,@"error")||GET(d,@"res")||GET(d,@"error_msg")||GET(d,@"msg") ? 44 : 0;
}
static inline NSDictionary *state(void){
    return decode([NSData dataWithContentsOfFile:@STATUS]);
}
// Missing or damaged retry records must never grant a new attempt.
// Read old four-field records but reject any partially written extension.
static inline BOOL integerField(NSDictionary *d, NSString *key){
    id n=GET(d,key);
    if(![n isKindOfClass:[NSNumber class]])return NO;
    const char *t=[n objCType];
    return t && *t && strchr("silq",t[0]) && !t[1];
}
static inline BOOL validState(NSDictionary *d);
static inline NSData *resetState(NSDictionary *prior,BOOL same);
#include "guard.h"
static inline BOOL validState(NSDictionary *d){
    if(![d isKindOfClass:[NSDictionary class]])return NO;
    NSString *keys[]={@"attempts",@"last",@"time",@"code",@"stage",@"retryAt",
                      @"healthy",@"a",@"b",@"hold"};
    BOOL modern=NO;
    for(int k=4;k<10;k++)if(GET(d,keys[k]))modern=YES;
    for(int k=0;k<(modern?10:4);k++)if(!integerField(d,keys[k]))return NO;
    // Validate every outer numeric field before nested checks read it.
    if(!validGuard(d))return NO;
    NSString *metadata[]={@"version",@"events",@"guardReason",@"completed"};
    const int maximum[]={999999,63,GuardUnsent,1};
    for(int i=0;i<4;i++){
        NSString *key=metadata[i];
        if(GET(d,key)&&(!integerField(d,key)||VAL(d,key)<0||VAL(d,key)>maximum[i]))return NO;
    }
    if(GET(d,@"link")&&(!integerField(d,@"link")||VAL(d,@"link")<0||VAL(d,@"link")>2))return NO;
    if(VAL(d,@"version")>=160&&!GET(d,@"guard"))return NO;
    long long tries=VAL(d,@"attempts"),last=VAL(d,@"last"),stamp=VAL(d,@"time"),code=VAL(d,@"code");
    long long stage=VAL(d,@"stage"),healthy=VAL(d,@"healthy"),hold=VAL(d,@"hold");
    long long a=VAL(d,@"a"),b=VAL(d,@"b");
    if(stamp<=0||stamp>253402300799LL||tries<0||tries>3||stage<0||stage>6||
       retryGate((int)tries,(int)stage,last,stamp)==48)return NO;
    if(modern){
        if(healthy<0||healthy>253402300799LL||a<CheckDNS||b<CheckDNS||a>1||b>1||
           VAL(d,@"retryAt")!=nextCheck((int)tries,(int)stage,last)||
           (hold!=0&&hold!=23&&hold!=44&&hold!=48)||(tries==3)!=(hold!=0))return NO;
        if(code==0||code==1||code==40||code==41||code==42||code==43){
            if(!a||!b||wanCode((int)a,(int)b,code==1)!=code)return NO;
        }else if(a||b)return NO;
    }
    switch(code){
        case 0:case 1:case 43:return tries==0&&stage==0&&(!modern||healthy==stamp)&&(modern||code!=43);
        case 9:return modern?healthy==0:tries==0;
        case 20:case 22:return tries>0;
        case 21:return tries>0||stage>0;
        case 23:case 48:return tries==3&&(!modern||hold==code);
        case 44:return modern&&hold==44;
        case 45:return modern&&stage>0;
        case 40:case 41:case 42:return modern;
        case 10:case 12:case 13:case 14:case 15:case 16:case 17:case 24:return YES;
        default:return NO;
    }
}
static inline int holdReason(NSDictionary *prior){
    if(VAL(prior,@"attempts")!=3)return 0;
    if(GET(prior,@"hold"))return (int)VAL(prior,@"hold");
    return VAL(prior,@"code")==48?48:23;
}
static inline NSDictionary *record(long long stamp,int code,int tries,long long last,
                                    int stage,int hold,long long healthy,int a,int b){
    return @{@"time":NUM(stamp),@"code":NUM(code),@"attempts":NUM(tries),@"last":NUM(last),
        @"stage":NUM(stage),@"hold":NUM(hold),@"retryAt":NUM(nextCheck(tries,stage,last)),
        @"healthy":NUM(healthy),@"a":NUM(a),@"b":NUM(b)};
}
static inline NSData *resetState(NSDictionary *prior,BOOL same){
    // A moved interface or a fresh install has no WAN observation yet.
    long long now=time(NULL);
    if(!same)return JSON(record(now,9,0,0,0,0,0,0,0));
    if(!validState(prior))return JSON(record(now,48,3,now,0,48,0,0,0));
    return JSON(record(now,9,(int)VAL(prior,@"attempts"),VAL(prior,@"last"),
                      (int)VAL(prior,@"stage"),holdReason(prior),0,0,0));
}
static inline NSData *initialState(void){return resetState(nil,NO);}
NSArray *interfaces(void);
int networkKind(NSString *nic);
NSString *selectLink(NSString *nic,int mode);
NSString *wirelessLabel(NSString *binding);
BOOL verifyLinkSelection(NSString *binding,NSString *nic,NSString *ip);
NSDictionary *checkLink(NSString *binding,NSString *expected);
NSDictionary *inspectLink(NSString *binding,NSString *expected);
NSString *address(NSString *nic);
int checkNIC(NSString *nic);
int tick(void);
NSDictionary *secrets(void);
int control(int argc,char **argv);
int runUI(void);
BOOL admin(BOOL remove,NSData *payload);
