using System;

// Credentials and protocol fields are retained only in the live implementation.
// The decision logic can be tested entirely with synthetic responses.
internal interface IRecoverySteps {
    int Budget {get;}
    bool Shared {get;}
    long Utc {get;}
    string Address {get;}
    bool Stable();
    string CheckSite();
    int Probe();
    int Prepare(string zone);
    LoginReply Submit();
    void Save(int code);
    void External();
    void Wait(int milliseconds);
}

internal static class Recovery {
    static int AfterProbe(IRecoverySteps session,Health h,int state,bool submitted){
        if(state==10||state==17){h.ResetChecks();return state;}
        if(!session.Stable())return Cycle.Changed(h);
        h.ResetChecks();
        session.External();
        if(!session.Stable())return Cycle.Changed(h);
        if(state!=0)return h.UnknownCode(state);
        if(submitted)h.Note("已重新认证");
        return h.OnlineCode(submitted);
    }

    internal static int Pause(IRecoverySteps session,Health h,RetryState retry){
        retry.Pause(session.Utc);
        h.Note("暂停提交");
        session.Save(23);
        return 23;
    }
    internal static int Defer(IRecoverySteps session,Health h,RetryState retry,int status,bool preflight,Func<int> deferGuard=null){
        long start=session.Utc;
        if(retry.Gate(start)!=0)return retry.Gate(start);
        if(preflight){
            int minutes=deferGuard==null?GuardState.Backoff():deferGuard();
            h.Note(minutes>0?"保护预检未通过，间隔 "+minutes+" 分钟":"保护状态异常");
            return status;
        }
        // No credential submission took place. Let the next minute's
        // confirmed offline check recover without advancing the send timer.
        h.Note("预检暂不可用，未提交");
        return status;
    }
    internal static int Rejected(IRecoverySteps session,Health h,RetryState retry,LoginReply issue,bool preflight){
        h.Note(LoginResult.Label(issue));
        if(LoginResult.Stops(issue)){h.Note("预检受限");return Pause(session,h,retry);}
        return Defer(session,h,retry,13,preflight);
    }
    static int WaitForRetry(IRecoverySteps session,Health h,int gate){
        h.Note(gate==23?"等待人工验证":"按间隔等待重试");
        // Periodically sample the Internet during a long pause. Neither a
        // reachable Internet nor a VPN TCP session proves a campus login.
        if((session.Utc/TimeSpan.TicksPerMinute)%15==0 && session.Budget>=7200){
            session.External();
            if(!session.Stable())return Cycle.Changed(h);
        }
        return gate;
    }
    internal static int Run(IRecoverySteps session,Health h,RetryState retry){
        int gate=retry.Gate(session.Utc);
        if(gate!=0)return WaitForRetry(session,h,gate);
        if(session.Budget<16000)return 47;
        string source=session.Address;
        if(!session.Stable())return Cycle.Changed(h);
        string zone;
        try{zone=session.CheckSite();}
        catch(NetworkMismatch){return 17;}
        catch(PortalHttpException http){return Rejected(session,h,retry,LoginResult.Http(http.StatusCode),false);}
        catch(Exception){return Defer(session,h,retry,13,false);}
        if(string.IsNullOrEmpty(zone))return 14;
        session.Wait(1600);
        int check;
        try{check=session.Probe();}
        catch(PortalHttpException http){return Rejected(session,h,retry,LoginResult.Http(http.StatusCode),false);}
        if(check!=10 && !session.Stable())return Cycle.Changed(h);
        if(!Cycle.Confirmed(check,source,session.Address)){
            h.Note("二次确认未通过，未提交");
            return check==11?Cycle.Changed(h):AfterProbe(session,h,check,false);
        }
        if(session.Budget<10500)return 47;
        int prepared;
        try{prepared=session.Prepare(zone);}
        catch(PortalHttpException http){
            return Rejected(session,h,retry,LoginResult.Http(http.StatusCode),false);
        }catch(Exception){return Defer(session,h,retry,13,false);}
        if(prepared==23)return Pause(session,h,retry);
        if(prepared==13 || prepared==14)return Defer(session,h,retry,prepared,false);
        if(prepared!=0)return prepared;
        if(!session.Stable())return Cycle.Changed(h);
        if(session.Shared){
            // A different client may have restored the common session while
            // we were preparing the challenge. No reservation until rechecked.
            if(session.Budget<9500)return 47;
            try{check=session.Probe();}
            catch(PortalHttpException http){return Rejected(session,h,retry,LoginResult.Http(http.StatusCode),false);}
            if(check!=11)return AfterProbe(session,h,check,false);
            if(!session.Stable()||!Cycle.Confirmed(check,source,session.Address))return Cycle.Changed(h);
        }
        if(session.Budget<6000)return 47;
        long previous=retry.Last;
        int stage=retry.Attempts;
        long start=session.Utc;
        // Wall time may have changed while verifying the interface.
        if(retry.Gate(start)!=0)return 21;
        retry.Reserve(start);
        h.Note("确认掉线，"+RetryState.AttemptName(retry.Attempts));
        session.Save(20); // Must complete durably before the request can leave.
        bool changed=!session.Stable();
        if(changed || session.Budget<5000){
            retry.Attempts=stage;retry.Last=previous;
            h.Note("未提交");
            return changed?Cycle.Changed(h):47;
        }
        LoginReply reply;
        try{reply=session.Submit();}
        catch(PortalHttpException http){reply=LoginResult.Http(http.StatusCode);}
        catch(Exception ex){
            h.Note("认证请求"+Health.Failure(ex));
            reply=LoginReply.Unknown;
        }
        h.Note(LoginResult.Label(reply));
        if(LoginResult.Stops(reply))return Pause(session,h,retry);
        // The server may have processed a request whose response was lost.
        // Only perform read-only checks here, never replay the submission.
        check=12;
        for(int i=0;i<2;i++){
            int wait=i==0?2200:3400;
            if(session.Budget<wait+1400)break;
            if(i==1)h.Note("延迟复查");
            session.Wait(wait);
            try{check=session.Probe();}
            catch(PortalHttpException http){
                var issue=LoginResult.Http(http.StatusCode);
                h.Note(LoginResult.Label(issue));
                if(LoginResult.Stops(issue))return Pause(session,h,retry);
                check=13;break;
            }
            if(check==0 || check==10 || check==17)return AfterProbe(session,h,check,true);
            if(!session.Stable())return Cycle.Changed(h);
        }
        h.Note(check==11?"复查未登录":"提交后未能确认认证结果");
        h.Note("间隔 "+RetryState.Interval(retry.Attempts)+" 分钟");
        return 22;
    }
}
