#pragma once
// A bootstrap request, a configuration save and a provisional login are
// not evidence that the installed worker completed a real check.
static inline BOOL completedWorker(NSDictionary *d){
    return validState(d)&&integerField(d,@"version")&&VAL(d,@"version")==170&&
        integerField(d,@"completed")&&VAL(d,@"completed")==1&&
        VAL(d,@"code")!=9&&VAL(d,@"code")!=20;
}
