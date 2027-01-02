using System;
using System.IO;

// No scheduler registration, real credentials, installed files or network.
internal static class MaintenanceTests {
    static bool Locked(Func<IDisposable> open){
        try{using(open())return false;}
        catch(IOException ex){return (ex.HResult&0xffff)==32;}
    }
    internal sealed class Timer {
        public bool Enabled=true;
        public int Type;
        public string Delay="PT25S",EndBoundary="";
        public readonly Pattern Repetition=new Pattern();
    }
    internal sealed class Pattern {
        public string Interval="PT1M",Duration="";
    }
    internal sealed class Timers {
        public int Count=2;
        public Timer Boot=new Timer{Type=8},Clock=new Timer{Type=1};
        public Timer Item(int index){return index==1?Boot:Clock;}
    }
    static void Schedule(){
        var triggers=new Timers();
        var settings=new {
            RunOnlyIfNetworkAvailable=false,MultipleInstances=2,StartWhenAvailable=true,AllowDemandStart=true,
            DisallowStartIfOnBatteries=false,StopIfGoingOnBatteries=false,RunOnlyIfIdle=false,ExecutionTimeLimit="PT1M"};
        var task=new {Definition=new {Settings=settings,Triggers=triggers}};
        SelfTest.Assert(Installation.Scheduled(task),"boot + minute schedule");
        triggers.Clock.Repetition.Interval="PT60S";
        SelfTest.Assert(Installation.Scheduled(task),"equivalent ISO interval");
        triggers.Clock.Repetition.Interval="PT1M";
        triggers.Clock.Repetition.Duration="PT1H";
        SelfTest.Assert(!Installation.Scheduled(task),"finite minute trigger");
        triggers.Clock.Repetition.Duration="";triggers.Clock.EndBoundary="2020-01-01T00:00:00";
        SelfTest.Assert(!Installation.Scheduled(task),"expired minute trigger");
        triggers.Clock.EndBoundary="";triggers.Boot.Enabled=false;
        SelfTest.Assert(!Installation.Scheduled(task),"disabled boot trigger");
    }
    internal static void Run(){
        SelfTest.Assert(Upgrade.Supported("CCB6DA9F67C18E8A5FAD27281A7348A161700F9D223AA64026E3714FB9ACA449"),
            "published Windows 1.6.0 accepted");
        SelfTest.Assert(!Upgrade.Supported(null) && !Upgrade.Offered(null) && !Upgrade.Supported(""),
            "empty build information rejected");
        SelfTest.Assert(Installation.Compatible(false,"") && Installation.Compatible(true,Campus.Version+".0") &&
            !Installation.Compatible(true,"") && !Installation.Compatible(true,"1.6.0.0") &&
            !Installation.Compatible(true,"9.0.0.0"),"only an explicit upgrade can change the worker version");
        var guard=new GuardState{Available=true,Enabled=true,Proof=1,Reserved=2,FailStage=2};
        guard.UseLegacyFormat();
        SelfTest.Assert(guard.Encode().StartsWith("1|1|1|2|2|",StringComparison.Ordinal),
            "rollback preserves verified credentials, reservation and retry stage");
        Schedule();
        string dir=Path.Combine(Path.GetTempPath(),"szu-maint-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            using(Maintenance.Exclusive(dir,0))
                SelfTest.Assert(Locked(()=>Maintenance.Worker(dir)),"tick waits for maintenance");
            using(Maintenance.Worker(dir))
                SelfTest.Assert(Locked(()=>Maintenance.Exclusive(dir,0)),"maintenance waits for tick");
            SelfTest.Assert(File.Exists(Maintenance.Gate(dir)),"leftover gate is reusable");
            string old=Maintenance.Key(dir,false),nic=Maintenance.Adapter(dir,false);
            File.WriteAllText(old,"mock");File.WriteAllText(nic,"first");
            SelfTest.Assert(!Maintenance.Active(dir),"pre-upgrade slot is active");
            using(var changes=new Installation.Changes()){
                Maintenance.StagePair(changes,dir,"second",new byte[]{42});
                SelfTest.Assert(Maintenance.Active(dir),"new pair selected together");
            }
            SelfTest.Assert(!Maintenance.Active(dir) && File.ReadAllText(old)=="mock" &&
                File.ReadAllText(nic)=="first","failed save restored both files");
            using(var changes=new Installation.Changes()){
                Maintenance.StagePair(changes,dir,"second",new byte[]{42});
                changes.Commit();
            }
            Maintenance.ClearSlot(dir,false);
            SelfTest.Assert(Maintenance.Active(dir) && !File.Exists(old) &&
                File.ReadAllText(Maintenance.Adapter(dir,true))=="second" &&
                File.ReadAllBytes(Maintenance.Key(dir,true))[0]==42,"committed pair");
            using(var changes=new Installation.Changes())
                Maintenance.StagePair(changes,dir,"third",new byte[]{43});
            SelfTest.Assert(Maintenance.Active(dir) && !File.Exists(old),"rollback existing selector");
            File.WriteAllBytes(Maintenance.Selector(dir),new byte[]{2});
            bool rejected=false;
            try{Maintenance.Active(dir);}catch(InvalidDataException){rejected=true;}
            SelfTest.Assert(rejected,"damaged selector cannot silently pick a stale credential");
        }finally{
            foreach(string file in Directory.GetFiles(dir))File.Delete(file);
            Directory.Delete(dir,false);
        }
    }
}
