#pragma once
// A fixed numeric schema is shared by the daemon, the viewer and the
// export path. Never serialize user-provided or remote text into a report.
enum { Stamp, Result, SiteA, SiteB, Events, Locked, Fields, MaxRecords=2880 };
static inline BOOL validRow(NSArray *row){
    if(![row isKindOfClass:[NSArray class]]||[row count]!=Fields)return NO;
    for(id x in row)if(![x isKindOfClass:[NSNumber class]]||!strchr("silq",*[x objCType]))return NO;
    long long t=[row[Stamp] longLongValue],c=[row[Result] longLongValue];
    return t>0&&t<253402300800LL&&c>=0&&c<=48&&
        [row[SiteA] longLongValue]>=-3&&[row[SiteA] longLongValue]<=1&&
        [row[SiteB] longLongValue]>=-3&&[row[SiteB] longLongValue]<=1&&
        [row[Events] longLongValue]>=0&&[row[Events] longLongValue]<64&&
        [row[Locked] longLongValue]>=0&&[row[Locked] longLongValue]<=48;
}
static inline NSArray *readChecks(void){
    struct stat st;
    if(lstat(JOURNAL,&st)||!S_ISREG(st.st_mode)||st.st_uid||st.st_size>262144)return @[];
    NSData *bytes=[NSData dataWithContentsOfFile:@JOURNAL];
    if(!bytes||bytes.length>262144)return @[];
    id rows=[NSJSONSerialization JSONObjectWithData:bytes options:0 error:NULL];
    if(![rows isKindOfClass:[NSArray class]]||[rows count]>MaxRecords)return @[];
    for(id row in rows)if(!validRow(row))return @[];
    return rows;
}
static inline NSArray *appendCheck(NSArray *rows,NSDictionary *d){
    if(VAL(d,@"code")==20)return rows;
    NSArray *r=@[GET(d,@"time"),GET(d,@"code"),GET(d,@"a"),GET(d,@"b"),
                 NUM(VAL(d,@"events")),GET(d,@"hold")];
    if(!validRow(r))return rows;
    NSMutableArray *list=[rows mutableCopy];
    NSArray *lastRow=list.lastObject;
    if(lastRow&&([lastRow[Stamp] longLongValue]==VAL(d,@"time")||
        (([lastRow[Events] intValue]&3)==1&&([r[Events] intValue]&2)&&
         VAL(d,@"time")>[lastRow[Stamp] longLongValue]&&VAL(d,@"time")-[lastRow[Stamp] longLongValue]<58)))
        [list removeLastObject];
    [list addObject:r];
    if(list.count>MaxRecords)[list removeObjectAtIndex:0];
    return list;
}
static inline int severity(NSArray *r){
    int c=[r[Result] intValue];
    if([r[Locked] intValue])return 3;
    if(c==0||c==1)return 1;
    return c==43||c==9?2:3;
}
static inline NSDictionary *summaryFor(NSArray *rows,long long now,long long day){
    long long seconds=0,lastTime=0;
    int segments=0,reconnections=0,previous=0,signouts=0;
    NSMutableArray *hours=[NSMutableArray array];
    for(int i=0;i<24;i++)[hours addObject:@0];
    for(NSArray *r in rows){
        long long t=[r[Stamp] longLongValue];if(t>now)continue;
        int level=severity(r);
        long long index=23-(now/3600-t/3600);
        if(index>=0&&index<24&&level>[hours[index] intValue])hours[index]=NUM(level);
        if(t<day)continue;
        BOOL adjacent=t>lastTime&&t-lastTime<=180;
        if(level==3){
            if(previous==3&&adjacent)seconds+=t-lastTime;
            else segments++;
        }
        if([r[Result] intValue]==1)reconnections++;
        if([r[Events] intValue]&2)signouts++;
        previous=level;lastTime=t;
    }
    return @{@"duration":NUM(seconds),@"outages":NUM(segments),@"logins":NUM(reconnections),
        @"signouts":NUM(signouts),@"hours":hours};
}
