using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Windows.Forms;

// On-demand, read-only checks. Only the local interactive window reads the
// power policy and startup mode. None of this is needed for authentication.
internal sealed class PowerPlan {
    internal uint? Sleep,Hibernate;
    internal string Source="未知";
    static readonly Guid SleepGroup=new Guid("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    static readonly Guid Standby=new Guid("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
    static readonly Guid HibernateIdle=new Guid("9d7815a6-7ee4-497e-8888-515a05f02364");
    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr key,out IntPtr ptr);
    [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr key,IntPtr scheme,ref Guid group,ref Guid setting,out uint value);
    [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr key,IntPtr scheme,ref Guid group,ref Guid setting,out uint value);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr ptr);
    static uint? ReadSetting(IntPtr scheme,Guid setting,bool ac){
        Guid group=SleepGroup;uint value;
        uint result=ac?PowerReadACValueIndex(IntPtr.Zero,scheme,ref group,ref setting,out value)
                      :PowerReadDCValueIndex(IntPtr.Zero,scheme,ref group,ref setting,out value);
        return result==0?(uint?)value:null;
    }
    internal static PowerPlan Current(){
        var plan=new PowerPlan();
        IntPtr ptr=IntPtr.Zero;
        try{
            var line=SystemInformation.PowerStatus.PowerLineStatus;
            if(line!=PowerLineStatus.Online && line!=PowerLineStatus.Offline)return plan;
            bool ac=line==PowerLineStatus.Online;
            plan.Source=ac?"接通电源":"使用电池";
            if(PowerGetActiveScheme(IntPtr.Zero,out ptr)!=0 || ptr==IntPtr.Zero)return plan;
            plan.Sleep=ReadSetting(ptr,Standby,ac);
            plan.Hibernate=ReadSetting(ptr,HibernateIdle,ac);
        }catch{ /* A missing policy is unknown, not a guarantee the host stays awake. */ }
        finally{if(ptr!=IntPtr.Zero)LocalFree(ptr);}
        return plan;
    }
    internal static string Delay(uint? value){
        if(!value.HasValue)return "未知";
        if(value==0)return "从不";
        if(value%3600==0)return value.Value/3600+" 小时";
        if(value%60==0)return value.Value/60+" 分钟";
        return value.Value+" 秒";
    }
}

internal sealed class RemoteCheck {
    internal sealed class Finding {
        internal readonly int Level;
        internal readonly string Title,Status,Advice;
        internal Finding(int level,string title,string status,string advice){
            Level=level;Title=title;Status=status;Advice=advice;
        }
    }
    internal readonly List<Finding> Items=new List<Finding>();
    internal readonly DateTime At;
    internal int Issues {get{return Items.FindAll(x=>x.Level!=0).Count;}}
    internal string Headline {get{return Issues==0?"本机检查通过":"有 "+Issues+" 项需要核实";}}
    RemoteCheck(DateTime at){At=at;}
    internal static RemoteCheck Inspect(Overview overview,StateFile state){
        var local=new Health();local.Inspect();
        string start="未知";
        try{
            using(var service=new ServiceController("GameViewerService")){
                switch(service.StartType){
                    case ServiceStartMode.Automatic:start="自动";break;
                    case ServiceStartMode.Manual:start="手动";break;
                    case ServiceStartMode.Disabled:start="已禁用";break;
                }
            }
        }catch{}
        return Evaluate(DateTime.Now,state,overview==null?null:overview.Item,local,start,PowerPlan.Current());
    }
    internal static RemoteCheck Evaluate(DateTime now,StateFile state,Reading r,Health local,string start,PowerPlan power){
        var check=new RemoteCheck(now);
        bool fresh=state!=null && !state.Stale(now) && !state.Ahead(now) && r!=null &&
            state.At==r.Time && state.Code==r.Code && !r.Pending;
        bool locked=state!=null && state.Paused && state.Code!=20;
        bool invalid=fresh && (r.Code==24 || r.Code==26);
        bool retrying=state!=null && state.Attempts>0 && !locked;
        check.Items.Add(new Finding(locked||invalid?2:!fresh||retrying?1:0,"后台检查",
            locked?"自动认证已暂停":invalid?"请检查配置":!fresh?"缺少新记录":retrying?"等待确认":r.Time.ToString("HH:mm:ss"),
            locked?"请先在校园网认证页手动登录并确认账号状态。":
            invalid?"请打开连接设置，检查网卡和保存的账号。":
            !fresh?"暂无同步的近期结果。请查看后台任务及检查记录。":
            retrying?"近期有未确认的认证尝试，请查看重试状态。":"近期有后台检查记录，关闭窗口后仍按计划运行。"));
        bool active=fresh && r.Passed>0;
        bool online=active && (r.Code==0 || r.Code==1) && r.Portal=="在线" && !locked && !retrying;
        bool confirmed=online && r.Passed==2 && !r.RouteWarning;
        bool synthetic=fresh && (r.A=="DNS 异常" || r.B=="DNS 异常");
        check.Items.Add(new Finding(confirmed?0:active||!fresh?1:2,"网络状态",
            !fresh?"待确认":confirmed?"认证及外网正常":r.Portal=="未登录"?"校园网未登录":
            !online && active?"认证待核实":synthetic?"外网 DNS 异常":r.RouteWarning?"路由需核对":active?"部分站点可用":r.Summary,
            !fresh?"请用立即检测核对有线网卡。":confirmed?"最近一次后台检查中，校园网与两个外网站点均有响应。":
            r.Portal=="未登录"?"请优先核对校园网认证和自动重试状态。":
            synthetic?"外网域名返回非公网地址，请核对 VPN 和代理的 DNS 设置。":
            r.RouteWarning?"系统路由与所选网卡不一致，请检查 VPN 和网卡选择。":r.Guidance));
        // A TCP table snapshot alone cannot tell if a previously established
        // connection still carries traffic, or if inbound remote access works.
        bool tcp=local.UU=="已有连接";
        bool supported=tcp && online && !r.RouteWarning;
        bool stopped=local.UU=="服务停止" || local.UU=="未安装";
        check.Items.Add(new Finding(supported?0:stopped?2:1,"UU 连接",
            supported?"有公网 TCP 连接":tcp?"TCP 可见，远程待核实":local.UU=="未见 TCP"?"未见公网 TCP":local.UU,
            supported?"仅观察到 UU 进程有公网 TCP 连接，仍需从校外试连。":
            stopped?"请在本机检查 UU 远程的安装和服务状态。":
            tcp?"可能是之前的连接，请先确认网络恢复，再用手机试连。":
            local.UU=="未见 TCP"?"代理或其他协议可能影响判断，请用手机移动网络试连。":
            "暂未核实 UU 连接，请检查客户端和无人值守设置。"));
        check.Items.Add(new Finding(start=="自动"?0:start=="已禁用"?2:1,"UU 服务启动",
            start,start=="自动"?"服务设为自动启动，请另行确认已允许无人值守连接。":
                "重启后服务可能不可用，请核对 UU 自身的开机设置。"));
        bool known=power.Sleep.HasValue && power.Hibernate.HasValue;
        bool timed=power.Sleep>0 || power.Hibernate>0;
        check.Items.Add(new Finding(!known||timed?1:0,"电源计划",
            power.Source,"空闲睡眠 "+PowerPlan.Delay(power.Sleep)+"   ·   休眠计时 "+PowerPlan.Delay(power.Hibernate)+
            (timed?"。睡眠后可能无法远程。":known?"。请避免手动休眠。":"。请核对电源选项。")));
        return check;
    }
    internal string Summary {
        get{
            var s=new StringBuilder();
            s.AppendLine("SZU Reconnect  ·  远程自检    "+At.ToString(Journal.Stamp,CultureInfo.InvariantCulture));
            s.AppendLine(Headline);
            foreach(var item in Items)s.AppendLine(item.Title+"    "+item.Status+"    "+item.Advice);
            s.Append("本次只读取本机状态，未从外部连接此电脑。");
            return s.ToString();
        }
    }
}
