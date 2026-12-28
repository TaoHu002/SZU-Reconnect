using System;
using System.Globalization;

// A fresh status and a matching history row belong to one completed tick.
// Never fill current cards from old rows simply because a file is missing.
internal sealed class Overview {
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
            if(r.Code!=22 && r.Code!=23)continue;
            if(r.RecoveryReason.Length==0)continue;
            if(Item.Code==21 && r.Code==22)
                Subtitle=r.Time.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+"  "+r.RecoveryReason+"。到期后将先复查认证状态。";
            if(Item.Code==23 && r.Code==23)Subtitle=r.Guidance;
            break;
        }
    }
    internal static Overview Describe(bool installed,string version,StateFile state,Reading last,DateTime now,DateTime utc){
        var view=new Overview{Level=1,Foot="等待后台检查"};
        if(!installed){
            view.Headline="尚未启用自动重连";
            view.Subtitle="在连接设置中选择有线网卡，保存校园网账号和密码。";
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
            string note=state.RetryNote(utc,Upgrade.Offered(version));
            if(note!="" && !last.Pending)view.Level=Math.Max(view.Level,1);
            view.Foot="最近检查  "+last.Time.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+"     ·     "+
                (note!=""?note:"耗时 "+last.Duration+"     ·     每分钟自动检查");
        }
        return view;
    }
}
