using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

internal static class Upgrade {
    // Known builds only. Do not recreate the scheduled task, clear lockout
    // state, read the saved credential, or truncate either history file.
    const string V110="1CBDF8CCE3F5C94B9DDA5D79A872BDFAA456DE74EF883825C0B0CCEADF829445";
    const string V120="66467EEBB066F76E72EE23EC9B0FB6D9F80031E333C10626ADDDDEB4169C58E9";
    const string V121="5FE8CDF5C8721B4FF83C03A27A5D30B8833BB3E7836BE638093EB12525E8415B";
    const string V161="84538066B5FC612ECA21D226237ADB385F4AD4CD029D8E2F68B6E6A88F5E49B3";
    const string V160="CCB6DA9F67C18E8A5FAD27281A7348A161700F9D223AA64026E3714FB9ACA449";
    const string V151="5E2616CA4910A03714F9602AD5C9625FCEF5E51E6E5B270A7560F97B92C91084";
    const string V150="3F4E23DE460A6BC6547D03BF765FFBDFE7B96D440682C778CD852675C6741130";
    const string V141="F708F5C459E2C62ED926DB0EE5F8E78236ADED4AE91BDCA57C51765D5B0FC93B";
    const string V140="884312294061E17B6B8F6EFECADA335BD25FA3DB0303EDA4A787BF4AB7180AF0";
    const string V130="0D6B0FE63ADF9361BCABDEDDA12B38A56D8EB9FFAD7F18812FD8150BF575141E";
    static readonly Dictionary<string,string> Releases=new Dictionary<string,string>(StringComparer.Ordinal){
        {"1.1.0.0",V110},{"1.2.0.0",V120},{"1.2.1.0",V121},{"1.3.0.0",V130},
        {"1.4.0.0",V140},{"1.4.1.0",V141},{"1.5.0.0",V150},{"1.5.1.0",V151},{"1.6.0.0",V160},{"1.6.1.0",V161}
    };
    internal static bool Offered(string version){return version!=null && Releases.ContainsKey(version);}
    internal static string Error(int exit){
        switch(exit){
            case 1:return "需要管理员权限才能更新后台。";
            case 3:return "未匹配到支持原位升级的发行版本。旧程序已保留。";
            case 4:return "计划任务缺失、停用或已更改，请先核对任务配置。";
            case 107:return "后台仍在运行或日志暂不可写，请稍后再试。";
            case 108:return "未能替换程序。请关闭旧版窗口再试。";
            case 109:case 110:return "未验证到新版本的完整检查，已回到旧版。";
            case 190:case 191:return "回滚结果未确认。请核实安装目录、任务和最新记录。";
            default:return "请检查应用安装文件和后台任务，勿重复提交密码。";
        }
    }
    static string Hash(string file){
        using(var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    internal static bool Supported(string fingerprint){return Releases.ContainsValue(fingerprint);}

    // The previous build already wrote logs. A pre-existing valid row is not
    // evidence of success: require a new, complete, matching status and record.
    internal static bool Completed(string[] latest,string priorRow,string state,int exit){
        if(latest==null || latest.Length!=Journal.Columns || priorRow==string.Join("\t",latest))return false;
        int code;
        return int.TryParse(latest[1],out code) && code!=19 && code!=20 && code!=30 && code!=31 &&
            code==exit && !string.IsNullOrEmpty(state) && new RetryState().Load(state.Trim()) &&
            state.StartsWith(latest[0]+"|"+latest[1]+"|",StringComparison.Ordinal);
    }
    static void Verify(dynamic task,string priorRow,long priorLength,DateTime priorTime){
        for(int i=0;i<268;i++){
            Thread.Sleep(250);
            if((int)task.State!=3)continue;
            try{
                var file=new FileInfo(Journal.Current);
                if(file.Length==priorLength && file.LastWriteTimeUtc==priorTime)continue;
                var current=Journal.Read(Journal.Current).FirstOrDefault();
                if(Completed(current,priorRow,StateFile.Read(Campus.State),(int)task.LastTaskResult))return;
            }catch(IOException){/* Race with the next periodic tick. */}
        }
        throw new TimeoutException("未能验证新的后台记录");
    }
    internal static int Apply(){
        if(!Campus.IsAdmin())return 1;
        int step=2;
        string installed=null;
        try{
            using(Installation.Acquire()){
                Installation.CheckFiles(true);
                installed=Hash(Campus.Binary);
                if(!Supported(installed))return 3;
                step=4;
                dynamic folder=Installation.Scheduler().GetFolder("\\");
                dynamic task=Installation.Existing(folder);
                if(task==null || !(bool)task.Enabled || !Installation.Scheduled(task))return 4;
                step=5;
                string source=Installation.Source;
                string expected=Hash(source);
                if(expected==installed)return 3;
                step=7;
                // Old workers predate the gate. Wait on both sides of the
                // atomic swap before taking the new worker's baseline.
                IDisposable gate=Maintenance.Exclusive(Campus.Dir);
                try{
                    Installation.WaitIdle(task);
                    Journal.Prepare();
                    using(var files=new Installation.Changes()){
                        step=8;
                        // 1.5.0 already has the protected guard record. Do not
                        // infer settings, login proof or throttling from history.
                        bool hasGuard=installed==V150 || installed==V151 || installed==V160 || installed==V161;
                        if(hasGuard){
                            if(!Installation.Present(GuardState.FileName) || !GuardState.Current().Available)
                                throw new InvalidDataException("原保护记录无法核实");
                        }else GuardState.Stage(files,GuardState.Legacy(installed==V141));
                        files.Replace(Campus.Binary,temp=>{
                            File.Copy(source,temp,false);
                            if(Hash(temp)!=expected || Hash(Campus.Binary)!=installed)throw new IOException();
                        });
                        if(Hash(Campus.Binary)!=expected)throw new IOException();
                        Installation.WaitIdle(task);
                        step=9;
                        var prior=Journal.Read(Journal.Current).FirstOrDefault();
                        string priorRow=prior==null?null:string.Join("\t",prior);
                        var history=new FileInfo(Journal.Current);
                        long size=history.Length;
                        DateTime changed=history.LastWriteTimeUtc;
                        gate.Dispose();gate=null;
                        try{
                            task.Run(null);
                            step=10;
                            Verify(task,priorRow,size,changed);
                        }catch{
                            try{
                                gate=Maintenance.Exclusive(Campus.Dir);
                                Installation.WaitIdle(task);
                                if(hasGuard){
                                    // Preserve reservations made by the first tick. Old
                                    // workers do not understand the new observation fields.
                                    var guard=GuardState.Current();
                                    if(installed!=V161)guard.UseLegacyFormat();
                                    using(var format=new Installation.Changes()){
                                        GuardState.Stage(format,guard);
                                        format.Commit();
                                    }
                                }
                            }catch{
                                files.KeepBackups();
                                return 191;
                            }
                            throw;
                        }
                        files.Commit();
                        step=11;
                    }
                }finally{if(gate!=null)gate.Dispose();}
            }
            return 0;
        }catch{
            if(step>=8 && step<11){
                try{
                    if(Hash(Campus.Binary)!=installed)return 191;
                    dynamic original=Installation.Existing(Installation.Scheduler().GetFolder("\\"));
                    if(original==null || !(bool)original.Enabled || !Installation.Scheduled(original))return 191;
                }
                catch{return 190;}
            }
            return 100+step;
        }
    }
}
