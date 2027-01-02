using System;
using System.Collections.Generic;
using System.IO;

internal partial class SelfTest {
    sealed class SyntheticLogin:IRecoverySteps {
        public readonly RetryState Retry=new RetryState();
        public readonly Health H=new Health{Portal="未登录"};
        internal int Seconds=50,Ready,Status=11,After,SwitchAt,Calls,Probes,Sends,Writes,Reads;
        public bool Shared{get;set;}
        internal bool NoSite,WriteError,Rejected,SendError,NoInternet,SlowSave;
        internal string LastStep="";
        internal readonly List<int> Reservations=new List<int>();
        public int Budget {get{return Seconds*1000;}}
        internal long Now=Noon.Ticks;
        public long Utc {get{return Now;}}
        public string Address {get{return "192.0.2.1";}}
        public bool Stable(){return ++Calls!=SwitchAt;}
        public string CheckSite(){LastStep="site";return NoSite?"":"3";}
        public int Probe(){if(ThrowOnProbe!=null)throw ThrowOnProbe;int c=(++Probes==1?Status:Probes>=3&&Late.HasValue?Late.Value:After);H.Portal=Health.AuthText(c);return c;}
        public int Prepare(string zone){Reads++;LastStep="ready";if(ThrowOnPrepare!=null)throw ThrowOnPrepare;return Ready;}
        internal int? Late;
        internal LoginReply Reply=LoginReply.Accepted;
        internal Exception ThrowOnSubmit,ThrowOnPrepare,ThrowOnProbe;
        public LoginReply Submit(){
            Sends++;
            Assert(LastStep=="saved" && Retry.Last==Utc && Retry.Attempts>0,"counter saved before send");
            LastStep="submitted";
            if(SendError)throw new IOException("private synthetic text");
            if(ThrowOnSubmit!=null)throw ThrowOnSubmit;
            return Rejected?LoginReply.Account:Reply;
        }
        public void Save(int code){
            if(WriteError)throw new IOException("write test");
            LastStep="saved";Reservations.Add(code);Writes++;
            if(SlowSave)Seconds=3;
        }
        public void External(){H.A=H.B=NoInternet?Health.Timeout:Health.Good;}
        public void Wait(int ms){Seconds-=ms/1000;}
        internal int Run(){return Recovery.Run(this,H,Retry);}
    }
    static void RecoveryScenarios(){
        var f=new SyntheticLogin();
        Assert(f.Run()==1 && f.Sends==1 && f.Writes==1 && f.Reads==1 && f.H.Internet,"offline to online");
        f=new SyntheticLogin{NoInternet=true};
        Assert(f.Run()==40 && f.Sends==1 && !f.H.Internet,"login succeeded but no Internet");
        f=new SyntheticLogin{Status=0};
        Assert(f.Run()==0 && f.Reads==0 && f.Sends==0,"user manual login in progress");
        f=new SyntheticLogin{Status=13};
        Assert(f.Run()==45 && f.Reads==0 && f.Sends==0,"inconclusive status never submits");
        f=new SyntheticLogin{Status=10};
        Assert(f.Run()==10 && f.Reads==0 && f.Sends==0,"cable removed before submit");
        f=new SyntheticLogin{Seconds=15};
        Assert(f.Run()==47 && f.Reads==0 && f.Sends==0 && f.LastStep=="","low deadline");
        f=new SyntheticLogin{NoSite=true};
        Assert(f.Run()==14 && f.Reads==0 && f.Sends==0,"no portal confirmation");
        foreach(int issue in new[]{14,24}){
            f=new SyntheticLogin{Ready=issue};
            Assert(f.Run()==issue && f.Reads==1 && f.Sends==0 && f.Writes==0,"unavailable prerequisites "+issue);
        }
        for(int n=1;n<=6;n++){
            f=new SyntheticLogin{SwitchAt=n};
            Assert(f.Run()==25 && f.Sends==(n<=4?0:1) && f.Retry.Attempts==f.Sends && !f.H.Internet,"address race "+n);
        }
        f=new SyntheticLogin{SlowSave=true};
        f.Retry.Attempts=1;f.Retry.Last=f.Utc-TimeSpan.FromMinutes(10).Ticks;
        long previous=f.Retry.Last;
        Assert(f.Run()==47 && f.Sends==0 && f.Retry.Attempts==1 && f.Retry.Last==previous,"slow disk restores reservation");
        f=new SyntheticLogin{WriteError=true};
        bool failed=false;try{f.Run();}catch(IOException){failed=true;}
        Assert(failed && f.Sends==0,"cannot login if reservation failed");
        f=new SyntheticLogin{Rejected=true};
        Assert(f.Run()==23 && f.Sends==1 && f.Writes==2 && f.Reservations[1]==23 && f.Retry.Attempts==3,"reject persists block");
        Assert(f.Run()==23 && f.Sends==1 && f.Reads==1 && f.Probes==1,"block without a second read");
        f=new SyntheticLogin{SendError=true,After=13};
        Assert(f.Run()==22 && f.Sends==1 && !f.H.Action.Contains("private"),"ambiguous response redaction");
        Assert(f.Run()==21 && f.Sends==1 && f.Reads==1,"cooldown");
        f=new SyntheticLogin{SendError=true,After=0};
        Assert(f.Run()==1 && f.Sends==1,"lost response but recovery verified");
        f=new SyntheticLogin{After=11};
        f.Retry.Attempts=2;f.Retry.Last=f.Utc-TimeSpan.FromMinutes(10).Ticks;
        Assert(f.Run()==22 && f.Retry.Gate(f.Utc+TimeSpan.FromMinutes(20).Ticks)==0,"third temporary failure resumes");
        f=new SyntheticLogin{After=10};
        Assert(f.Run()==10 && f.Sends==1 && !f.H.Internet,"cable lost after request");
    }
}
