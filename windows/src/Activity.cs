using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

// Calendar-hour buckets keep missing intervals visible. Empty buckets before
// the first stored sample are unknown, not proof of an outage.
internal sealed class ActivityHour {
    internal readonly DateTime Start;
    internal int Count,Warnings,Reconnections,Level;
    internal bool Gap;
    internal string Key {get{return Start.ToString("yyyy-MM-dd HH",CultureInfo.InvariantCulture);}}
    internal ActivityHour(DateTime date){Start=date;}
    internal void Include(Reading item){
        Count++;
        if(item.Warning)Warnings++;
        if(item.Reconnected)Reconnections++;
        Level=Math.Max(Level,item.Level);
    }
    internal string Hint {
        get{
            string range=Start.ToString("MM-dd HH",CultureInfo.InvariantCulture)+":00 – "+Start.ToString("HH",CultureInfo.InvariantCulture)+":59";
            return range+"    "+(Count==0?"暂无完整检查":Count+" 次检查，"+Warnings+" 次需关注")+
                (Gap?"\n存在超过 3 分钟的记录间隔":"")+(Count>0?"\n点击查看本小时记录":"");
        }
    }
}

internal sealed class JournalGap {
    internal readonly DateTime From,Until;
    internal readonly bool Backward;
    internal JournalGap(DateTime older,DateTime newer){
        From=older;Until=newer;Backward=older>newer;
    }
    internal string Description {
        get{
            string fmt="MM-dd HH:mm:ss";
            return From.ToString(fmt,CultureInfo.InvariantCulture)+" → "+Until.ToString(fmt,CultureInfo.InvariantCulture)+
                (Backward?"    时间倒退":"    间隔 "+(Until-From).TotalMinutes.ToString("0.#",CultureInfo.InvariantCulture)+" 分钟");
        }
    }
    internal bool Overlaps(DateTime begin,DateTime end){
        return Backward?(Until<end && From>=begin):(From<end && Until>begin);
    }
}

internal sealed class Activity {
    internal readonly ActivityHour[] Hours=new ActivityHour[24];
    internal readonly List<Reading> Recent=new List<Reading>();
    internal readonly List<JournalGap> Gaps=new List<JournalGap>();
    internal int Count,Attention,Reconnections,GapCount;
    internal readonly DateTime Now,FirstHour;
    internal static DateTime Floor(DateTime t){return t.Date.AddHours(t.Hour);}
    // Input is in persisted order, newest first, even across a clock change.
    internal Activity(IEnumerable<Reading> rows,DateTime now){
        Now=now;FirstHour=Floor(now).AddHours(1-Hours.Length);
        for(int i=0;i<Hours.Length;i++)Hours[i]=new ActivityHour(FirstHour.AddHours(i));
        DateTime previous=now;
        foreach(var r in rows){
            if(r.Pending)continue;
            TimeSpan separation=previous-r.Time;
            if(separation.TotalMinutes>3 || separation.TotalMinutes < -1){
                var gap=new JournalGap(r.Time,previous);
                Gaps.Add(gap);
                if(gap.Overlaps(FirstHour,now)){
                    GapCount++;
                    foreach(var hour in Hours)if(gap.Overlaps(hour.Start,hour.Start.AddHours(1)))hour.Gap=true;
                }
            }
            previous=r.Time;
            if(r.Time>now.AddMinutes(1))continue;
            if(Recent.Count<60)Recent.Add(r);
            if(r.Time<FirstHour || r.Time>=FirstHour.AddDays(1))continue;
            var bucket=Hours[(int)(r.Time-FirstHour).TotalHours];
            bucket.Include(r);Count++;
            if(r.Warning)Attention++;
            if(r.Reconnected)Reconnections++;
        }
        Recent.Reverse();
    }

    internal string Report(IList<Reading> data,string hour){
        // Always summarize both healthy and unhealthy observations for the
        // chosen time span. Applying an alert-only filter would bias the counts.
        var start=FirstHour;var end=Now;
        bool selected=!string.IsNullOrEmpty(hour) && DateTime.TryParseExact(hour,"yyyy-MM-dd HH",
            CultureInfo.InvariantCulture,DateTimeStyles.None,out start);
        if(selected){
            // An old log may contain a future timestamp after a clock correction.
            // Keep the selected hour visible but label its recorded clock value.
            end=start==Floor(DateTime.MaxValue)?DateTime.MaxValue:start.AddHours(1).AddTicks(-1);
            if(start<=Now && end>Now)end=Now;
        }else start=FirstHour;
        var rows=data.Where(x=>!x.Pending && x.Time>=start && x.Time<=end).ToList();
        var recent=rows.Where(x=>x.Warning || x.Reconnected).Take(20).ToArray();
        var holes=Gaps.Where(g=>g.Overlaps(start,end)).ToArray();
        int tested=rows.Count(x=>x.Tested),passed=rows.Count(x=>x.Passed>0);
        var s=new StringBuilder();
        s.AppendLine("SZU Reconnect  "+Campus.Version+"  ·  本地诊断摘要");
        s.AppendLine("记录时间  "+start.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture)+" – "+
            end.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture));
        if(start>Now)s.AppendLine("所选时段晚于本机当前时间，请检查系统时钟及历史校时情况。");
        s.AppendLine("时间范围内包含全部检查结果，已排除等待和提交中的记录。");
        s.AppendLine();
        s.AppendLine("完整检查  "+rows.Count+" 次    需关注  "+rows.Count(x=>x.Warning)+" 次    重连成功  "+rows.Count(x=>x.Reconnected)+" 次");
        s.AppendLine(tested==0?"没有可用的外网检测结果。":
            "外网至少一站通过  "+passed+" / "+tested+" 次    双站通过  "+rows.Count(x=>x.Passed==2)+" 次");
        s.AppendLine("单站异常  "+rows.Count(x=>x.Partial)+" 次    认证待确认且外网通  "+rows.Count(x=>x.Code==45)+" 次");
        s.AppendLine("UU 提示  "+rows.Count(x=>x.UuWarning)+" 次    路由提示  "+rows.Count(x=>x.RouteWarning)+" 次");
        int retries=rows.Count(x=>x.Code==22);
        int protectedRows=rows.Count(x=>x.Code==23);
        int dns=rows.Count(x=>x.Action.Contains("网卡 DNS 复查"));
        s.AppendLine("未确认重连  "+retries+" 次    暂停记录  "+protectedRows+" 条    网卡 DNS 复查  "+dns+" 次");
        s.AppendLine("检测到 VPN 或代理迹象  "+rows.Count(x=>x.VpnHint)+" 条。进程或网卡状态无法证明断网原因。");
        s.AppendLine("统计按已记录的检查次数计算，不能推算实际在线时长。");
        s.AppendLine("观察到 UU 的 TCP 连接仅代表本机状态，未验证远端能否控制。");
        if(holes.Length>0){
            s.AppendLine();s.AppendLine("记录间隔或时钟变化  "+holes.Length+" 处（最多显示 10 处）");
            foreach(var g in holes.Take(10))s.AppendLine(g.Description);
            s.AppendLine("休眠、关机、任务停用或校时都可能影响记录，不能据此判定断网。");
        }
        if(rows.Count>0){
            s.AppendLine();s.AppendLine("最近一次检查");s.AppendLine(rows[0].Brief);
        }else{s.AppendLine();s.AppendLine("所选范围内暂无完整检查记录。");}
        // Preserve the cause even when the latest 20 rows are identical waits.
        var attempts=rows.Where(x=>x.Code==22 || x.Code==1 || (x.Code==23 && !x.Action.Contains("等待人工验证"))).Take(12).ToList();
        if(attempts.Count>0){
            s.AppendLine();s.AppendLine("近期认证结果（最多 12 条）");
            foreach(var x in attempts)s.AppendLine(x.Stamp+"    "+x.Summary+"    "+x.Action);
        }
        var newest=rows.FirstOrDefault();
        var more=recent.Where(x=>x!=newest).ToList();
        if(more.Count>0){
            s.AppendLine();s.AppendLine("近期需关注及重连记录（最多 20 条）");
            foreach(var r in more){s.AppendLine();s.AppendLine(r.Brief);}
        }
        return s.ToString();
    }
}
