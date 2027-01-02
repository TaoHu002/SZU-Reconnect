// Drive the production scheduler with fake I/O. No daemon, network,
// keychain, sleeps, filesystem writes or elevated privileges are used.
#ifdef NDEBUG
#undef NDEBUG
#endif
#import "../src/common.h"
#include "../src/srun.h"
#include <assert.h>

static int testLink,linkIssue;
static int linkMode(void){return testLink;}
static NSString *authAddress(NSString *local){return testLink==2?@"192.0.2.75":local;}
static int checks[9],reads,results[2],probes,keyReads,submissions;
static int signalOnLogin,signalOnChallenge,failWrite,moveAfterFirst;
static int signalOnProbe,signalOnPortal,scoped,unsent,afterReserve,lateLogin,writes,finals;
static BOOL recovering;
static uint64_t elapsedMS,portalMS;
static NSDictionary *saved;
static int authSignal,logouts,reroute,trafficBusy,late,switched,wrongAccount,noKey;
static NSString *onlineUser;
static long long onlineSince,session;
static time_t clockNow;
static BOOL enoughTime(void){return !late&&inRecoveryBudget(elapsedMS*1000000ULL);}
static BOOL roomFor(unsigned ms){return verificationFits(elapsedMS*1000000ULL,ms);}
static BOOL requestStarted(void){return !unsent;}
static BOOL clearRoute(NSString *ip){assert(EQ(ip,@"192.0.2.1"));return !reroute;}
static BOOL quietPath(NSString *nic,NSString *ip){
    assert(EQ(nic,@"en0")&&EQ(ip,@"192.0.2.1"));
    elapsedMS+=3200;
    return !trafficBusy;
}
static BOOL validNIC(const char *nic){return !strcmp(nic,"en0");}
static NSString *loadInterface(void){return @"en0";}
NSString *address(NSString *nic){
    assert(EQ(nic,@"en0"));
    if(linkIssue)return nil;
    return moveAfterFirst&&probes?@"192.0.2.2":@"192.0.2.1";
}
static int probe(NSString *ip){
    assert(EQ(ip,@"192.0.2.1")&&reads<9);
    elapsedMS+=portalMS;authSignal=signalOnProbe;
    onlineUser=@"test";onlineSince=session+(switched&&reads>1?1:0);
    return checks[reads++];
}
static void wanPair(NSString *ip,int *first,int *second){
    assert(EQ(ip,@"192.0.2.1")&&probes<6);
    probes+=2;
    *first=results[0];*second=results[1];
    if(*first==CheckTimeout||*second==CheckTimeout)elapsedMS+=5000;
}
static NSString *portal(NSString *ip){
    assert(EQ(ip,@"192.0.2.1"));
    elapsedMS+=2*portalMS;
    if(signalOnPortal){authSignal=signalOnPortal;return nil;}
    return @"12";
}
NSDictionary *secrets(void){
    keyReads++;
    if(noKey)return nil;
    return @{@"user":(wrongAccount?@"other":@"test"),@"password":@"demo"};
}
static NSDictionary *api(NSString *ip,NSString *op,NSArray *params){
    assert(EQ(ip,@"192.0.2.1"));
    if(EQ(op,@"get_challenge")){
        elapsedMS+=portalMS;
        if(signalOnChallenge==1)return @{@"challenge":@"broken"};
        if(signalOnChallenge==2)return @{@"error":@"unrecognized-denial"};
        authSignal=signalOnChallenge==3?0:signalOnChallenge;
        return @{@"error":@"ok",@"challenge":@"0123456789abcdef0123456789abcdef",@"client_ip":signalOnChallenge==3?ip:authAddress(ip)};
    }
    if(EQ(op,@"srun_portal")&&EQ([params objectAtIndex:1],@"logout")){
        assert(protection(saved).held&&protection(saved).enabled);
        assert(recovering&&!VAL(saved,@"completed")&&enoughTime());
        assert(EQ([params objectAtIndex:3],@"test")&&EQ([params objectAtIndex:5],@"12"));
        if(unsent)return nil;
        logouts++;return nil;
    }
    assert(EQ(op,@"srun_portal")&&EQ([params objectAtIndex:1],@"login"));
    assert(VAL(saved,@"code")==20&&VAL(saved,@"attempts")>0);
    assert(!VAL(saved,@"completed"));
    if(unsent)return nil;
    submissions++;
    if(lateLogin)elapsedMS=54000;
    authSignal=signalOnLogin;
    return @{@"error":@"ok"};
}
static BOOL saveStatus(NSDictionary *d){
    if(failWrite)return NO;
    saved=decode(JSON(d));
    assert(validState(saved)&&VAL(saved,@"version")==170);
    writes++;
    if(VAL(saved,@"completed"))finals++;
    else if(VAL(saved,@"code")==40){
        if(afterReserve==1)reroute=1;
        if(afterReserve==2)elapsedMS=30000;
    }
    return YES;
}
#define usleep(delay) ((void)0)
#define time(t) clockNow
#include "../src/scheduler.inc"
#undef time
#undef usleep

static void prepare(int first,int second,int third,int huawei,int apple){
    testLink=linkIssue=0;
    reroute=trafficBusy=late=switched=wrongAccount=noKey=0;
    reads=probes=keyReads=submissions=0;
    signalOnLogin=signalOnChallenge=failWrite=moveAfterFirst=0;
    scoped=1;unsent=afterReserve=lateLogin=writes=finals=0;
    signalOnProbe=signalOnPortal=0;elapsedMS=portalMS=0;
    for(int k=3;k<9;k++)checks[k]=third;
    checks[0]=first;checks[1]=second;checks[2]=third;
    results[0]=huawei;results[1]=apple;
}
int main(void){
    @autoreleasepool{
        clockNow=time(NULL);
        NSDictionary *fresh=decode(initialState());
        prepare(11,11,0,1,1);testLink=2;
        assert(checkOnce(fresh)==0&&keyReads==1&&!submissions&&!logouts);
        prepare(11,11,11,1,1);testLink=2;checks[3]=0;
        assert(checkOnce(fresh)==1&&submissions==1&&!logouts&&!protection(saved).proof&&VAL(saved,@"link")==2);
        prepare(11,11,0,1,1);testLink=2;signalOnChallenge=3;
        assert(checkOnce(fresh)==14&&!submissions&&!logouts);
        prepare(11,0,0,1,1);testLink=2;
        assert(checkOnce(fresh)==0&&!submissions&&!keyReads);
        for(int reason=15;reason<=16;reason++){
            prepare(11,11,0,1,1);testLink=1;linkIssue=reason;
            assert(checkOnce(fresh)==reason&&!keyReads&&!reads&&!submissions&&!logouts);
        }
        // Read-only failures do not delay the first real submission.
        prepare(13,13,13,0,0);signalOnProbe=45;
        assert(checkOnce(fresh)==13&&!submissions&&!VAL(saved,@"retryAt"));
        prepare(11,11,11,0,0);signalOnPortal=45;
        assert(checkOnce(saved)==13&&!submissions&&!VAL(saved,@"stage"));
        prepare(11,11,11,0,0);signalOnChallenge=45;
        assert(checkOnce(saved)==14&&!submissions&&!VAL(saved,@"stage"));
        prepare(11,11,11,0,0);unsent=1;
        assert(checkOnce(saved)==13&&!submissions&&!VAL(saved,@"retryAt")&&finals==1);
        prepare(11,11,0,1,1);
        assert(checkOnce(saved)==1&&submissions==1&&finals==1);
        prepare(11,11,0,1,1);signalOnLogin=45;
        assert(checkOnce(fresh)==1&&submissions==1&&writes==3&&finals==1);
        prepare(11,11,0,1,1);lateLogin=1;
        assert(checkOnce(fresh)==13&&submissions==1&&finals==1&&!probes);
        assert(VAL(saved,@"guardReason")==GuardTime&&VAL(saved,@"retryAt")>clockNow);
        prepare(11,11,0,1,1);
        assert(checkOnce(saved)==21&&!submissions);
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
        long long until=VAL(saved,@"retryAt");
        prepare(13,13,13,0,0);signalOnProbe=45;
        assert(checkOnce(saved)==21&&VAL(saved,@"retryAt")==until&&!submissions);
        prepare(11,11,11,0,0);
        assert(checkOnce(saved)==21&&!keyReads&&!submissions);
        prepare(11,11,11,0,0);
        signalOnChallenge=1;
        assert(checkOnce(fresh)==14&&!submissions&&!VAL(saved,@"stage"));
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
        assert(checkOnce(record(1000,22,2,900,0,0,0,0,0))==22&&submissions==1&&VAL(saved,@"stage")==3);
        prepare(11,11,11,0,0);
        assert(checkOnce(nil)==48&&!keyReads&&!submissions&&!writes&&!reads);
        NSMutableDictionary *bad=[withGuard(fresh,(Protection){0}) mutableCopy];
        bad[@"time"]=[NSNull null];
        assert(checkOnce(bad)==48&&!writes&&!reads);
        bad[@"time"]=NUM(clockNow);bad[@"completed"]=NUM(2);
        assert(checkOnce(bad)==48&&!writes&&!reads);
        bad[@"completed"]=NUM(0);bad[@"guardReason"]=[NSNull null];
        assert(checkOnce(bad)==48&&!writes&&!reads);
        prepare(11,11,11,0,0);
        assert(checkOnce(record(1000,45,0,800,5,0,0,0,0))==22&&VAL(saved,@"stage")==6);
        assert(VAL(saved,@"retryAt")==clockNow+7200&&submissions==1);
        prepare(11,11,11,0,0);
        assert(checkOnce(saved)==21&&!submissions);
        prepare(11,11,11,1,1);checks[3]=0;
        assert(checkOnce(fresh)==1&&reads==4&&submissions==1);
        prepare(11,11,11,0,0);
        failWrite=1;
        assert(checkOnce(fresh)==31&&!submissions);
        prepare(0,0,0,1,1);
        moveAfterFirst=1;
        assert(checkOnce(fresh)==10&&probes==2&&!VAL(saved,@"a"));
        prepare(11,11,11,0,0);
        long long future=time(NULL)+50000;
        assert(checkOnce(record(future,45,0,future,4,0,0,0,0))==21);
        assert(VAL(saved,@"retryAt")<=time(NULL)+2400&&!submissions);
        // A normal login is the only source of proof. Merely opening the
        // settings or seeing an already authenticated session is not enough.
        session=clockNow-10;
        NSDictionary *enabled=decode(configuredState(fresh,YES,YES,YES));
        prepare(0,0,0,1,1);
        assert(checkOnce(enabled)==0&&!protection(saved).proof);
        prepare(0,0,0,-2,-2);
        assert(checkOnce(saved)==40&&!protection(saved).count&&!logouts);
        prepare(11,11,0,1,1);
        assert(checkOnce(enabled)==1&&protection(saved).proof&&protection(saved).baseline);
        assert(!protection(decode(configuredState(saved,NO,YES,YES))).proof);
        assert(!protection(decode(configuredState(saved,YES,NO,YES))).proof);
        for(int i=1;i<=3;i++){
            clockNow+=60;prepare(0,0,0,-2,-2);
            assert(checkOnce(saved)==40&&probes==4&&protection(saved).count==i&&!logouts);
        }
        NSDictionary *third=saved;
        clockNow+=60;
        // A different add_time, including an older one after a failover,
        // cannot borrow healthy evidence from the previous session.
        long long originalSession=session;
        assert(protection(third).baselineSince==originalSession);
        for(int i=0;i<2;i++){
            session=i?originalSession-1:clockNow-5;
            prepare(0,0,0,-2,-2);
            assert(checkOnce(third)==40&&!protection(saved).baseline&&!protection(saved).count);
            assert(!logouts&&!submissions&&protection(saved).proof);
        }
        session=originalSession;
        prepare(0,0,0,-2,-2);testLink=2;
        assert(checkOnce(third)==40&&!logouts&&!keyReads&&!protection(saved).enabled);
        NSMutableDictionary *legacy=[third mutableCopy];
        NSMutableDictionary *oldGuard=[legacy[@"guard"] mutableCopy];
        [oldGuard removeObjectForKey:@"baselineSince"];
        legacy[@"guard"]=oldGuard;legacy[@"version"]=@160;
        prepare(0,0,0,-2,-2);
        assert(validState(legacy)&&checkOnce(legacy)==40&&!protection(saved).baseline&&!logouts);
        prepare(0,0,0,1,1);
        assert(checkOnce(saved)==0&&sameBaseline(protection(saved),session));
        // A changed route, expired deadline or local launch error AFTER
        // reserving but BEFORE sending cannot consume the sole logout.
        const int reasons[]={GuardUnsent,GuardPath,GuardTime};
        for(int i=0;i<3;i++){
            prepare(0,0,0,-2,-2);
            afterReserve=i;unsent=!i;
            assert(checkOnce(third)==40&&writes==2&&finals==1);
            assert(VAL(saved,@"guardReason")==reasons[i]&&!protection(saved).held);
            assert(!(VAL(saved,@"events")&3)&&!logouts&&!submissions);
        }
        prepare(0,0,0,-2,-2);scoped=-1;
        assert(checkOnce(third)==40&&VAL(saved,@"guardReason")==GuardResolver&&!logouts);
        prepare(0,0,0,-2,-2);portalMS=3000;
        assert(checkOnce(third)==40&&VAL(saved,@"guardReason")==GuardTime&&!logouts);
        for(int i=0;i<10;i++){
            prepare(0,0,0,-2,-2);
            if(i==0)reroute=1;
            if(i==1)trafficBusy=1;
            if(i==2)switched=1;
            if(i==3)late=1;
            if(i==4)signalOnChallenge=1;
            if(i==5)failWrite=1;
            if(i==6)signalOnChallenge=44;
            if(i==7)moveAfterFirst=1;
            if(i==8)wrongAccount=1;
            if(i==9)noKey=1;
            assert(checkOnce(third)==(i==5?31:i==6?44:i==7?10:40));
            assert(!logouts&&!submissions);
        }
        prepare(0,0,0,-2,-2);clockNow+=100;
        assert(checkOnce(third)==40&&protection(saved).count==1&&!logouts);
        clockNow-=100;
        prepare(0,0,0,-2,-2);portalMS=1200;checks[3]=11;checks[4]=11;checks[5]=0;
        assert(checkOnce(third)==40&&logouts==1&&submissions==1&&protection(saved).held);
        assert(finals==1&&(VAL(saved,@"events")&7)==7);
        assert(protection(decode(configuredState(saved,YES,YES,YES))).held);
        // Reboot, a new day and partial recovery must not re-arm the latch.
        clockNow+=86400;
        for(int i=0;i<5;i++){
            prepare(0,0,0,-2,-2);clockNow+=60;
            assert(checkOnce(saved)==40&&protection(saved).held&&logouts==1);
        }
        prepare(0,0,0,1,1);clockNow+=60;
        assert(checkOnce(saved)==0&&protection(saved).count==1);
        prepare(0,0,0,1,-2);clockNow+=60;
        assert(checkOnce(saved)==43&&!protection(saved).count&&protection(saved).held);
        for(int i=0;i<4;i++){
            prepare(0,0,0,1,1);clockNow+=60;
            assert(checkOnce(saved)==0&&(!!protection(saved).held)==(i<3));
        }
        for(int i=0;i<4;i++){
            prepare(0,0,0,-2,-2);clockNow+=60;
            assert(checkOnce(saved)==40&&logouts==(i<3?1:2)&&!submissions);
        }
        assert(protection(saved).held);
        for(int i=0;i<3;i++){
            prepare(0,0,0,1,1);clockNow+=60;
            assert(checkOnce(saved)==0&&protection(saved).held);
        }
        // Three minutes of recovery must all belong to one session.
        session=clockNow+1;
        for(int i=0;i<4;i++){
            prepare(0,0,0,1,1);clockNow+=60;
            assert(checkOnce(saved)==0&&(!!protection(saved).held)==(i<3));
            assert(sameBaseline(protection(saved),session));
        }
        puts("Offline daemon scenarios and per-outage recovery checks passed.");
    }
    return 0;
}
