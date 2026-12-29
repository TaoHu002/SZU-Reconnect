// A short-lived launchd invocation observes one interface. Only a healthy
// portal AND external check clears the retry or manual intervention latch.
static int attempts,stage,hold,a,b;
static long long last,healthy;
static int report(int code){
    long long now=time(NULL);
    if(code==0||code==1||code==43){attempts=stage=hold=0;last=0;healthy=now;}
    NSDictionary *d=record(now,code,attempts,last,stage,hold,healthy,a,b);
    return validState(d)&&saveStatus(d)?code:31;
}
static int stopLogin(int why){
    hold=why;attempts=3;stage=0;last=time(NULL);
    return report(why);
}
static int waitForService(void){
    if(hold)return report(hold);
    stage=nextStage(stage);last=time(NULL);
    return report(45);
}
static int online(NSString *nic,NSString *ip,BOOL submitted){
    int first=wanProbe(ip,0);
    if(!EQ(address(nic),ip))return report(10);
    int second=wanProbe(ip,1);
    if(!EQ(address(nic),ip))return report(10);
    a=first;b=second;
    return report(wanCode(a,b,submitted));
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
    a=b=stage=hold=attempts=0;last=healthy=0;
    if(!validState(old)){attempts=3;last=time(NULL);hold=48;}
    else {
        attempts=(int)VAL(old,@"attempts");last=VAL(old,@"last");
        stage=(int)VAL(old,@"stage");healthy=VAL(old,@"healthy");hold=holdReason(old);
    }
    // Re-anchor a future attempt after clock rollback. Wait the complete
    // interval again without clearing a manual hold or claiming success.
    long long now=time(NULL);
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
    NSString *err=textval(challenge,@"error");
    if(([err length] && !EQ(err,@"ok") && !EQ(err,@"success")) || EQ(textval(challenge,@"res"),@"fail"))
        return stopLogin(44);
    if(!boundedText(token) ||
       (GET(challenge,@"client_ip")&&![GET(challenge,@"client_ip") isKindOfClass:[NSString class]]) ||
       ([match length]&&!EQ(match,ip)) || !login_fields(UTF(u),UTF(pw),UTF(ip),UTF(ac),UTF(token),h,info,sum))return waitForService();
    if(!EQ(address(nic),ip))return report(10);
    // Persist a conservative attempt before sending credentials. An
    // interrupted third submission must not turn into a fourth on restart.
    long long prior=last;int priorStage=stage;
    attempts++;last=time(NULL);stage=0;hold=attempts==3?23:0;
    if(report(20)!=20)return 31;
    if(!EQ(address(nic),ip)){attempts--;last=prior;stage=priorStage;hold=0;return report(10);}
    api(ip,@"srun_portal",@[@"action",@"login",@"username",u,@"password",F(@"{MD5}%s",h),
        @"os",@"Mac OS",@"name",@"Macintosh",@"double_stack",@"0",@"chksum",S(sum),@"info",S(info),
        @"ac_id",ac,@"n",@"200",@"type",@"0"]);
    if(authSignal==44)return stopLogin(44);
    // Only an explicit transport/server failure refunds the attempt.
    // A broken follow-up query cannot erase a possible password refusal.
    BOOL transient=authSignal==45;
    if(transient){
        attempts--;stage=nextStage(priorStage);hold=0;last=time(NULL);
        if(report(45)!=45)return 31;
    }
    usleep(2200000);
    if(!EQ(address(nic),ip))return report(10);
    code=probe(ip);
    if(!EQ(address(nic),ip))return report(10);
    if(authSignal==44)return stopLogin(44);
    if(code==0)return online(nic,ip,YES);
    return report(transient?45:hold?hold:22);
}
