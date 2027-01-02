#pragma once
// Only timestamps and counters go in the public status. Never copy account
// names, IPs, secrets or server responses into this record.
typedef struct {
    long long enabled,proof,baseline,held,start,count,session,baselineSince;
} Protection;
static inline NSDictionary *guardFields(Protection g){
    return @{@"enabled":NUM(g.enabled),@"proof":NUM(g.proof),@"baseline":NUM(g.baseline),
             @"held":NUM(g.held),@"start":NUM(g.start),@"count":NUM(g.count),@"session":NUM(g.session),
             @"baselineSince":NUM(g.baseline?g.baselineSince:0)};
}
static inline NSDictionary *withGuard(NSDictionary *d,Protection g){
    NSMutableDictionary *next=[d mutableCopy];
    next[@"guard"]=guardFields(g);
    return next;
}
static inline Protection protection(NSDictionary *d){
    NSDictionary *g=GET(d,@"guard");
    return (Protection){VAL(g,@"enabled"),VAL(g,@"proof"),VAL(g,@"baseline"),VAL(g,@"held"),
                        VAL(g,@"start"),VAL(g,@"count"),VAL(g,@"session"),VAL(g,@"baselineSince")};
}
static inline BOOL validGuard(NSDictionary *d){
    NSDictionary *raw=GET(d,@"guard");
    if(!raw)return YES; // 1.5.0 or earlier, disabled until explicitly configured
    if(![raw isKindOfClass:[NSDictionary class]]||!GET(d,@"stage")||!integerField(d,@"time"))return NO;
    long long stamp=VAL(d,@"time");
    for(NSString *k in guardFields((Protection){0})){
        if(EQ(k,@"baselineSince")&&!GET(raw,k))continue; // 1.6.0, re-establish on the next healthy pair
        if(!integerField(raw,k)||VAL(raw,k)<0||VAL(raw,k)>stamp)return NO;
    }
    Protection g=protection(d);
    if(g.baselineSince>g.baseline)return NO;
    if(g.enabled>1||g.count>16||(!g.start)!=(g.count==0))return NO;
    if(!g.count)return !g.session;
    if(!g.enabled||!g.session||g.session>g.start||stamp-g.start<(g.count-1)*35||
       stamp-g.start>(g.count-1)*90)return NO;
    return g.held ? VAL(d,@"a")==1&&VAL(d,@"b")==1 :
        VAL(d,@"code")==40&&g.proof&&g.baseline&&!VAL(d,@"hold");
}
static inline void dropSamples(Protection *g){
    g->session=g->start=g->count=0;
}
static inline void dropBaseline(Protection *g){
    g->baseline=g->baselineSince=0;
    dropSamples(g);
}
static inline BOOL sameBaseline(Protection g,long long session){
    return session>0&&g.baselineSince==session&&g.baseline>=session;
}
// A wall clock change, missing minute or a new campus session breaks a run.
static inline BOOL sample(Protection *g,long long previous,long long now,long long session){
    long long gap=now-previous;
    if(gap<35||gap>90||session!=g->session||g->count>=16)dropSamples(g);
    if(!g->count){g->session=session;g->start=now;}
    ++g->count;
    return g->count>=4&&now-g->start>=180;
}
static inline NSData *configuredState(NSDictionary *prior,BOOL same,BOOL sameNIC,BOOL enabled){
    NSDictionary *base=decode(resetState(prior,same));
    Protection g={0};
    if(validState(prior)){
        g=protection(prior);
        if(!same||!sameNIC||g.proof>VAL(base,@"time"))g.proof=0;
        if(g.held>VAL(base,@"time"))g.held=VAL(base,@"time");
    }
    g.enabled=enabled;dropBaseline(&g);
    return JSON(withGuard(base,g));
}
