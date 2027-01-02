using System;
using System.Globalization;

// A fresh status and a matching history row belong to one completed tick.
// Never fill current cards from old rows simply because a file is missing.
internal sealed class Overview {
    internal static bool FixedInterval(string version){
        Version number;
        return Version.TryParse(version,out number) && number<new Version(1,4);
    }
    internal string Headline,Subtitle,Foot;
    internal int Level;
    internal Reading Item;
    // Carry the latest relevant result into the waiting screen without
    // attributing another outage's reason to the current login attempt.
    internal void ShowCause(StateFile state,System.Collections.Generic.IEnumerable<Reading> rows){
        if(Item==null || state==null || (Item.Code!=21 && Item.Code!=23) || state.Last==0)return;
        foreach(var r in rows){
            if(r.Time>Item.Time || r.Code==0 || r.Code==1 || r.Code==19 || r.Code==20)break;
            if(r.Time.ToUniversalTime().Ticks<state.Last-TimeSpan.TicksPerSecond*2)break;
            if(r.Code!=22 && r.Code!=23 && !r.Action.Contains("预检未通过"))continue;
            if(r.RecoveryReason.Length==0)continue;
            if(Item.Code==21 && (r.Code==22||r.Action.Contains("预检未通过")))
                Subtitle=r.Time.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+"  "+r.RecoveryReason+"。到期后将先复查认证状态。";
            if(Item.Code==23 && r.Code==23)Subtitle=r.Guidance;
            break;
        }
    }
    internal static Overview Describe(bool installed,string version,StateFile state,Reading last,DateTime now,DateTime utc){
        var view=new Overview{Level=1,Foot="等待后台检查"};
        if(!installed){
            view.Headline="尚未启用自动重连";
            view.Subtitle="在连接设置中选择网络接口，保存校园网账号和密码。";
            view.Foot="可以先用立即检测查看当前网络";
        }else if(version=="1.1.0.0"){
            view.Headline="后台版本待更新";
            view.Subtitle="这个后台版本没有检查记录。升级后可保留原有配置。";
            view.Foot="后台 v1.1.0";
        }else if(state==null){
            view.Headline="未能读取后台状态";
            view.Subtitle="稍后会自动刷新。若持续出现，请检查计划任务与安装文件。";
        }else if(state.Ahead(now)){
            view.Headline="系统时间需要核对";
            view.Subtitle="上次记录的时间晚于当前时间，暂不使用这次检测结果。";
            view.Foot="记录时间  "+state.At.ToString(Journal.Stamp,CultureInfo.InvariantCulture);
        }else if(state.Stale(now)){
            view.Headline="检查记录已过期";
            view.Subtitle="已超过 3 分钟没有更新，请检查电脑是否休眠或计划任务是否启用。";
            view.Foot="上次检查  "+state.At.ToString(Journal.Stamp,CultureInfo.InvariantCulture);
        }else if(state.Code==19){
            view.Headline="等待首次检查";
            view.Subtitle="配置已保存。后台即将检查所选网卡，窗口可以关闭。";
        }else if(last==null || state.Code!=last.Code || state.At!=last.Time){
            view.Headline="状态与历史尚未同步";
            view.Subtitle="暂不显示旧结果。若持续出现，请检查记录文件是否被占用。";
            view.Foot="状态更新  "+state.At.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+"    ·    "+Health.Result(state.Code);
        }else{
            view.Item=last;
            view.Level=last.Pending?1:last.Level;
            view.Headline=last.Headline;
            view.Subtitle=last.Guidance;
            string note=state.RetryNote(utc,FixedInterval(version));
            if(note!="" && !last.Pending)view.Level=Math.Max(view.Level,1);
            view.Foot="最近检查  "+last.Time.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+"     ·     "+
                (note!=""?note:"耗时 "+last.Duration+"     ·     每分钟自动检查");
        }
        return view;
    }
}

// Use the installed worker version when showing an older installation.
internal sealed class GuardInfo {
    internal readonly bool Available,Enabled,Verified,Cooling,ByIncident;
    internal readonly string Badge,Credential,Limit,Advice;
    readonly bool structured,baseline;
    readonly DateTime preflight;
    readonly int seconds=-1;
    internal GuardInfo(bool installed,string version,GuardState state,DateTime now){
        Version number;
        bool modern=Version.TryParse(version,out number) && number>=new Version(1,5);
        structured=modern && number>=new Version(1,6,1);
        if(structured && state.Available){
            long utc=now.ToUniversalTime().Ticks;
            baseline=state.Recent(utc);
            seconds=state.ObservationSeconds(utc);
            if(state.NextPreflight>now)preflight=state.NextPreflight;
        }
        Available=installed && modern && state.Available;
        Enabled=Available && state.Enabled;
        Verified=Available && state.Verified;
        ByIncident=modern && number>=new Version(1,5,1);
        Cooling=Enabled && Verified && (ByIncident?state.Reserved!=0:state.LegacyNextAllowed>now);
        Badge=!installed?"未安装":!modern?"旧版后台":!Available?"状态未知":!Enabled?"已关闭":
            !Verified?"待验证":Cooling?(ByIncident?"等待恢复":"冷却中"):
            preflight!=DateTime.MinValue?"等待预检":seconds>=0?"观察中":"已开启";
        Credential=!Available?"未确认":!Verified?"尚未验证":
            state.LastVerified==DateTime.MinValue?"已验证":state.LastVerified.ToString("MM-dd HH:mm",CultureInfo.InvariantCulture);
        Limit=Cooling && !ByIncident?state.LegacyNextAllowed.ToString("MM-dd HH:mm:ss",CultureInfo.InvariantCulture):"";
        Advice=!installed?"保存配置后生效":!modern?"请先核对后台版本":!Available?"请核对保护记录":
            !Enabled?"仅处理已确认掉线":!Verified?"等待后台登录成功":
            structured && !Cooling && preflight!=DateTime.MinValue?"预检 "+preflight.ToString("HH:mm:ss",CultureInfo.InvariantCulture):
            structured && !Cooling && seconds>=0?"已观察 "+seconds+" / 180 秒":
            ByIncident?(Cooling?"需连续正常 3 分钟":"每次故障最多一次"):
            Cooling?"冷却至 "+Limit:"24 小时内最多一次";
    }
    internal string Summary {get{return "保护性重登  "+Badge+"    凭据验证  "+Credential+"    "+Advice;}}
    internal void Explain(Overview view){
        var r=view.Item;
        if(r==null)return;
        if(structured && r.Code==13 && r.Action.Contains("保护预检未通过") && preflight!=DateTime.MinValue){
            view.Subtitle="保护预检未通过，"+preflight.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+" 后再评估。明确掉线仍可登录。";
            return;
        }
        if(r.Code!=40 || (!structured&&!r.Action.Contains(StaleSession.Sample)))return;
        if(!Available || r.Action.Contains("保护记录写入失败") || r.Action.Contains("保护状态异常") ||
            r.Action.Contains("预检受限") || r.Action.Contains("等待人工验证") || r.Action.Contains("等待认证间隔"))return;
        if(!Enabled)view.Subtitle="保护性重登已关闭。仍会检查外网，确认掉线后会尝试登录。";
        else if(Cooling && ByIncident)view.Subtitle="本次故障不再自动注销。连续正常 3 分钟后，可处理下次故障。";
        else if(Cooling)view.Subtitle="自动注销冷却至 "+Limit+"。确认掉线后的常规登录不受此限制。";
        else if(!Verified)view.Subtitle="保存的凭据尚未验证，保留当前会话。等待后台成功登录后再评估。";
        else if(!structured)return;
        else if(r.Action.Contains("本次预留已撤销"))view.Subtitle="未发出注销请求，已撤销本轮预留。下一轮重新核对网卡和认证。";
        else if(preflight!=DateTime.MinValue)view.Subtitle="预检暂时失败，"+preflight.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+" 后再评估重登。明确掉线仍可登录。";
        else if(r.Route!="所选网卡" || r.Action.Contains("认证默认路由异常") || r.Action.Contains("过滤异常解析"))
            view.Subtitle="无法确认检测路径经过所选网卡，已跳过注销。请核对 VPN 分流和 DNS。";
        else if(r.Action.Contains("额外复核未通过"))view.Subtitle="网卡仍有流量或其他站点有响应。本轮保留连接，下分钟复查。";
        else if(r.Action.Contains("重登条件不足"))view.Subtitle="会话、网络路径或剩余时间未通过复核。已保留连接，下分钟再查。";
        else if(!baseline)view.Subtitle="等待本次连接的两个站点都通过后再启用保护。明确掉线仍可登录。";
        else if(seconds>=0)view.Subtitle="双站超时已观察 "+seconds+" 秒，至少需 180 秒。下一轮复查认证和外网路径。";
    }
}
