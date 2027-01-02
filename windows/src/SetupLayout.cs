using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed partial class Setup {
    sealed class ModeCard:Button {
        readonly int index;
        bool over;
        static readonly string[] names={"有线直连","Wi-Fi 直连","共享路由器"};
        static readonly string[] lines={"网线直接接入校园网","仅在已绑定的无线网络认证","网线或 Wi-Fi 接入 · 不主动注销"};
        static readonly string[] icons={"ethernet","wifi","route"};
        internal ModeCard(int i){
            index=i;Text=names[i];AccessibleName=Text;AccessibleDescription=lines[i];
            SetStyle(ControlStyles.SupportsTransparentBackColor|ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);
            BackColor=Color.Transparent;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
            Cursor=Cursors.Hand;TabStop=true;
        }
        protected override void OnMouseEnter(EventArgs e){over=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){over=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e){
            var f=Parent as Setup;if(f==null||f.closing)return;
            var g=e.Graphics;bool active=f.mode==index;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var aqua=Color.FromArgb(146,246,222);
            var accent=Color.FromArgb(24,75,166);
            var fg=active?accent:Color.White;
            Ui.Box(g,Ui.Rect(1,1,340,68),15,active?Color.FromArgb(251,253,255):
                over?Color.FromArgb(233,31,62,127):Color.FromArgb(211,18,41,91),
                Focused?aqua:Color.FromArgb(99,205,232,255),Focused?2:1);
            Ui.Fill(g,Ui.Rect(15,15,40,40),12,active?Color.FromArgb(226,238,255):Color.FromArgb(35,Color.White));
            Ui.Symbol(g,icons[index],Ui.Px(24),Ui.Px(24),Ui.Px(22),active?accent:aqua);
            Ui.DrawText(g,Text,f.buttonFont,Ui.Rect(69,9,215,26),fg);
            Ui.DrawText(g,lines[index],f.small,Ui.Rect(69,34,231,24),active?Color.FromArgb(67,86,118):Color.FromArgb(220,232,255));
            if(active){
                Ui.Fill(g,Ui.Rect(303,25,20,20),10,accent);
                Ui.Symbol(g,"check",Ui.Px(306),Ui.Px(28),Ui.Px(14),Color.White);
            }else using(var pen=new Pen(Color.FromArgb(163,201,226,255),1.5f))
                g.DrawEllipse(pen,Ui.Rect(305,27,16,16));
        }
    }
    sealed class GuardSwitch:CheckBox {
        internal GuardSwitch(){
            Text="保护性重登";AccessibleName="保护性重登，保存后生效";
            AutoSize=false;TabStop=true;Cursor=Cursors.Hand;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnPaint(PaintEventArgs e){
            var f=Parent as Setup;if(f==null||f.closing)return;
            var g=e.Graphics;
            var ink=!Enabled?Ui.Muted:Checked?Ui.Blue:Ui.Ink;
            Ui.Box(g,ClientRectangle,11,Checked?Ui.Tint:Ui.Surface,Focused?Ui.Blue:Ui.Edge,Focused?1.6f:1);
            Ui.Symbol(g,"refresh",Ui.Px(13),Ui.Px(19),Ui.Px(19),ink);
            Ui.DrawText(g,Text,f.caption,Ui.Rect(42,5,82,24),ink);
            Ui.DrawText(g,f.Shared?"共享网络已锁定关闭":!Enabled&&f.Switching?"切换网卡后可修改":!Enabled&&!f.busy?"请先核对后台版本及状态":
                f.GuardChanged?(Checked?"保存后开启":"保存后关闭"):f.Maintain?(Checked?"已开启":"已关闭"):Checked?"保存后开启":"可选",f.small,Ui.Rect(122,5,237,24),Ui.Muted);
            Ui.DrawText(g,f.Shared?"仅确认掉线后登录，不中断已有会话。":"双站持续超时并通过复核后重登，可能中断远程。",f.small,
                Ui.Rect(42,27,331,25),Ui.HintInk);
            Ui.Fill(g,Ui.Rect(377,17,42,24),12,!Enabled?Ui.Border:Checked?Ui.Primary:Ui.Hint);
            Ui.Fill(g,Ui.Rect(Checked?398:380,20,18,18),9,Color.White);
        }
    }
    void DrawSaved(Graphics g){
        var p=protection;
        var color=p.Verified?Ui.Green:Ui.Amber;
        Ui.Box(g,Ui.Rect(LeftEdge,219,FieldWidth,196),14,Ui.Canvas,Ui.Edge);
        Ui.Fill(g,Ui.Rect(453,236,40,40),12,p.Verified?Ui.GoodTint:Ui.WarningTint);
        Ui.Symbol(g,p.Verified?"shield":"lock",Ui.Px(462),Ui.Px(245),Ui.Px(22),color);
        Ui.DrawText(g,"已保存校园网登录信息",buttonFont,Ui.Rect(505,229,344,27),Ui.Ink);
        string line=p.Verified?"上次后台登录验证  "+p.Credential:!p.Available?"凭据验证状态暂不可用":"尚未验证密码，等待后台成功登录。";
        Ui.DrawText(g,line,small,Ui.Rect(505,255,345,24),color);
        using(var border=new Pen(Ui.Edge))g.DrawLine(border,Ui.Px(455),Ui.Px(289),Ui.Px(847),Ui.Px(289));
        string[] icons={"globe","clock","refresh"};
        string[] labels={"认证地址","检查计划","保护性重登"};
        string[] results={"net.szu.edu.cn","开机后约 25 秒，之后每分钟",Shared?"关闭  ·  保护其他设备":p.Cooling&&p.Enabled?p.Advice:p.Badge+"  ·  "+p.Advice};
        for(int i=0;i<3;i++){
            int y=297+i*36;
            Ui.Symbol(g,icons[i],Ui.Px(457),Ui.Px(y+6),Ui.Px(18),Ui.Muted);
            Ui.DrawText(g,labels[i],small,Ui.Rect(483,y,106,30),Ui.Muted);
            Ui.DrawText(g,results[i],caption,Ui.Rect(584,y,269,30),Ui.Ink);
        }
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);if(scene==null || badge==null || closing)return;
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        var state=g.Save();
        g.SetClip(Ui.Rect(0,0,400,676),CombineMode.Intersect);
        g.DrawImageUnscaled(scene,-Ui.Px(26),0);
        Ui.Symbol(g,"orbit",Ui.Px(30),Ui.Px(33),Ui.Px(32),Color.White);
        Ui.DrawText(g,"SZU Reconnect",brand,Ui.Rect(72,30,278,36),Color.White);
        Ui.DrawText(g,"校园网自动重连",title,Ui.Rect(32,90,325,48),Color.White);
        Ui.DrawText(g,"开机自动检查，掉线后重新认证。",intro,Ui.Rect(34,142,334,28),Color.FromArgb(228,235,255));
        Ui.Box(g,Ui.Rect(281,33,86,29),14,Color.FromArgb(29,Color.White),Color.FromArgb(70,Color.White));
        Ui.DrawText(g,"v"+Campus.Version,boldSmall,Ui.Rect(281,33,86,29),Color.White,true);
        var foot=Ui.Rect(0,501,400,175);
        using(var fade=new LinearGradientBrush(foot,Color.FromArgb(0,14,24,84),Color.FromArgb(218,14,24,84),90f))
            g.FillRectangle(fade,foot);
        Ui.Box(g,Ui.Rect(25,566,350,85),17,Color.FromArgb(207,13,34,74),Color.FromArgb(56,204,226,255));
        Ui.Symbol(g,"clock",Ui.Px(43),Ui.Px(581),Ui.Px(18),Color.FromArgb(129,245,219));
        Ui.DrawText(g,"每分钟检查   ·   关闭窗口后继续运行",boldSmall,Ui.Rect(72,575,288,30),Color.White);
        using(var p=new Pen(Color.FromArgb(60,220,233,255)))g.DrawLine(p,Ui.Px(44),Ui.Px(608),Ui.Px(352),Ui.Px(608));
        Ui.Symbol(g,"shield",Ui.Px(43),Ui.Px(619),Ui.Px(18),Color.FromArgb(129,245,219));
        Ui.DrawText(g,"本机加密保存   ·   仅用于深大认证",small,Ui.Rect(72,613,288,30),Color.White);
        g.Restore(state);
        Ui.DrawText(g,"连接设置",heading,Ui.Rect(LeftEdge,17,240,40),Ui.Ink);
        Ui.DrawText(g,"深圳大学   /   校园网认证",body,Ui.Rect(LeftEdge,55,FieldWidth,24),Ui.Muted);
        int bw=badge.Length>4?114:badge.Length>3?96:84;
        Ui.Box(g,Ui.Rect(867-bw,23,bw,28),13,badgeFill,Color.Transparent);
        Ui.Fill(g,Ui.Rect(881-bw,34,6,6),3,badgeColor);
        Ui.DrawText(g,badge,boldSmall,Ui.Rect(892-bw,23,bw-33,28),badgeColor,true);
        if(hasSaved)Ui.Box(g,Ui.Rect(LeftEdge,88,FieldWidth,41),10,Ui.Segment,Color.Transparent);
        string[] captions={Shared?"路由器接入网卡":mode==1?"绑定当前 Wi-Fi":"有线网卡","校园网账号","校园网密码","确认密码"};
        for(int i=0;i<(Maintain?1:captions.Length);i++){
            int y=hasSaved?131+i*74:94+i*83;
            Ui.DrawText(g,captions[i],caption,Ui.Rect(LeftEdge,y,195,26),Ui.Ink);
        }
        if(Maintain)DrawSaved(g);
        Ui.Fill(g,Ui.Rect(LeftEdge,498,FieldWidth,36),9,noteColor==Ui.Danger?Ui.ErrorTint:Ui.Canvas);
        Ui.Symbol(g,noteColor==Ui.Danger?"warning":Maintain?"pulse":"lock",Ui.Px(LeftEdge+11),Ui.Px(507),Ui.Px(18),noteColor);
        Ui.DrawText(g,note,small,Ui.Rect(LeftEdge+37,500,FieldWidth-44,32),noteColor);
        using(var pen=new Pen(Ui.Edge))g.DrawLine(pen,Ui.Px(LeftEdge),Ui.Px(612),Ui.Px(867),Ui.Px(612));
    }
}
