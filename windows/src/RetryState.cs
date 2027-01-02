using System;
using System.Globalization;
using System.Text.RegularExpressions;

// The 4-column status file stores the ordinary login retry schedule.
// Legacy value 3 means manual intervention, even on a subsequent DNS/adapter
// error. Never reinterpret it as a retry timer during an in-place upgrade.
// 4..7 are new backoff stages, not a count of credential errors.
internal sealed class RetryState {
    internal const int Manual=3,LastStage=7;
    static readonly int[] Minutes={0,5,10,0,20,40,60,120};
    internal int Attempts;
    internal long Last;
    internal static int Interval(int stage){return Minutes[stage];}
    internal static int Ordinal(int stage){return stage>Manual?stage-1:stage;}
    internal static string AttemptName(int stage){
        return stage==LastStage?"低频重试":"认证第 "+Ordinal(stage)+" 次";
    }
    internal void Reserve(long now){
        if(Gate(now)!=0 || now<=0 || now>DateTime.MaxValue.Ticks)throw new InvalidOperationException();
        Attempts=Attempts==2?4:Math.Min(LastStage,Attempts+1);
        Last=now;
    }
    internal void Pause(long now){Attempts=Manual;Last=now;}
    internal static bool Known(int code){
        return code==0 || code==1 || (code>=10 && code<=17) ||
            (code>=19 && code<=26) || (code>=40 && code<=49);
    }
    internal bool Load(string line){
        string[] p=(line??"").Split('|');int stage,code;long time;DateTime stamp;
        if(p.Length!=4 || p[1].Length>2 || p[2].Length!=1 || p[3].Length>19 ||
            !DateTime.TryParseExact(p[0],Journal.Stamp,CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp) ||
            !int.TryParse(p[1],NumberStyles.None,CultureInfo.InvariantCulture,out code) ||
            !Known(code) || p[1]!=code.ToString(CultureInfo.InvariantCulture) ||
            !int.TryParse(p[2],NumberStyles.None,CultureInfo.InvariantCulture,out stage) ||
            stage<0 || stage>LastStage ||
            !long.TryParse(p[3],NumberStyles.None,CultureInfo.InvariantCulture,out time) ||
            p[3]!=time.ToString(CultureInfo.InvariantCulture) || time<0 || time>DateTime.MaxValue.Ticks ||
            ((stage!=0)!=(time!=0)) || ((code==23 || code==48) && stage!=Manual) ||
            ((code==20 || code==21 || code==22) && stage==0) ||
            ((code==0 || code==1) && stage>Manual)){
            Pause(DateTime.UtcNow.Ticks);return false;
        }
        Attempts=stage;Last=time;return true;
    }
    internal static bool RequiresAttention(string reason){
        return LoginResult.ProtectedReason(reason)!=null;
    }
    // A backward wall-clock adjustment must not suppress the worker
    // indefinitely. Wait a full interval after the adjustment, once.
    internal bool Reanchor(long now){
        if(Attempts==0 || Attempts==Manual || now<=0 || Last<=now)return false;
        Last=now;return true;
    }
    internal int Gate(long now){
        if(Attempts==Manual)return 23;
        if(Attempts>0 && now-Last<TimeSpan.FromMinutes(Interval(Attempts)).Ticks)return 21;
        return 0;
    }
    internal void Verified(int status){if(status==0)Clear();}
    internal void Clear(){Attempts=0;Last=0;}
}

// Interpret the response in memory. Return only fixed public labels.
// A positive reply is provisional until the portal confirms this NIC's IP.
internal enum LoginReply {
    Accepted, Temporary, Unknown, Account, Verification, Limited, Denied
}
internal static class LoginResult {
    static bool Has(string input,string pattern){
        return Regex.IsMatch(input??"",pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }
    internal static LoginReply? ProtectedReason(string text){
        if(Has(text,"验证码|人机验证|二次验证|扫码|动态口令|captcha|two.factor|verification.code|\\botp\\b"))
            return LoginReply.Verification;
        if(Has(text,"频繁|过于频密|次数过多|上限|登录受限|多次失败|次数超限|并发|(?<![0-9])429(?![0-9])|终端数|超出限制|too.many|rate.limit|throttl|concurrent|exceed"))
            return LoginReply.Limited;
        if(Has(text,"密码|口令|用户(?:名)?不(?:存在|正确)|欠费|余额不足|冻结|锁定|被锁|停用|禁用|停机|已过期|password|credential|invalid.user|unknown.user|user.not.found|account.error|disabled|locked|frozen|insufficient.balance|E2531|E2553|账号错误|帐号错误|账户错误"))
            return LoginReply.Account;
        return null;
    }
    internal static LoginReply Classify(string error,string result,string details){
        string text=error+" "+result+" "+details;
        var denied=ProtectedReason(text);
        if(denied.HasValue)return denied.Value;
        if(Has(text,"auth.failed|login.failed"))return LoginReply.Account;
        if(Has(text,"timeout|timed.out|unavailable|temporar|busy|network.error|服务繁忙|系统繁忙|服务器忙|暂时不可用|超时"))
            return LoginReply.Temporary;
        if(Has(text,"认证失败|login_error"))return LoginReply.Account;
        if(Has(text,"try.again.later|稍后再试"))return LoginReply.Temporary;
        if(Has(result,"^(fail|failed|error|denied)$"))return LoginReply.Denied;
        if(Has(error,"^(ok|success|ip_already_online_error)$") ||
           (string.IsNullOrWhiteSpace(error) && Has(result,"^(ok|success|login_ok)$")))
            return LoginReply.Accepted;
        // Do not automatically repeat an unrecognized explicit refusal.
        return string.IsNullOrWhiteSpace(text)?LoginReply.Unknown:LoginReply.Denied;
    }
    internal static bool ConfirmedLogin(string error,string res){
        return Has(error,"^(ok|success)$") && (string.IsNullOrEmpty(res) || Has(res,"^(ok|success|login_ok)$")) ||
               string.IsNullOrEmpty(error) && Has(res,"^(ok|success|login_ok)$");
    }
    internal static LoginReply Http(int status){
        if(status==429)return LoginReply.Limited;
        if(status==408 || status>=500)return LoginReply.Temporary;
        return LoginReply.Denied;
    }
    internal static bool Stops(LoginReply reply){
        return reply==LoginReply.Account || reply==LoginReply.Verification ||
            reply==LoginReply.Limited || reply==LoginReply.Denied;
    }
    internal static string Label(LoginReply reply){
        switch(reply){
            case LoginReply.Account:return "账号或密码需核实";
            case LoginReply.Verification:return "需要人工验证";
            case LoginReply.Limited:return "校方限制登录";
            case LoginReply.Denied:return "校方拒绝或响应不兼容";
            case LoginReply.Temporary:return "认证服务暂不可用";
            case LoginReply.Accepted:return "收到成功响应";
            default:return "未取得有效登录响应";
        }
    }
}
