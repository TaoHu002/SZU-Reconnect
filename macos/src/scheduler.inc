// A short-lived launchd invocation observes one interface. Only a healthy
// portal AND external check clears the retry or manual intervention latch.
static int attempts,stage,hold,a,b,events;
static BOOL repeatedOnce;
static long long last,healthy;
static Protection guard;
static long long previous;
static int persist(int code,long long now){
    if(code==0||code==1||code==43){attempts=stage=hold=0;last=0;healthy=now;}
    NSDictionary *d=record(now,code,attempts,last,stage,hold,healthy,a,b);
    NSMutableDictionary *status=[withGuard(d,guard) mutableCopy];
    status[@"version"]=NUM(160);
    status[@"events"]=NUM(events&31);
    d=status;
    return validState(d)&&saveStatus(d)?code:31;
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
static int waitForService(void){
    if(hold)return report(hold);
    stage=nextStage(stage);last=time(NULL);
    return report(45);
}
static int authenticate(NSString *nic,NSString *ip);
static int guardFailure(int code){
    a=b=0;
    return stopLogin(code);
}
static int recover(NSString *nic,NSString *ip,long long since){
    NSString *user=onlineUser;
    if(!boundedText(user)||!enoughTime()||!quietPath(nic,ip)||!EQ(address(nic),ip)){
        events|=16;return report(40);
    }
    NSDictionary *cred=secrets();
    NSString *pw=textval(cred,@"password");
    if(!EQ(textval(cred,@"user"),user)||!boundedText(pw))return report(40);
    NSString *ac=portal(ip);
    if(authSignal==44)return guardFailure(44);
    if(!ac||authSignal||!EQ(address(nic),ip))return report(40);
    // Prove that request preparation works before touching a live session.
    // Authentication after logout always obtains its own fresh challenge.
    NSDictionary *challenge=api(ip,@"get_challenge",@[@"username",user]);
    if(authSignal==44)return guardFailure(44);
    NSString *token=textval(challenge,@"challenge");
    char h[33],info[8192],sum[41];
    if(challengeSignal(challenge)==44)return guardFailure(44);
    if(authSignal||!EQ(textval(challenge,@"client_ip"),ip)||
       !EQ(textval(challenge,@"error"),@"ok")||EQ(textval(challenge,@"res"),@"fail")||
       !boundedText(token)||!login_fields(UTF(user),UTF(pw),UTF(ip),UTF(ac),UTF(token),h,info,sum))return report(40);
    int current=probe(ip);
    if(authSignal==44)return guardFailure(44);
    if(current||!EQ(onlineUser,user)||onlineSince!=since||!EQ(address(nic),ip)||
       !clearRoute(ip)||!enoughTime())return report(40);
    // Persist first. A lost reply, crash or process timeout cannot cause
    // another logout during this incident.
    guard.held=time(NULL);events|=1;
    if(report(40)!=40)return 31;
    if(!EQ(address(nic),ip)||!clearRoute(ip)||!enoughTime())return 40;
    events|=2;
    api(ip,@"srun_portal",@[@"action",@"logout",@"username",user,@"ac_id",ac]);
    if(authSignal==44)return guardFailure(44);
    usleep(1800000);
    a=b=0;
    if(!EQ(address(nic),ip))return report(10);
    current=probe(ip);
    if(!EQ(address(nic),ip))return report(10);
    if(authSignal==44)return stopLogin(44);
    if(current==0){a=b=CheckTimeout;return report(40);}
    if(current!=11)return report(current);
    return authenticate(nic,ip);
}
static int online(NSString *nic,NSString *ip,BOOL submitted){
    long long sessionStart=onlineSince;
    NSString *account=onlineUser;
    int first=wanProbe(ip,0);
    if(!EQ(address(nic),ip))return report(10);
    int second=wanProbe(ip,1);
    if(!EQ(address(nic),ip))return report(10);
    a=first;b=second;
    int code=wanCode(a,b,submitted);
    long long now=time(NULL);
    BOOL path=clearRoute(ip);
    if(!path)events|=16;
    if(!guard.enabled||onlineSince<=0||onlineSince>now||!boundedText(onlineUser)||!path)
        return report(code);
    if(a==1&&b==1){
        guard.baseline=now;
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
       !guard.baseline||now-guard.baseline>=86400)return report(code);
    // Repeat both timeouts on the same address. Mixed observations never
    // count toward either sustained failure or stable recovery.
    if(repeatedOnce)return report(40);
    repeatedOnce=YES;
    int repeated=probe(ip);
    if(!EQ(address(nic),ip))return report(10);
    if(authSignal==44)return guardFailure(44);
    if(repeated||onlineSince!=sessionStart||!EQ(onlineUser,account)){
        a=b=0;
        if(repeated==11)return authenticate(nic,ip);
        return report(repeated?repeated:12);
    }
    int again=wanProbe(ip,0);
    if(!EQ(address(nic),ip))return report(10);
    int other=wanProbe(ip,1);
    if(!EQ(address(nic),ip))return report(10);
    a=again;b=other;
    if(a!=CheckTimeout||b!=CheckTimeout||!clearRoute(ip))return report(wanCode(a,b,NO));
    now=time(NULL);
    if(now<previous||now<onlineSince||now-guard.baseline>=86400)return report(40);
    if(!sample(&guard,previous,now,onlineSince))return persist(40,now);
    return recover(nic,ip,onlineSince);
}
static int observed(int code,NSString *nic,NSString *ip){
    if(code==0)return online(nic,ip,NO);
    if(hold)return report(hold);
    if(authSignal==44)return stopLogin(44);
    if(authSignal==45){
        if(retryGate(attempts,stage,last,time(NULL)))return report(21);
        return waitForService();
    }
    return report(code);
}
static int checkOnce(NSDictionary *old){
    guard=(Protection){0};previous=0;events=0;repeatedOnce=NO;
    a=b=stage=hold=attempts=0;last=healthy=0;
    if(!validState(old)){attempts=3;last=time(NULL);hold=48;}
    else {
        guard=protection(old);previous=VAL(old,@"time");
        attempts=(int)VAL(old,@"attempts");last=VAL(old,@"last");
        stage=(int)VAL(old,@"stage");healthy=VAL(old,@"healthy");hold=holdReason(old);
    }
    // Re-anchor a future attempt after clock rollback. Wait the complete
    // interval again without clearing a manual hold or claiming success.
    long long now=time(NULL);
    if(previous>now){
        dropSamples(&guard);guard.proof=guard.baseline=0;
        if(guard.held)guard.held=now;
    }
    if(last>now)last=now;
    if(healthy>now)healthy=0;
    NSString *nic=loadInterface();
    if(!boundedText(nic)||!validNIC(UTF(nic)))return report(hold?hold:10);
    NSString *ip=address(nic);
    int code=probe(ip);
    if(ip&&!EQ(address(nic),ip))return report(10);
    if(code!=11)return observed(code,nic,ip);
    if(hold)return report(hold);
    code=retryGate(attempts,stage,last,time(NULL));if(code)return report(code);
    return authenticate(nic,ip);
}
static int authenticate(NSString *nic,NSString *ip){
    int code;
    NSString *ac=portal(ip);if(!ac)return observed(13,nic,ip);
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
    if(!boundedText(token) ||
       (GET(challenge,@"client_ip")&&![GET(challenge,@"client_ip") isKindOfClass:[NSString class]]) ||
       ([match length]&&!EQ(match,ip)) || !login_fields(UTF(u),UTF(pw),UTF(ip),UTF(ac),UTF(token),h,info,sum))return waitForService();
    if(!EQ(address(nic),ip))return report(10);
    // Persist the retry deadline before sending. A crash cannot grant an
    // extra submission. Only explicit refusals require manual intervention.
    long long prior=last;int priorStage=stage,priorAttempts=attempts;
    stage=nextStage(stage?stage:attempts);
    attempts=1;last=time(NULL);hold=0;
    if(report(20)!=20)return 31;
    if(!EQ(address(nic),ip)){attempts=priorAttempts;last=prior;stage=priorStage;hold=0;return report(10);}
    events|=4;
    NSDictionary *response=api(ip,@"srun_portal",@[@"action",@"login",@"username",u,@"password",F(@"{MD5}%s",h),
        @"os",@"Mac OS",@"name",@"Macintosh",@"double_stack",@"0",@"chksum",S(sum),@"info",S(info),
        @"ac_id",ac,@"n",@"200",@"type",@"0"]);
    if(!authSignal)authSignal=loginSignal(response);
    if(authSignal==44)return stopLogin(44);
    BOOL transient=authSignal==45;
    if(transient){
        attempts=0;last=time(NULL);
        if(report(45)!=45)return 31;
    }
    for(int i=0;i<2;i++){
        usleep(i?3400000:2200000);
        if(!EQ(address(nic),ip))return report(10);
        code=probe(ip);
        if(!EQ(address(nic),ip))return report(10);
        if(authSignal==44)return stopLogin(44);
        if(code==0||code==10)break;
    }
    if(code==0){
        if(!transient&&confirmedReply(response)&&
           EQ(onlineUser,u)&&onlineSince>0&&onlineSince<=time(NULL)&&onlineSince>=last-120)
            guard.proof=time(NULL);
        return online(nic,ip,YES);
    }
    return report(transient?45:hold?hold:22);
}
