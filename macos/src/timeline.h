#pragma once
// Shared by the Cocoa dashboard and the portable tests. Observations are
// chronological, trimmed to the current day and exclude intermediate writes.
typedef struct {
    long long seconds,last;
    int segments,logins,open;
} DayStats;
static inline void addObservation(DayStats *d,long long t,int code,int a,int b){
    // Unknown results, authentication holds and sample gaps cannot establish
    // downtime. End a measured incident on the first success at either site.
    int failed=code==10||code==22||(a<0&&b<0);
    int passed=a==1||b==1;
    if(t<=d->last||t-d->last>180)d->open=0;
    if(failed&&!d->open)d->segments++;
    if(d->open&&(failed||passed))d->seconds+=t-d->last;
    if(code==1&&passed)d->logins++;
    d->open=failed;
    d->last=t;
}
