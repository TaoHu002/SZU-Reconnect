using System;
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
    const string V151="5E2616CA4910A03714F9602AD5C9625FCEF5E51E6E5B270A7560F97B92C91084";
    const string V150="3F4E23DE460A6BC6547D03BF765FFBDFE7B96D440682C778CD852675C6741130";
    const string V141="F708F5C459E2C62ED926DB0EE5F8E78236ADED4AE91BDCA57C51765D5B0FC93B";
    const string V140="884312294061E17B6B8F6EFECADA335BD25FA3DB0303EDA4A787BF4AB7180AF0";
    const string V130="0D6B0FE63ADF9361BCABDEDDA12B38A56D8EB9FFAD7F18812FD8150BF575141E";
    internal static bool Offered(string version){
        return version=="1.1.0.0" || version=="1.2.0.0" || version=="1.2.1.0" || version=="1.3.0.0" || version=="1.4.0.0" || version=="1.4.1.0" || version=="1.5.0.0" || version=="1.5.1.0";
    }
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
    internal static bool Supported(string fingerprint){return fingerprint==V110 || fingerprint==V120 || fingerprint==V121 || fingerprint==V130 || fingerprint==V140 || fingerprint==V141 || fingerprint==V150 || fingerprint==V151;}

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
        try{
            using(Installation.Acquire()){
                Installation.CheckFiles(true);
                string installed=Hash(Campus.Binary);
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
                // Keep the minute trigger from starting the previous worker
                // between migration of its history and the executable swap.
                task.Enabled=false;
                try{
                    Installation.WaitIdle(task);
                    Journal.Prepare();
                    using(var files=new Installation.Changes()){
                        step=8;
                        // 1.5.0 already has the protected guard record. Do not
                        // infer settings, login proof or throttling from history.
                        if(installed==V150 || installed==V151){
                            if(!Installation.Present(GuardState.FileName) || !GuardState.Current().Available)
                                throw new InvalidDataException("原保护记录无法核实");
                        }else GuardState.Stage(files,GuardState.Legacy(installed==V141));
                        files.Replace(Campus.Binary,temp=>{
                            File.Copy(source,temp,false);
                            if(Hash(temp)!=expected || Hash(Campus.Binary)!=installed)throw new IOException();
                        });
                        if(Hash(Campus.Binary)!=expected)throw new IOException();
                        step=9;
                        var prior=Journal.Read(Journal.Current).FirstOrDefault();
                        string priorRow=prior==null?null:string.Join("\t",prior);
                        var history=new FileInfo(Journal.Current);
                        long size=history.Length;
                        DateTime changed=history.LastWriteTimeUtc;
                        try{
                            task.Enabled=true;
                            task.Run(null);
                            step=10;
                            Verify(task,priorRow,size,changed);
                        }catch{
                            if((bool)task.Enabled)task.Enabled=false;
                            // Do not overwrite a binary that is still executing.
                            Installation.WaitIdle(task);
                            throw;
                        }
                        files.Commit();
                        step=11;
                    }
                }finally{if(!(bool)task.Enabled)task.Enabled=true;}
            }
            return 0;
        }catch{
            if(step>=8 && step<11){
                try{if(!Supported(Hash(Campus.Binary)))return 191;}
                catch{return 190;}
            }
            return 100+step;
        }
    }
}
