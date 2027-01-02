#ifdef NDEBUG
#undef NDEBUG
#endif
#import "../src/common.h"
#include <assert.h>
#include "../src/journal.h"
#include "../src/update.h"
#ifdef NDEBUG
#error Offline scenario checks must be active
#endif

// Pure state fixtures. Do not read the live status, network or keychain.
int main(void){
    @autoreleasepool {
        assert(validState(decode(initialState())));
        assert(boundedText(@"用户@校园"));
        assert(!boundedText(@"") && !boundedText(nil));
        assert(!boundedText(STR([NSData dataWithBytes:"a\0b" length:3])));
        assert(!validState(nil));
        assert(!validState(decode(DATA(@"{}"))));
        assert(!validState(decode(DATA(@"{bad"))));
        assert(!validState(decode(DATA(@"{\"code\":0,\"time\":1,\"last\":0,\"attempts\":false}"))));
        assert(!validState(decode(DATA(@"{\"code\":0,\"time\":1,\"last\":0,\"attempts\":null}"))));
        assert(!validState(decode(DATA(@"{\"code\":0,\"time\":1,\"last\":0,\"attempts\":\"0\"}"))));
        assert(!validState(decode(DATA(@"{\"code\":0,\"time\":1,\"last\":0,\"attempts\":0.5}"))));
        assert(!validState(decode(DATA(@"{\"code\":23,\"time\":1,\"last\":0,\"attempts\":0}"))));
        assert(validState(decode(DATA(@"{\"code\":20,\"time\":10,\"last\":10,\"attempts\":1}"))));
        assert(validState(decode(DATA(@"{\"code\":48,\"time\":10,\"last\":10,\"attempts\":3}"))));
        NSDictionary *good=record(1000,0,0,0,0,0,1000,1,1);
        assert(validState(decode(JSON(good))));
        assert(!validState(record(1000,0,0,0,0,0,1000,1,-1)));
        assert(!validState(record(1000,1,0,0,0,0,1000,-1,-2)));
        assert(validState(record(1000,43,0,0,0,0,1000,-1,1)));
        assert(validState(record(1000,1,0,0,0,0,1000,-1,1)));
        assert(validState(record(1000,40,2,900,0,0,780,-2,-2)));
        assert(!validState(record(1000,40,2,900,0,0,780,-2,-1)));
        assert(validState(record(1000,41,0,0,0,0,0,-3,-1)));
        assert(validState(record(1000,42,0,0,0,0,0,-2,-1)));
        assert(!validState(record(1000,44,3,900,0,0,0,0,0)));
        assert(!validState(record(1000,23,3,900,0,44,0,0,0)));
        assert(!validState(record(1000,45,0,0,0,0,0,0,0)));
        assert(!validState(decode(DATA(@"{\"code\":9,\"time\":1,\"last\":0,\"attempts\":0,\"stage\":0}"))));
        NSDictionary *reset=decode(resetState(good,YES));
        assert(validState(reset)&&VAL(reset,@"code")==9&&!VAL(reset,@"a")&&!VAL(reset,@"healthy"));
        NSDictionary *locked=record(1000,44,3,900,0,44,0,0,0);
        reset=decode(resetState(locked,YES));
        assert(validState(reset)&&VAL(reset,@"code")==9&&holdReason(reset)==44);
        assert(!holdReason(decode(resetState(locked,NO))));
        assert(holdReason(decode(resetState(nil,YES)))==48);
        NSDictionary *slow=record(1000,45,0,900,4,0,350,0,0);
        reset=decode(resetState(slow,YES));
        assert(validState(reset)&&VAL(reset,@"stage")==4&&VAL(reset,@"retryAt")==3300);
        NSDictionary *legacy=decode(DATA(@"{\"code\":23,\"time\":10,\"last\":10,\"attempts\":3}"));
        assert(holdReason(decode(resetState(legacy,YES)))==23);
        assert(authResponse(@{@"error_msg":@"服务繁忙"})==45);
        assert(authResponse(@{@"error_msg":@"password failed, server busy"})==44);
        assert(authResponse(@{@"error_msg":@"请输入验证码"})==44);
        assert(authResponse(@{@"ecode":NUM(429)})==44);
        assert(authResponse(@{@"error":@"not_online_error"})==0);
        assert(authResponse(@{@"error":@"ok"})==0);
        assert(authResponse(@{@"error":@"login_error",@"msg":@"认证失败，请稍后再试"})==44);
        assert(authResponse(@{@"msg":@"登录过于频繁"})==44);
        assert(authResponse(@{@"msg":@"认证失败，服务器超时"})==45);
        NSMutableDictionary *broken=[good mutableCopy];
        broken[@"guard"]=@{@"enabled":NUM(1)};
        assert(!validState(broken));
        broken[@"guard"]=@"bad";
        assert(!validState(broken));
        assert(!protection(decode(configuredState(good,YES,YES,NO))).enabled);
        assert(holdReason(decode(configuredState(locked,YES,YES,YES)))==44);
        assert(challengeSignal(@{@"res":@"denied"})==44);
        assert(challengeSignal(@{@"error":@"ok"})==0);
        assert(loginSignal(@{@"res":@"denied"})==44);
        assert(loginSignal(@{@"error":@"unexpected_failure"})==44);
        assert(loginSignal(@{@"error":@"server busy"})==45);
        assert(confirmedReply(@{@"res":@"login_ok"}));
        assert(!confirmedReply(@{@"error":@"ok",@"res":@"fail"}));
        NSArray *timeline=appendCheck(@[],good);
        timeline=appendCheck(timeline,record(1060,40,0,0,0,0,1000,-2,-2));
        timeline=appendCheck(timeline,record(1120,40,0,0,0,0,1000,-2,-2));
        timeline=appendCheck(timeline,record(1500,40,0,0,0,0,1000,-2,-2));
        timeline=appendCheck(timeline,record(1560,1,0,0,0,0,1560,1,1));
        NSDictionary *summary=summaryFor(timeline,1600,900);
        assert(VAL(summary,@"duration")==120&&VAL(summary,@"logins")==1&&VAL(summary,@"outages")==2);
        assert(!validRow((@[@"raw",@"secret"])));
        assert(!validRow((@[@1000,@40,@1,@1,@0,@"bad"])));
        assert(!decodeChecks(nil)&&!decodeChecks(DATA(@"["))&&!decodeChecks(DATA(@"[123]")));
        NSArray *damaged=@[timeline[0],@[],timeline[1]];
        assert([decodeChecks(JSON(damaged)) count]==2);
        assert(!appendCheck(nil,good));
        assert(severity((@[@1060,@1,@1,@-2,@0,@0]))==2);
        NSMutableDictionary *newer=[withGuard(good,(Protection){0}) mutableCopy];
        newer[@"version"]=@170;newer[@"completed"]=@0;
        assert(!completedWorker(newer)&&[appendCheck(@[],newer) count]==0);
        newer[@"completed"]=@1;
        assert(completedWorker(newer)&&[appendCheck(@[],newer) count]==1);
        newer[@"version"]=@160;assert(!completedWorker(newer));
        NSArray *sparse=@[timeline[1],timeline[4]];
        assert(VAL(summaryFor(sparse,1600,0),@"duration")==0);
        assert(VAL(summaryFor((@[timeline[1],@[@1120,@13,@0,@0,@0,@0]]),1200,0),@"duration")==0);
        puts("State, reconfiguration and refusal classification tests passed.");
        return 0;
    }
}
