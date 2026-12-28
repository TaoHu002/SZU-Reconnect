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
#ifdef BRIDGE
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
static inline NSDictionary *state(void){
    return decode([NSData dataWithContentsOfFile:@STATUS]);
}
// A malformed or missing state cannot safely grant a new login attempt.
static inline BOOL validState(NSDictionary *d){
    NSString *keys[]={@"attempts",@"last",@"time",@"code"};
    for(int i=0;i<4;i++){
        id n=GET(d,keys[i]);
        if(![n isKindOfClass:[NSNumber class]])return NO;
        const char *t=[n objCType];
        if(!t || !*t || !strchr("silq",t[0]) || t[1])return NO;
    }
    long long tries=VAL(d,@"attempts"),last=VAL(d,@"last"),stamp=VAL(d,@"time"),code=VAL(d,@"code");
    if(stamp<=0||stamp>253402300799LL||tries<0||tries>3||last<0||last>253402300799LL ||
       (tries==0)!=(last==0))return NO;
    switch(code){
        case 0:case 1:case 9:return tries==0;
        case 20:case 21:case 22:return tries>0;
        case 23:case 48:return tries==3;
        case 10:case 12:case 13:case 14:case 24:return YES;
        default:return NO;
    }
}
static inline NSData *initialState(void){
    return JSON((@{@"time":NUM(time(NULL)),@"code":NUM(9),@"attempts":NUM(0),@"last":NUM(0)}));
}
NSArray *interfaces(void);
NSString *address(NSString *nic);
int checkNIC(NSString *nic);
NSDictionary *diagnoseNIC(NSString *nic,NSString *expected);
int tick(void);
NSDictionary *secrets(void);
int control(int argc,char **argv);
int runUI(void);
BOOL admin(BOOL remove,NSData *payload);
