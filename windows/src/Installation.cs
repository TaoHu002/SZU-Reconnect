using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static class Installation {
    static readonly SecurityIdentifier Admins=new SecurityIdentifier("S-1-5-32-544");
    static readonly SecurityIdentifier SystemUser=new SecurityIdentifier("S-1-5-18");
    static readonly SecurityIdentifier Users=new SecurityIdentifier("S-1-5-32-545");
    internal static string Source { get {return Application.ExecutablePath;} }
    static bool RunningInstalled { get {return string.Equals(Source,Campus.Binary,StringComparison.OrdinalIgnoreCase);} }
    internal static bool MatchingVersion(){
        return Compatible(File.Exists(Campus.Binary),Campus.InstalledVersion());
    }
    internal static bool Compatible(bool exists,string version){return !exists || version==Campus.Version+".0";}
    static void RequireCompatible(){
        if(!MatchingVersion())throw new InvalidOperationException("后台版本已变化，请重新打开设置");
    }

    // Never follow a substituted directory or file from an elevated installer.
    internal static bool Present(string path,bool directory=false){
        FileAttributes attr;
        try{attr=File.GetAttributes(path);}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
        if((attr&FileAttributes.ReparsePoint)!=0 || ((attr&FileAttributes.Directory)!=0)!=directory)
            throw new IOException("安装路径类型异常");
        return true;
    }
    static void DirectoryFor(string path,bool vault){
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        var inherit=InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit;
        foreach(var sid in new[]{Admins,SystemUser,Campus.Account,Users}){
            if(vault && sid==Users)continue;
            var rights=(sid==Admins||sid==SystemUser)?FileSystemRights.FullControl:FileSystemRights.ReadAndExecute;
            acl.AddAccessRule(new FileSystemAccessRule(sid,rights,inherit,PropagationFlags.None,AccessControlType.Allow));
        }
        acl.SetOwner(Admins);
        if(!Present(path,true))Directory.CreateDirectory(path,acl);
        if(!Present(path,true))throw new IOException();
        Directory.SetAccessControl(path,acl);
    }
    internal static IDisposable Acquire(){
        if(!Campus.IsAdmin() || !Present(Campus.Dir,true))throw new UnauthorizedAccessException();
        // No writes. A stale file after power loss is harmless, unlike a stale CreateNew sentinel.
        string path=Path.Combine(Campus.Dir,".setup.lock");
        Present(path);
        return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,
            FileShare.None,4096,FileOptions.DeleteOnClose);
    }
    internal static void CheckFiles(bool requireExisting){
        if(!Present(Campus.Vault,true) && requireExisting)throw new DirectoryNotFoundException();
        foreach(string path in new[]{Campus.Binary,Campus.Key,Campus.AdapterFile,Campus.State})
            if(!Present(path)&&requireExisting)throw new FileNotFoundException();
        foreach(string path in Journal.Files)Present(path);
        Present(GuardState.FileName);
    }
    internal static dynamic Scheduler(){
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        service.Connect();
        return service;
    }
    internal static dynamic Existing(dynamic folder){
        dynamic task;
        try{task=folder.GetTask(Campus.Name);}
        catch(FileNotFoundException){return null;}
        catch(COMException e){if((uint)e.HResult==0x80070002u)return null;throw;}
        dynamic def=task.Definition;
        string uid=(string)def.Principal.UserId;
        bool correctUser=uid==Campus.Account.Value ||
            new NTAccount(uid).Translate(typeof(SecurityIdentifier)).Equals(Campus.Account);
        if(!correctUser || (int)def.Actions.Count!=1 ||
           !string.Equals((string)def.Actions.Item(1).Path,Campus.Binary,StringComparison.OrdinalIgnoreCase) ||
           !string.Equals((string)def.Actions.Item(1).WorkingDirectory,Campus.Dir,StringComparison.OrdinalIgnoreCase) ||
           (string)def.Actions.Item(1).Arguments!="--tick")
            throw new InvalidOperationException("存在其他同名任务，未修改");
        return task;
    }
    internal static bool Scheduled(dynamic task){
        dynamic settings=task.Definition.Settings;
        // Offline execution and a single worker are required for durable retry reservations.
        if((bool)settings.RunOnlyIfNetworkAvailable || (int)settings.MultipleInstances!=2 ||
            !(bool)settings.StartWhenAvailable || !(bool)settings.AllowDemandStart ||
            (bool)settings.DisallowStartIfOnBatteries || (bool)settings.StopIfGoingOnBatteries ||
            (bool)settings.RunOnlyIfIdle || !OneMinute((string)settings.ExecutionTimeLimit))return false;
        dynamic triggers=task.Definition.Triggers;
        if((int)triggers.Count!=2)return false;
        bool boot=false,clock=false;
        for(int i=1;i<=2;i++){
            dynamic trigger=triggers.Item(i);
            if(!(bool)trigger.Enabled || !string.IsNullOrEmpty((string)trigger.EndBoundary))return false;
            if((int)trigger.Type==8)boot=(string)trigger.Delay=="PT25S";
            if((int)trigger.Type==1)clock=OneMinute((string)trigger.Repetition.Interval) &&
                string.IsNullOrEmpty((string)trigger.Repetition.Duration);
        }
        return boot && clock;
    }
    static bool OneMinute(string duration){
        if(string.IsNullOrEmpty(duration))return false;
        try{return System.Xml.XmlConvert.ToTimeSpan(duration)==TimeSpan.FromMinutes(1);}
        catch(FormatException){return false;}
        catch(OverflowException){return false;}
    }
    internal static void WaitIdle(dynamic task){
        for(int i=0;i<250;i++){
            int state=(int)task.State;
            if(state==3 || (state==1 && (int)task.GetInstances(0).Count==0))return;
            Thread.Sleep(250);
        }
        throw new TimeoutException("上一轮检查仍在运行");
    }
    static dynamic Register(dynamic svc,dynamic folder){
        string account=Campus.Account.Translate(typeof(NTAccount)).Value;
        dynamic def=svc.NewTask(0);
        def.RegistrationInfo.Description="每分钟检查深大校园网认证和外网，确认掉线后使用本机受保护的凭据登录。";
        def.Principal.UserId=account;def.Principal.LogonType=5;def.Principal.RunLevel=0;
        dynamic settings=def.Settings;
        settings.Enabled=true;settings.RunOnlyIfIdle=false;settings.StartWhenAvailable=true;settings.MultipleInstances=2;
        settings.AllowDemandStart=true;settings.DisallowStartIfOnBatteries=false;
        settings.StopIfGoingOnBatteries=false;settings.RunOnlyIfNetworkAvailable=false;
        settings.ExecutionTimeLimit="PT1M";
        dynamic boot=def.Triggers.Create(8);boot.Delay="PT25S";boot.Enabled=true;
        dynamic clock=def.Triggers.Create(1);
        clock.StartBoundary=DateTime.Now.AddMinutes(1).ToString("yyyy-MM-ddTHH:mm:ss",CultureInfo.InvariantCulture);
        clock.Repetition.Interval="PT1M";clock.Enabled=true;
        dynamic action=def.Actions.Create(0);
        action.Path=Campus.Binary;action.Arguments="--tick";action.WorkingDirectory=Campus.Dir;
        // TASK_CREATE only. A concurrent registration must not be overwritten.
        return folder.RegisterTaskDefinition(Campus.Name,def,2,account,null,5);
    }

    // Configuration swaps happen only while the old task is idle. Each backup
    // stays in its original ACL-protected directory, including encrypted data.
    internal sealed class Changes:IDisposable {
        readonly Stack<Action> undo=new Stack<Action>();
        readonly List<string> discard=new List<string>();
        bool committed,keep;
        // Inactive private slot files are never read until the single-byte
        // selector is published. Do not leave a random credential temp file
        // behind if power is lost in the middle of the write.
        internal void Inactive(string path,byte[] data){
            using(var output=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                undo.Push(()=>File.Delete(path));
                output.Write(data,0,data.Length);
                output.Flush(true);
            }
        }
        internal void Replace(string path,Action<string> stage){
            string temp=Path.Combine(Path.GetDirectoryName(path),".szu-"+Guid.NewGuid().ToString("N"));
            string old=temp+".old";
            discard.Add(temp);
            stage(temp);
            using(var written=File.Open(temp,FileMode.Open,FileAccess.Write,FileShare.None))written.Flush(true);
            if(Present(path)){
                File.Replace(temp,path,old);
                undo.Push(()=>File.Replace(old,path,null));
                discard.Add(old);
            }else{
                File.Move(temp,path);
                undo.Push(()=>File.Delete(path));
            }
        }
        internal void Commit(){committed=true;}
        internal void KeepBackups(){keep=true;}
        public void Dispose(){
            if(keep)return;
            bool error=false;
            while(!committed && undo.Count!=0){
                try{undo.Pop()();}catch{error=true;}
            }
            // If a rollback was blocked, leave its backup available to an admin.
            foreach(string path in discard){
                if(!committed && path.EndsWith(".old",StringComparison.Ordinal))continue;
                try{File.Delete(path);}catch{error=true;}
            }
            if(error)throw new IOException("无法完整回滚或清理安装文件");
        }
    }
    // A network-adapter change must not read or re-encrypt a saved password.
    // Preserve the existing retry counters even when the previous tick paused.
    internal static string NextAdapterState(string previous){
        var old=StateFile.Parse(previous);
        if(old==null)throw new InvalidDataException();
        return string.Format(CultureInfo.InvariantCulture,"{0}|19|{1}|{2}",Journal.Now(),old.Attempts,old.Last);
    }
    internal static void ChangeAdapter(string previousId,string id,string expectedAddress){
        using(Acquire()){
            RequireCompatible();
            CheckFiles(true);
            dynamic task=Existing(Scheduler().GetFolder("\\"));
            if(task==null || !(bool)task.Enabled || !Scheduled(task))
                throw new InvalidOperationException("任务未启用或已更改");
            using(Maintenance.Exclusive(Campus.Dir)){
                if(!string.Equals(previousId,File.ReadAllText(Campus.AdapterFile).Trim(),StringComparison.Ordinal))
                    throw new InvalidOperationException("网卡设置已更改");
                var profile=NetworkProfile.Parse(id);
                var adapter=profile==null?null:Adapter.Find(profile.Id);
                if(adapter==null || !profile.Matches(adapter) || adapter.Address!=expectedAddress)throw new IOException("所选网卡地址变化");
                string next=NextAdapterState(StateFile.ReadForWorker(Campus.State));
                using(var changes=new Changes()){
                    var guard=GuardState.Current();
                    if(profile.Shared)guard.Enabled=false;
                    guard.Proof=0;guard.ResetEvidence();
                    GuardState.Stage(changes,guard);
                    changes.Replace(Campus.AdapterFile,t=>File.WriteAllText(t,id));
                    changes.Replace(Campus.State,t=>File.WriteAllText(t,next));
                    changes.Commit();
                }
            }
            RequestTick(task);
        }
    }
    internal static void SetGuard(bool enabled){
        using(Acquire()){
            RequireCompatible();
            CheckFiles(true);
            dynamic task=Existing(Scheduler().GetFolder("\\"));
            if(task==null || !(bool)task.Enabled || !Scheduled(task))throw new InvalidOperationException("请先检查后台任务");
            using(Maintenance.Exclusive(Campus.Dir)){
                using(var changes=new Changes()){
                    var guard=GuardState.Current();
                    var profile=NetworkProfile.Parse(File.ReadAllText(Campus.AdapterFile).Trim());
                    if(enabled&&(profile==null||profile.Shared))throw new InvalidOperationException();
                    if(guard.Available && guard.Enabled==enabled)return;
                    guard.Enabled=enabled;guard.ResetEvidence();
                    GuardState.Stage(changes,guard);
                    changes.Commit();
                }
            }
        }
    }
    static void RequestTick(dynamic task){
        // A committed configuration remains valid if the on-demand run is
        // unavailable. The enabled minute trigger is the fallback.
        try{task.Run(null);}catch(COMException){}
    }
    internal static bool PrivateCredential(FileSecurity acl){
        // Machine-scope DPAPI relies on file permissions for isolation.
        var raw=new RawSecurityDescriptor(acl.GetSecurityDescriptorBinaryForm(),0);
        if(raw.DiscretionaryAcl==null)return false;
        foreach(FileSystemAccessRule rule in acl.GetAccessRules(true,true,typeof(SecurityIdentifier))){
            if(rule.AccessControlType!=AccessControlType.Allow)continue;
            if(!rule.IdentityReference.Equals(Admins) && !rule.IdentityReference.Equals(SystemUser) &&
               !rule.IdentityReference.Equals(Campus.Account))return false;
        }
        return true;
    }
    internal static byte[] LoadCredential(){
        if(!Present(Campus.Vault,true)||!Present(Campus.Key))throw new FileNotFoundException();
        using(var file=File.Open(Campus.Key,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(file.Length<1 || file.Length>65536 || !PrivateCredential(file.GetAccessControl()))
                throw new InvalidDataException("保存的配置或访问权限异常");
            var data=new byte[(int)file.Length];int at=0;
            while(at<data.Length){
                int n=file.Read(data,at,data.Length-at);
                if(n==0)throw new EndOfStreamException();
                at+=n;
            }
            return ProtectedData.Unprotect(data,null,DataProtectionScope.LocalMachine);
        }
    }
    static bool SameConfiguration(byte[] candidate){
        if(!Present(Campus.Key))return false;
        byte[] existing;
        try{existing=LoadCredential();}
        catch(CryptographicException){return false;}
        catch(InvalidDataException){return false;} // Do not read an oversized or improperly shared old file.
        try{
            byte[] plain=ProtectedData.Unprotect(candidate,null,DataProtectionScope.LocalMachine);
            try{return plain.SequenceEqual(existing);}
            finally{Array.Clear(plain,0,plain.Length);}
        }finally{Array.Clear(existing,0,existing.Length);}
    }
    internal static string ConfigState(bool same,string previous){
        if(!same)return Journal.Now()+"|19|0|0";
        if(StateFile.Parse(previous)==null)return Journal.Now()+"|48|3|"+DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);
        return NextAdapterState(previous);
    }
    internal static void Install(string name,string pwd,string nicId,string expectedAddress,bool enableGuard=false){
        if(!Campus.IsAdmin())throw new UnauthorizedAccessException();
        RequireCompatible();
        if(string.IsNullOrWhiteSpace(name)||string.IsNullOrEmpty(pwd) || name.Contains("\0") || pwd.Contains("\0"))
            throw new ArgumentException();
        if(Encoding.UTF8.GetByteCount(name)>512 || Encoding.UTF8.GetByteCount(pwd)>512)
            throw new ArgumentException("账号或密码过长");
        byte[] raw=Encoding.UTF8.GetBytes(name+"\0"+pwd),encrypted;
        try{encrypted=ProtectedData.Protect(raw,null,DataProtectionScope.LocalMachine);}
        finally{Array.Clear(raw,0,raw.Length);}
        DirectoryFor(Campus.Dir,false);
        using(Acquire()){
            RequireCompatible();
            dynamic service=Scheduler(),folder=service.GetFolder("\\");
            dynamic task=Existing(folder);
            if(task!=null && (!(bool)task.Enabled || !Scheduled(task)))
                throw new InvalidOperationException("后台任务已停用或已更改");
            CheckFiles(false);
            DirectoryFor(Campus.Vault,true);
            bool previous=task!=null;
            using(Maintenance.Exclusive(Campus.Dir)){
                var profile=NetworkProfile.Parse(nicId);
                var current=profile==null?null:Adapter.Find(profile.Id);
                if(current==null || !profile.Matches(current) || current.Address!=expectedAddress)throw new IOException("所选网卡已断开或地址已变化");
                bool same=SameConfiguration(encrypted);
                string next=ConfigState(same,same && Present(Campus.State)?StateFile.ReadForWorker(Campus.State):"");
                var guard=Present(GuardState.FileName)?GuardState.Current():GuardState.Legacy(previous);
                if(!guard.Available)guard=new GuardState{Available=true,Reserved=DateTime.UtcNow.Ticks};
                if(!same || !Present(Campus.AdapterFile) ||
                   !string.Equals(File.ReadAllText(Campus.AdapterFile).Trim(),nicId,StringComparison.Ordinal))guard.Proof=0;
                guard.Enabled=enableGuard&&!profile.Shared;guard.ResetEvidence();
                Journal.Prepare();
                bool oldSlot=Maintenance.Active(Campus.Vault);
                using(var changes=new Changes()){
                    // Settings may provision a missing worker, never replace an existing one.
                    if(!Present(Campus.Binary))changes.Replace(Campus.Binary,t=>File.Copy(Source,t,false));
                    // Invalidate old evidence before the credential/adapter pair becomes visible.
                    GuardState.Stage(changes,guard);
                    Maintenance.StagePair(changes,Campus.Vault,nicId,encrypted);
                    changes.Replace(Campus.State,t=>File.WriteAllText(t,next));
                    var acl=File.GetAccessControl(Campus.State);
                    acl.SetAccessRule(new FileSystemAccessRule(Campus.Account,FileSystemRights.Write,AccessControlType.Allow));
                    File.SetAccessControl(Campus.State,acl);
                    if(!previous)task=Register(service,folder);
                    changes.Commit();
                }
                Maintenance.ClearSlot(Campus.Vault,oldSlot);
            }
            RequestTick(task);
        }
    }

    static void RemoveEmpty(string path){
        if(Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())Directory.Delete(path,false);
    }
    internal static void Uninstall(){
        if(!Campus.IsAdmin())throw new UnauthorizedAccessException();
        dynamic folder=Scheduler().GetFolder("\\");
        if(!Present(Campus.Dir,true)){
            if(Existing(folder)!=null)folder.DeleteTask(Campus.Name,0);
            return;
        }
        using(Acquire()){
            RequireCompatible();
            Present(Campus.Vault,true);
            Present(Campus.Binary);Present(Campus.State);Present(GuardState.FileName);
            foreach(string path in Journal.Files)Present(path);
            dynamic task=Existing(folder);
            using(Maintenance.Exclusive(Campus.Dir)){
                if(task!=null){
                    WaitIdle(task);
                    folder.DeleteTask(Campus.Name,0);
                }
                Maintenance.ClearSlot(Campus.Vault,false);
                Maintenance.ClearSlot(Campus.Vault,true);
                string selector=Maintenance.Selector(Campus.Vault);
                if(Present(selector))File.Delete(selector);
                RemoveEmpty(Campus.Vault);
                foreach(string file in Journal.Files)File.Delete(file);
                File.Delete(Campus.State);File.Delete(GuardState.FileName);
                if(!RunningInstalled)File.Delete(Campus.Binary);
            }
            File.Delete(Maintenance.Gate(Campus.Dir));
        }
        RemoveEmpty(Campus.Dir);
    }
}
