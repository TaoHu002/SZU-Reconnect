// A short-lived launchd invocation observes one interface. Only a healthy
// portal AND external check clears the retry or manual intervention latch.
static int attempts,stage,hold,a,b,events,guardReason;
static BOOL repeatedOnce;
static long long last,healthy;
static Protection guard;
static long long previous;
static int writeState(int code,long long now,BOOL completed){
    if(code==0||code==1||code==43){attempts=stage=hold=0;last=0;healthy=now;}
    if(code!=0&&code!=1&&code!=40&&code!=41&&code!=42&&code!=43)a=b=0;
    NSDictionary *d=record(now,code,attempts,last,stage,hold,healthy,a,b);
    NSMutableDictionary *status=[withGuard(d,guard) mutableCopy];
    status[@"version"]=NUM(170);status[@"link"]=NUM(linkMode());
    status[@"completed"]=NUM(completed);
    status[@"guardReason"]=NUM(guardReason);
    status[@"events"]=NUM(events&31);
    d=status;
    return validState(d)&&saveStatus(d)?code:31;
}
static int persist(int code,long long now){return writeState(code,now,YES);}
// Reservations survive abrupt termination, but only the final result of a
// scheduler tick contributes to outage statistics.
static BOOL checkpoint(int code){
    dropSamples(&guard);
    return writeState(code,time(NULL),NO)==code;
}
static int report(int code){
    dropSamples(&guard);
    return persist(code,time(NULL));
}
static int stopLogin(int why){
    guard.proof=0;
    hold=why;attempts=3;stage=0;last=time(NULL);
    return report(why);
}
static int authenticate(NSString *nic,NSString *ip);
static int guardFailure(int code){
    a=b=0;
    return stopLogin(code);
}
static int skipGuard(int reason){
    guardReason=reason;events|=16;
    return report(40);
}
static int releaseUnsent(int reason){
    // Only reachable when the logout has provably not left this process.
    guard.held=0;events&=~3;
    return skipGuard(reason);
}
static int guardGate(NSString *nic,NSString *ip){
    if(linkMode()==2||!EQ(address(nic),ip))return GuardChanged;
    if(scoped!=1)return GuardResolver;
    if(!clearRoute(ip))return GuardPath;
    if(!enoughTime())return GuardTime;
    return GuardOK;
}
static int recover(NSString *nic,NSString *ip,long long since){
    NSString *user=onlineUser;
    if(!boundedText(user))return skipGuard(GuardAccount);
    int gate=guardGate(nic,ip);
    if(gate)return skipGuard(gate);
    if(!quietPath(nic,ip))return skipGuard(GuardTraffic);
    if((gate=guardGate(nic,ip)))return skipGuard(gate);
    NSDictionary *cred=secrets();
    NSString *pw=textval(cred,@"password");
    if(!EQ(textval(cred,@"user"),user)||!boundedText(pw))return skipGuard(GuardAccount);
    NSString *ac=portal(ip);
    if(authSignal==44)return guardFailure(44);
    if(!ac||authSignal)return skipGuard(GuardPreflight);
    if((gate=guardGate(nic,ip)))return skipGuard(gate);
    // Prove that request preparation works before touching a live session.
    // Authentication after logout always obtains its own fresh challenge.
    NSDictionary *challenge=api(ip,@"get_challenge",@[@"username",user]);
    if(authSignal==44)return guardFailure(44);
    NSString *token=textval(challenge,@"challenge");
    char h[33],info[8192],sum[41];
    if(challengeSignal(challenge)==44)return guardFailure(44);
    if(authSignal||!EQ(textval(challenge,@"client_ip"),ip)||
       !EQ(textval(challenge,@"error"),@"ok")||EQ(textval(challenge,@"res"),@"fail")||
       !boundedText(token)||!login_fields(UTF(user),UTF(pw),UTF(ip),UTF(ac),UTF(token),h,info,sum))return skipGuard(GuardPreflight);
    int current=probe(ip);
    if(authSignal==44)return guardFailure(44);
    if(current||!EQ(onlineUser,user)||onlineSince!=since||!sameBaseline(guard,since)){
        if(!current||current==11)dropBaseline(&guard);
        return skipGuard(GuardChanged);
    }
    if((gate=guardGate(nic,ip)))return skipGuard(gate);
    // Persist first. A lost reply, crash or process timeout cannot cause
    // another logout during this incident.
    guard.held=time(NULL);events|=1;
    if(!checkpoint(40))return 31;
    if((gate=guardGate(nic,ip)))return releaseUnsent(gate);
    recovering=YES;
    api(ip,@"srun_portal",@[@"action",@"logout",@"username",user,@"ac_id",ac]);
    if(!requestStarted())return releaseUnsent(GuardUnsent);
    events|=2;
    if(authSignal==44)return guardFailure(44);
    usleep(1800000);
    a=b=0;
    if(!EQ(address(nic),ip))return report(10);
    current=probe(ip);
    if(!EQ(address(nic),ip))return report(10);
    if(authSignal==44)return stopLogin(44);
    if(current==0){
        if(!sameBaseline(guard,onlineSince))dropBaseline(&guard);
        a=b=CheckTimeout;return report(40);
    }
    if(current!=11)return report(current);
    dropBaseline(&guard);
    return authenticate(nic,ip);
}
static int online(NSString *nic,NSString *ip,BOOL submitted){
    long long sessionStart=onlineSince;
    NSString *account=onlineUser;
    // A bounded DNS lookup and one simultaneous pair of 5 s HTTP checks.
    // Late results stay unverified; they must never be labelled successful.
    if(submitted&&!roomFor(7000)){guardReason=GuardTime;return report(13);}
    int first,second;
    wanPair(ip,&first,&second);
    if(!EQ(address(nic),ip))return report(10);
    a=first;b=second;
    int code=wanCode(a,b,submitted);
    long long now=time(NULL);
    // A login timestamp can move backwards after a portal failover.
    // Require an exact session match, not merely a recent wall-clock time.
    if(guard.baseline&&!sameBaseline(guard,sessionStart)){
        dropBaseline(&guard);
        if(code==40)guardReason=GuardChanged;
    }
    BOOL path=clearRoute(ip);
    if(!path){events|=16;guardReason=GuardPath;}
    if(linkMode()==2||!guard.enabled||onlineSince<=0||onlineSince>now||!boundedText(onlineUser)||!path)
        return report(code);
    if(a==1&&b==1){
        guard.baseline=now;guard.baselineSince=sessionStart;
        if(!guard.held)return report(code);
        if(sample(&guard,previous,now,onlineSince)){
            events|=8;guard.held=0;dropSamples(&guard);
        }
        return persist(code,now);
    }
    if(code==40&&!submitted&&!hold&&!retryGate(attempts,stage,last,now)){
        stage=attempts=0;last=0;
    }
    if(code!=40||submitted||hold||attempts||stage||guard.held||!guard.proof||
       !sameBaseline(guard,sessionStart)||now-guard.baseline>=86400)return report(code);
    // Repeat both timeouts on the same address. Mixed observations never
    // count toward either sustained failure or stable recovery.
    if(repeatedOnce)return report(40);
    repeatedOnce=YES;
    int repeated=probe(ip);
    if(!EQ(address(nic),ip))return report(10);
    if(authSignal==44)return guardFailure(44);
    if(repeated||onlineSince!=sessionStart||!EQ(onlineUser,account)){
        a=b=0;
        if(!repeated||repeated==11)dropBaseline(&guard);
        if(repeated==11)return authenticate(nic,ip);
        return report(repeated?repeated:12);
    }
    int again,other;
    wanPair(ip,&again,&other);
    if(!EQ(address(nic),ip))return report(10);
    a=again;b=other;
    if(a!=CheckTimeout||b!=CheckTimeout)return report(wanCode(a,b,NO));
    if(!clearRoute(ip))return skipGuard(GuardPath);
    now=time(NULL);
    if(now<previous||now<onlineSince||now-guard.baseline>=86400)return report(40);
    if(!sample(&guard,previous,now,onlineSince))return persist(40,now);
    return recover(nic,ip,onlineSince);
}
static int observed(int code,NSString *nic,NSString *ip){
    if(code==0)return online(nic,ip,NO);
    if(hold)return report(hold);
    if(authSignal==44)return stopLogin(44);
    // Read-only failures must neither start nor extend a login cooldown.
    // A previous submission's deadline and any manual hold remain intact.
    if(authSignal==45&&retryGate(attempts,stage,last,time(NULL)))return report(21);
    return report(code);
}
static int checkOnce(NSDictionary *old){
    guard=(Protection){0};previous=0;events=guardReason=0;repeatedOnce=recovering=NO;
    a=b=stage=hold=attempts=0;last=healthy=0;
    // The installer creates the initial record. An absent, unreadable or
    // malformed file must not be replaced by a disabled/empty guard.
    if(!validState(old))return 48;
    guard=protection(old);previous=VAL(old,@"time");
    if(guard.baseline&&!guard.baselineSince)dropBaseline(&guard);
    attempts=(int)VAL(old,@"attempts");last=VAL(old,@"last");
    stage=(int)VAL(old,@"stage");healthy=VAL(old,@"healthy");hold=holdReason(old);
    // Re-anchor a future attempt after clock rollback. Wait the complete
    // interval again without clearing a manual hold or claiming success.
    long long now=time(NULL);
    if(previous>now){
        dropBaseline(&guard);guard.proof=0;
        if(guard.held)guard.held=now;
    }
    if(last>now)last=now;
    if(healthy>now)healthy=0;
    NSString *nic=loadInterface();
    if(linkMode()==2){guard.enabled=0;guard.proof=0;dropBaseline(&guard);}
    if(!boundedText(nic)||!validNIC(UTF(nic)))return report(hold?hold:10);
    NSString *ip=address(nic);
    if(!ip&&(linkIssue||linkMode()==1))return report(hold?hold:(linkIssue?linkIssue:15));
    int code=probe(ip);
    if(ip&&!EQ(address(nic),ip))return report(10);
    if(code!=11)return observed(code,nic,ip);
    dropBaseline(&guard);
    if(hold)return report(hold);
    code=retryGate(attempts,stage,last,time(NULL));if(code)return report(code);
    return authenticate(nic,ip);
}
static int authenticate(NSString *nic,NSString *ip){
    int code;
    NSString *ac=portal(ip);if(!ac)return observed(linkIssue?linkIssue:13,nic,ip);
    if(linkMode()==2)usleep(350000+arc4random_uniform(850000));
    usleep(1600000);
    if(!EQ(address(nic),ip))return report(10);
    code=probe(ip);
    if(!EQ(address(nic),ip))return report(10);
    if(code!=11)return observed(code,nic,ip);
    NSDictionary *cred=secrets();
    NSString *u=textval(cred,@"user"),*pw=textval(cred,@"password");
    if(!boundedText(u)||!boundedText(pw))return report(24);
    NSDictionary *challenge=api(ip,@"get_challenge",@[@"username",u]);
    NSString *token=textval(challenge,@"challenge"),*match=textval(challenge,@"client_ip");
    char h[33],info[8192],sum[41];
    if(authSignal)return observed(14,nic,ip);
    if(!EQ(address(nic),ip))return report(10);
    if(challengeSignal(challenge)==44)return stopLogin(44);
    NSString *observedIP=authAddress(ip);
    if(!observedIP||!boundedText(token) ||
       (GET(challenge,@"client_ip")&&![GET(challenge,@"client_ip") isKindOfClass:[NSString class]]) ||
       ((linkMode()==2||[match length])&&!EQ(match,observedIP)) || !login_fields(UTF(u),UTF(pw),UTF(observedIP),UTF(ac),UTF(token),h,info,sum))return report(14);
    if(!EQ(address(nic),ip))return report(10);
    if(linkMode()==2){
        if(!roomFor(23000))return report(13);
        code=probe(ip);
        if(!EQ(address(nic),ip))return report(10);
        if(code!=11)return observed(code,nic,ip);
        if(!roomFor(6500))return report(13);
    }
    // Persist the retry deadline before sending. A crash cannot grant an
    // extra submission. Only explicit refusals require manual intervention.
    long long prior=last;int priorStage=stage,priorAttempts=attempts;
    stage=nextStage(stage?stage:attempts);
    attempts=1;last=time(NULL);hold=0;
    if(!checkpoint(20))return 31;
    if(!EQ(address(nic),ip)){attempts=priorAttempts;last=prior;stage=priorStage;hold=0;return report(10);}
    NSDictionary *response=api(ip,@"srun_portal",@[@"action",@"login",@"username",u,@"password",F(@"{MD5}%s",h),
        @"os",@"Mac OS",@"name",@"Macintosh",@"double_stack",@"0",@"chksum",S(sum),@"info",S(info),
        @"ac_id",ac,@"n",@"200",@"type",@"0"]);
    if(!requestStarted()){
        attempts=priorAttempts;last=prior;stage=priorStage;hold=0;guardReason=GuardUnsent;
        return report(13);
    }
    events|=4;
    if(!authSignal)authSignal=loginSignal(response);
    if(authSignal==44)return stopLogin(44);
    BOOL transient=authSignal==45;
    if(transient){
        attempts=0;last=time(NULL);
        if(!checkpoint(45))return 31;
    }
    for(int i=0;i<2;i++){
        unsigned delay=i?3400:2200;
        // A scoped status request can need a read-only fallback. Do not
        // let optional verification outrun the daemon's hard deadline.
        if(!roomFor(delay+1700+(linkMode()==2?20000:recovering?5000:10000))){
            guardReason=GuardTime;
            return report(transient?45:13);
        }
        usleep(delay*1000);
        if(!EQ(address(nic),ip))return report(10);
        code=probe(ip);
        if(!EQ(address(nic),ip))return report(10);
        if(authSignal==44)return stopLogin(44);
        if(code==0||code==10)break;
    }
    if(code==0){
        if(linkMode()!=2&&!transient&&confirmedReply(response)&&
           EQ(onlineUser,u)&&onlineSince>0&&onlineSince<=time(NULL)&&onlineSince>=last-120)
            guard.proof=time(NULL);
        return online(nic,ip,YES);
    }
    return report(transient?45:hold?hold:22);
}
