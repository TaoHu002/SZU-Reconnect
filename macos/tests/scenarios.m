// Drive the production scheduler with fake I/O. No daemon, network,
// keychain, sleeps, filesystem writes or elevated privileges are used.
#ifdef NDEBUG
#undef NDEBUG
#endif
#import "../src/common.h"
#include "../src/srun.h"
#include <assert.h>

static int checks[3],reads,results[2],probes,keyReads,submissions;
static int signalOnLogin,signalOnChallenge,failWrite,moveAfterFirst;
static NSDictionary *saved;
static int authSignal;
static BOOL validNIC(const char *nic){return !strcmp(nic,"en0");}
static NSString *loadInterface(void){return @"en0";}
NSString *address(NSString *nic){
    assert(EQ(nic,@"en0"));
    return moveAfterFirst&&probes?@"192.0.2.2":@"192.0.2.1";
}
static int probe(NSString *ip){
    assert(EQ(ip,@"192.0.2.1")&&reads<3);
    authSignal=0;
    return checks[reads++];
}
static int wanProbe(NSString *ip,int index){
    assert(EQ(ip,@"192.0.2.1")&&index==probes&&index<2);
    return results[probes++];
}
static NSString *portal(NSString *ip){
    assert(EQ(ip,@"192.0.2.1"));
    return @"12";
}
NSDictionary *secrets(void){
    keyReads++;
    return @{@"user":@"test",@"password":@"demo"};
}
static NSDictionary *api(NSString *ip,NSString *op,NSArray *params){
    assert(EQ(ip,@"192.0.2.1"));
    if(EQ(op,@"get_challenge")){
        if(signalOnChallenge==1)return @{@"challenge":@"broken"};
        if(signalOnChallenge==2)return @{@"error":@"unrecognized-denial"};
        authSignal=signalOnChallenge;
        return @{@"challenge":@"0123456789abcdef0123456789abcdef",@"client_ip":ip};
    }
    assert(EQ(op,@"srun_portal")&&EQ([params objectAtIndex:1],@"login"));
    assert(VAL(saved,@"code")==20&&VAL(saved,@"attempts")>0);
    submissions++;
    authSignal=signalOnLogin;
    return nil;
}
static BOOL saveStatus(NSDictionary *d){
    if(failWrite)return NO;
    saved=decode(JSON(d));
    assert(validState(saved));
    return YES;
}
#define usleep(delay) ((void)0)
#include "../src/scheduler.inc"
#undef usleep

static void prepare(int first,int second,int third,int huawei,int apple){
    reads=probes=keyReads=submissions=0;
    signalOnLogin=signalOnChallenge=failWrite=moveAfterFirst=0;
    checks[0]=first;checks[1]=second;checks[2]=third;
    results[0]=huawei;results[1]=apple;
}
int main(void){
    @autoreleasepool{
        NSDictionary *fresh=decode(initialState());
        prepare(0,0,0,-2,-2);
        assert(checkOnce(fresh)==40&&probes==2&&!keyReads&&!submissions);
        prepare(0,0,0,-3,1);
        assert(checkOnce(saved)==43&&VAL(saved,@"healthy")>0);
        prepare(11,0,0,1,1);
        assert(checkOnce(fresh)==0&&reads==2&&!keyReads&&!submissions);
        prepare(11,11,0,-2,-2);
        assert(checkOnce(fresh)==40&&probes==2&&submissions==1&&!VAL(saved,@"healthy"));
        prepare(11,11,0,1,-2);
        assert(checkOnce(fresh)==1&&probes==2&&submissions==1&&!VAL(saved,@"attempts"));
        prepare(11,11,11,0,0);
        signalOnLogin=45;
        assert(checkOnce(fresh)==45&&submissions==1&&!VAL(saved,@"attempts")&&VAL(saved,@"stage")==1);
        prepare(11,11,11,0,0);
        assert(checkOnce(saved)==21&&!keyReads&&!submissions);
        prepare(11,11,11,0,0);
        signalOnChallenge=1;
        assert(checkOnce(fresh)==45&&!submissions&&VAL(saved,@"stage")==1);
        prepare(11,11,11,0,0);
        signalOnChallenge=2;
        assert(checkOnce(fresh)==44&&!submissions);
        prepare(11,11,11,0,0);
        signalOnChallenge=44;
        assert(checkOnce(fresh)==44&&!submissions);
        prepare(11,11,11,0,0);
        assert(checkOnce(decode(resetState(saved,YES)))==44&&!keyReads&&!submissions);
        prepare(0,0,0,-2,-2);
        assert(checkOnce(saved)==40&&holdReason(saved)==44);
        prepare(0,0,0,1,1);
        assert(checkOnce(saved)==0&&!holdReason(saved));
        prepare(11,11,11,0,0);
        signalOnLogin=44;
        assert(checkOnce(fresh)==44&&submissions==1&&holdReason(saved)==44);
        prepare(11,11,11,0,0);
        assert(checkOnce(record(1000,22,2,900,0,0,0,0,0))==23&&submissions==1);
        prepare(11,11,11,0,0);
        assert(checkOnce(nil)==48&&!keyReads&&!submissions);
        prepare(11,11,11,0,0);
        failWrite=1;
        assert(checkOnce(fresh)==31&&!submissions);
        prepare(0,0,0,1,1);
        moveAfterFirst=1;
        assert(checkOnce(fresh)==10&&probes==1&&!VAL(saved,@"a"));
        prepare(11,11,11,0,0);
        long long future=time(NULL)+50000;
        assert(checkOnce(record(future,45,0,future,4,0,0,0,0))==21);
        assert(VAL(saved,@"retryAt")<=time(NULL)+2400&&!submissions);
        puts("Offline daemon scenarios passed.");
    }
    return 0;
}
