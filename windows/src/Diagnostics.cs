using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// Translate the fixed-format history into user-facing observations. Report
// text is rebuilt from trusted labels, never from a raw log line or response.
internal sealed class Reading {
    internal readonly DateTime Time;
    internal readonly int Code,Level,Milliseconds;
    internal readonly string Portal,A,B,UU,Vpn,Proxy,Route,Action;
    internal readonly bool Pending;
    internal readonly string Stamp;
    internal readonly int Passed;
    internal bool Tested {get{return A!=Health.Skip || B!=Health.Skip;}}
    internal bool Incomplete {get{return A=="探测未完成" || B=="探测未完成";}}
    internal bool BothMeasured {get{return !Incomplete && A!=Health.Skip && B!=Health.Skip && A!="未知" && B!="未知";}}
    internal bool Partial {get{return Passed==1 && BothMeasured;}}
    internal bool RouteWarning {get{return Route=="路径不同" || Route=="其他网卡" || Route=="无路由";}}
    internal bool UuWarning {get{return UU=="服务停止" || UU=="未见 TCP" || UU=="服务切换";}}
    internal bool Warning {get{return Level>0;}}
    internal bool Reconnected {get{return Code==1 && Passed>0;}}
    internal readonly string Hour;
    internal string Duration {get{return Milliseconds<1000?Milliseconds+" ms":
        (Milliseconds/1000.0).ToString("0.0",CultureInfo.InvariantCulture)+" 秒";}}
    internal string Internet {get{return !Tested?"未检测":Passed==2?"两站通过":Passed==1?"一站通过":!BothMeasured?"未完成":"未通过";}}
    internal string UUText {get{return UU=="已有连接"?(Passed>0 && Portal=="在线"?"有 TCP 连接":"TCP 待核实"):UU;}}
    internal bool VpnHint {get{return Vpn=="虚拟网卡开" || Vpn=="发现进程" || Proxy=="发现进程";}}
    internal string ConnectionHint {
        get {
            if(Action.Contains("过滤异常解析"))return "已过滤异常解析";
            if(Action.Contains("认证默认路由异常"))return "认证默认路由异常";
            if(Action.Contains("网卡 DNS 复查"))return "已复查网卡 DNS";
            if(Vpn=="虚拟网卡开")return "检测到虚拟网卡";
            if(Vpn=="发现进程")return "检测到 VPN 进程";
            return Proxy=="发现进程"?"检测到代理进程":"";
        }
    }
    internal string RouteText {get{return Route==Health.Skip?"未检测":Route;}}

    static readonly HashSet<string> Tests=new HashSet<string>(new[]{
        "未测","通过","超时","响应超时","探测未完成","DNS 失败","DNS 超时","DNS 异常","TLS 异常","响应异常","连接失败","网络资源不足","连接被限制","路径不可达","未知"});
    static readonly HashSet<string> PortalStates=new HashSet<string>(Tests.Concat(new[]{
        "在线","无网卡","未登录","待复查","未确认","访问失败"}));
    static readonly HashSet<string> UuStates=new HashSet<string>(new[]{
        "服务停止","未见 TCP","已有连接","服务切换","服务运行","未安装","未知","未测"});
    static readonly HashSet<string> Routes=new HashSet<string>(new[]{
        "所选网卡","其他网卡","无路由","路径不同","未知","未测"});
    static readonly HashSet<string> Software=new HashSet<string>(new[]{
        "未见","发现进程","虚拟网卡开","未知","未测"});
    static readonly HashSet<string> Steps=new HashSet<string>(new[]{
        "预检暂不可用","等待保护预检","保护预检未通过","本次预留已撤销","缺少本会话正常记录","会话已变化","等待保护观察","临时等待已结束","重新观察","等待认证间隔","未确认凭据","保护未开启","保护状态异常","处于保护间隔","预检受限","预检未通过",
        StaleSession.Held,StaleSession.Rearmed,"当前账号与配置不符",StaleSession.Sample,StaleSession.Marker,"额外复核未通过","重登条件不足","保护记录写入失败",
        "注销响应未确认","已尝试注销本机","仍在线","停止重登",
        "有线直连","无线直连","共享路由","等待无线网络自动加入","常规检查","认证在线但外网未通","复查认证","复查恢复","保持连接","下分钟再查",
        "确认掉线","已重新认证","正在重新认证","地址变化","本轮作废","本轮时间不足",
        "过滤异常解析","网卡 DNS 复查","认证默认路由异常","按间隔等待重试","延迟复查","复查未登录","低频重试",
        "账号或密码需核实","需要人工验证","校方限制登录","校方拒绝或响应不兼容","认证服务暂不可用",
        "收到成功响应","未取得有效登录响应","认证第 4 次","认证第 5 次",
        "间隔 5 分钟","间隔 10 分钟","间隔 20 分钟","间隔 40 分钟","间隔 60 分钟","间隔 120 分钟",
        "等待人工验证","五分钟内不重复提交","二次确认未通过","未提交","无法读取保存的配置",
        "认证受限","暂停提交","密码或验证码提示","重试状态损坏","暂停认证","到达执行时限",
        "提交后未能确认认证结果","认证 DNS 复查通过","认证 DNS 复查未通过",
        "有线链路未接通","网卡未就绪","等待网卡稳定","检测到 IPv4 地址冲突","仅获取到链路本地地址",
        "等待分配 IPv4 地址","所选网卡未找到","网卡状态暂不可读","认证第 1 次","认证第 2 次","认证第 3 次"});
    static string Allow(HashSet<string> options,string text){return options.Contains(text)?text:"未知";}
    static string SafeSteps(string value){
        if(value=="常规检查")return value;
        var valid=new List<string>();
        foreach(var step in value.Split('，')){
            if(Steps.Contains(step))valid.Add(step);
            else if(step.StartsWith("检查中断：",StringComparison.Ordinal))
                valid.Add(Tests.Contains(step.Substring(5))?step:"检查中断");
            else if(step.StartsWith("认证请求",StringComparison.Ordinal))
                valid.Add(Tests.Contains(step.Substring(4))?step:"认证请求异常");
            else if(step.StartsWith("手动检测",StringComparison.Ordinal))valid.Add("仅检测，不提交凭据");
            else if(step.StartsWith("首次 ",StringComparison.Ordinal)){
                var pair=step.Substring(3).Split('/');
                if(pair.Length==2 && Tests.Contains(pair[0]) && Tests.Contains(pair[1]))valid.Add("首次 "+pair[0]+"/"+pair[1]);
            }
            if(valid.Count>=16)break;
        }
        return valid.Count==0?"未记录处理步骤":string.Join("，",valid);
    }
    // Rows have been validated by Journal.Read or originate in this process.
    internal Reading(string[] fields){
        Stamp=fields[0];Hour=Stamp.Substring(0,13);Time=DateTime.ParseExact(Stamp,Journal.Stamp,CultureInfo.InvariantCulture);
        Code=int.Parse(fields[1],CultureInfo.InvariantCulture);
        Pending=Code==19 || Code==20 || Code==Journal.Reservation;
        Portal=Allow(PortalStates,fields[3]);
        A=Allow(Tests,fields[4]);B=Allow(Tests,fields[5]);
        UU=Allow(UuStates,fields[6]);
        Vpn=Allow(Software,fields[7]);Proxy=Allow(Software,fields[8]);
        Route=Allow(Routes,fields[9]);Action=SafeSteps(fields[10]);
        Milliseconds=int.Parse(fields[11].Substring(0,fields[11].Length-3),CultureInfo.InvariantCulture);
        Passed=(A==Health.Good?1:0)+(B==Health.Good?1:0);
        Level=Journal.Severity(fields);
        if((Code==0||Code==1) && Portal!="在线")Level=Math.Max(Level,1);
    }
    internal static Reading Local(Health h,int code,long elapsed){
        return new Reading(Journal.Line(h,code,Journal.Now(),Math.Min(int.MaxValue,Math.Max(0,elapsed))).Split('\t'));
    }
    internal string Summary {
        get {
            if(Code==45)return "认证待确认";
            if(Code==10){
                if(Action.Contains("冲突"))return "地址冲突";
                if(Action.Contains("链路未接通"))return "链路未通";
                if(Action.Contains("网卡未找到"))return "网卡缺失";
                if(Action.Contains("链路本地地址")||Action.Contains("等待分配"))return "等待地址";
            }
            if(Code!=0 && Code!=1)return Health.Result(Code);
            if(!Tested || Passed==0)return "外网待确认";
            if(Portal!="在线")return "认证待确认";
            if(UuWarning)return UU=="服务停止"?"UU 服务停止":"UU 待确认";
            if(Partial)return "单站异常";
            if(Passed!=2)return "部分未测";
            if(RouteWarning)return "路由待确认";
            return Health.Result(Code);
        }
    }
    internal string RecoveryReason {
        get {
            if(Code!=22 && Code!=23 && !Action.Contains("预检未通过"))return "";
            foreach(string entry in Action.Split('，')){
                if(entry=="等待人工验证")return "";
                if(entry=="预检未通过")return "认证预检未通过，未提交密码";
                if(entry.StartsWith("认证请求",StringComparison.Ordinal))return entry;
                if(entry=="复查未登录" || entry=="提交后未能确认认证结果")return "登录后仍未确认在线";
                if(entry=="账号或密码需核实" || entry=="需要人工验证" || entry=="校方限制登录" ||
                   entry=="校方拒绝或响应不兼容" || entry=="认证服务暂不可用")return entry;
            }
            return "";
        }
    }
    internal string Headline {
        get {
            if(Code==45)return "外网可用，认证待确认";
            if(Code==0 || Code==1){
                if(Passed==0)return "外网状态待确认";
                if(Portal!="在线")return "外网可用，认证待确认";
                if(UuWarning)return "网络可用，请检查 UU";
                if(Partial)return "网络可用，单站异常";
                if(RouteWarning)return "网络可用，路由有变化";
                if(Passed!=2)return "网络可用，部分未检测";
                return Code==1?"校园网已重连":"校园网已连接";
            }
            if(Action.Contains("预检暂不可用"))return "登录准备未通过，本轮未提交密码。下一分钟复查校园网。";
            if((Code==13||Code==14) && Action.Contains("预检未通过"))return "认证预检未通过";
            if(Code==21 && Action.Contains("按间隔"))return "正在等待自动重试";
            if(Code==22 && Action.Contains("间隔 "))return "本次未连上，稍后重试";
            if(Code==23 || Code==48)return "自动认证已暂停";
            if(Incomplete)return "外网探测未完成";
            if(Code==43)return "认证在线，外网验证异常";
            if(Code==40 || Code==41 || Code==42)return "认证在线，外网未通";
            return Summary;
        }
    }
    internal string Guidance {
        get {
            if(Code>=15&&Code<=17)return Campus.Explain(Code);
            if(Action.Contains("共享路由")&&Code>=40&&Code<=44)return "请检查路由器上行和校园网出口。共享模式不会注销其他设备的连接。";
            if(Code==10){
                if(Action.Contains("冲突"))return "网卡检测到重复地址，请核对地址分配或联系网管。";
                if(Action.Contains("链路未接通"))return "检查网线、转接器和网口指示灯，链路恢复后会继续检查。";
                if(Action.Contains("链路本地地址"))return "网卡还没取得可用地址，请检查 DHCP 和网线连接。";
                if(Action.Contains("网卡未找到"))return "原网卡没有出现。若已换网卡，请在连接设置中重新选择。";
            }
            if(Code!=0 && Code!=1 && Code!=23){
                if(Portal=="网络资源不足" || A=="网络资源不足" || B=="网络资源不足" || Action.Contains("网络资源不足"))
                    return "本机网络资源暂时不足，请检查连接占用量，后台稍后复查。";
                if(Portal=="连接被限制" || Action.Contains("连接被限制"))
                    return "网络连接受限，请核对 VPN 和设备网络策略。后台会继续检查。";
                if((Code==13 || Code==45 || Code==46) && Action.Contains("认证默认路由异常"))
                    return "认证服务的默认路由异常，请检查 VPN 是否允许访问校园网。";
            }
            if(Action.Contains("预检暂不可用"))return "登录准备未通过，本轮未提交密码。下一分钟复查校园网。";
            if((Code==13||Code==14) && Action.Contains("预检未通过"))
                return "暂未通过认证预检，本轮未提交密码。后台会在等待期结束后复核。";
            if(Code==21)return "继续检测校园网，到期后再确认是否需要登录。";
            if(Code==22){
                if(Action.Contains("认证请求超时"))return "登录请求超时。后台会先核实是否已在线，避免重复提交。";
                if(Action.Contains("校方") || Action.Contains("认证服务暂不可用"))return "认证服务暂时不可用，后台会继续检查。";
                return "暂未确认登录成功，请在概览查看重试状态。";
            }
            if(Code==23){
                if(Action.Contains("校方限制登录"))return "校方限制了登录。请勿重复尝试，按认证页面提示处理。";
                if(Action.Contains("账号或密码"))return "请在认证页核实账号状态，密码变更后请更新设置。";
                if(Action.Contains("需要人工验证"))return "请在校园网认证页完成人工验证，后台会继续检查。";
                if(Action.Contains("校方拒绝"))return "收到未识别的认证答复，已暂停提交。请在认证页核实。";
                return "请在校园网认证页手动确认。检测到在线后会恢复自动重连。";
            }
            if(Incomplete && Passed==0)return "探测未在时限内完成，无法确认外网状态，本轮不会据此注销。";
            if(Code==43 && (A=="响应超时"||B=="响应超时"))
                return "TCP 连接已建立，但 HTTPS 响应超时。请检查 VPN 和代理，本轮不会据此注销。";
            if(Code==41 && (A=="DNS 异常" || B=="DNS 异常"))
                return "外网域名返回非公网地址，请检查 VPN 或代理的 DNS 设置。";
            if((Code==46 || Code==13 || Code==45) && Action.Contains("过滤异常解析"))
                return "校园网域名解析到保留地址，已跳过。请核对 VPN 的 DNS 设置。";
            if(Code==45)return "外网可用。校园网认证查询未得到确认，稍后会再检查。";
            if(Action.Contains("本次预留已撤销"))return "未发出注销请求，已撤销预留。后台会重新核对网卡、会话与外网状态。";
            if(Action.Contains("等待保护预检")||Action.Contains("保护预检未通过"))return "暂缓保护预检。明确掉线后的普通登录独立计时。";
            if(Code==40){
                if(Action.Contains("缺少本会话正常记录"))return "等待当前网卡和校园网会话的两个外网站点均通过。明确掉线时仍会尝试登录。";
                if(Action.Contains("保护记录写入失败")||Action.Contains("保护状态异常"))
                    return "保护记录不可用，本轮未自动注销。请检查后台文件和权限。";
                if(Action.Contains("未确认凭据"))return "保存的凭据尚未验证，本轮保留在线会话。";
                if(Action.Contains("保护未开启"))return "保护性重登已关闭。确认掉线后仍可按常规流程登录。";
                if(Action.Contains(StaleSession.Held))return "本次故障已预留过重登，不再自动注销。认证和双站连续正常 3 分钟后重新启用。";
                if(Action.Contains("处于保护间隔"))return "旧版记录，当时处于 24 小时保护间隔。";
                if(Action.Contains("等待认证间隔"))return "上次认证仍在等待复查，本次保留在线会话。";
                if(Action.Contains("等待人工验证")||Action.Contains("预检受限"))return "本轮未自动注销。请在校园网认证页核实账号及验证要求。";
                if(Action.Contains("预检未通过")||Action.Contains("重登条件不足"))
                    return "网卡、会话或认证预检未通过，本次保留在线会话。";
                if(Action.Contains("额外复核未通过"))return "线路或流量复核未通过，本次保留会话。请检查 VPN 和代理。";
                if(Action.Contains(StaleSession.Marker))return "已预留本机重登机会。请查看后续记录确认是否成功。";
                if(Action.Contains("临时等待已结束"))return "上次认证等待期已结束。继续观察外网状态，暂不注销本机。";
                if(Action.Contains(StaleSession.Sample))return "已记录双站超时。新版持续观察至少 3 分钟，再核实线路、凭据及保护条件。";
            }
            if((Code==40 || Code==42 || Code==43) && VpnHint)
                return "校园认证仍在线，请核对 VPN、代理或校园网出口，暂不重复登录。";
            if(Code==25)return "检查期间网卡发生变化，旧结果已丢弃，下轮将重新检测。";
            if(Code==48)return "重试记录不完整，已暂停提交。请手动登录，或重新保存配置。";
            if(Code==0 || Code==1){
                if(Passed==0)return "本次记录没有可用的外网结果，请点击立即检测复查。";
                if(Portal!="在线")return "本次外网可用，校园网认证状态仍需确认。";
                if(UU=="服务停止")return "UU 服务已停止。请在本机检查远程控制和开机启动设置。";
                if(UuWarning)return "尚未观察到稳定的 UU 连接，请核实远程软件是否在线。";
                if(Partial)return (A==Health.Good?"Apple":"华为")+" 检测未通过，另一站可访问，无需重新登录。";
                if(Passed!=2)return "只有一项外网检测有结果，可稍后复查。";
                if(RouteWarning)return "系统路由与所选网卡不一致，请核对 VPN 和网卡优先级。";
                return Code==1?"已重新登录校园网，外网检测通过。":"校园认证和两项外网检测均通过。";
            }
            return Campus.Explain(Code);
        }
    }
    internal bool Matches(string query){
        if(query.Length==0)return true;
        if(query[0]=='#')return query=="#"+Code.ToString(CultureInfo.InvariantCulture);
        return Stamp.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
            Summary.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
            Portal.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
            A.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
            B.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
            UUText.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
            Vpn.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
            Proxy.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
            ConnectionHint.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
            ((Vpn=="虚拟网卡开" || Vpn=="发现进程") && query.Equals("VPN",StringComparison.OrdinalIgnoreCase)) ||
            (Proxy=="发现进程" && query=="代理") ||
            RouteText.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
            Action.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
    }
    internal string Brief {
        get {
            return Stamp+"   "+Summary+"  ("+Code+")   "+Duration+
                "\r\n校园认证  "+Portal+"    华为  "+A+"    Apple  "+B+"    UU  "+UUText+
                "\r\n系统路由  "+RouteText+"    VPN  "+Vpn+"    代理进程  "+Proxy+
                "\r\n"+Action+"\r\n"+Guidance;
        }
    }
}
