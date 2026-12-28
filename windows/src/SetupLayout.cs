using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed partial class Setup {
    void DrawSaved(Graphics g){
        Ui.Box(g,Ui.Rect(LeftEdge,223,FieldWidth,193),14,Ui.Canvas,Ui.Edge);
        Ui.Fill(g,Ui.Rect(455,244,42,42),12,Ui.GoodTint);
        Ui.Symbol(g,"shield",Ui.Px(465),Ui.Px(254),Ui.Px(22),Ui.Green);
        Ui.DrawText(g,"已保存校园网登录信息",buttonFont,Ui.Rect(510,240,344,27),Ui.Ink);
        Ui.DrawText(g,"账号和密码保存在本机，切换网卡时无需重新输入。",small,Ui.Rect(510,267,347,24),Ui.HintInk);
        using(var p=new Pen(Ui.Edge))g.DrawLine(p,Ui.Px(456),Ui.Px(305),Ui.Px(846),Ui.Px(305));
        Ui.Symbol(g,"globe",Ui.Px(459),Ui.Px(323),Ui.Px(18),Ui.Muted);
        Ui.DrawText(g,"认证地址",small,Ui.Rect(485,317,106,30),Ui.Muted);
        Ui.DrawText(g,"net.szu.edu.cn",caption,Ui.Rect(597,317,255,30),Ui.Ink);
        Ui.Symbol(g,"clock",Ui.Px(459),Ui.Px(364),Ui.Px(18),Ui.Muted);
        Ui.DrawText(g,"检查计划",small,Ui.Rect(485,358,106,30),Ui.Muted);
        Ui.DrawText(g,"开机后约 25 秒，之后每分钟",caption,Ui.Rect(597,358,255,30),Ui.Ink);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);if(scene==null || badge==null || closing)return;
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        var state=g.Save();
        g.SetClip(Ui.Rect(0,0,400,608),CombineMode.Intersect);
        g.DrawImageUnscaled(scene,-Ui.Px(3),0);
        Ui.Symbol(g,"orbit",Ui.Px(30),Ui.Px(33),Ui.Px(32),Color.White);
        Ui.DrawText(g,"SZU Reconnect",brand,Ui.Rect(72,30,278,36),Color.White);
        Ui.DrawText(g,"校园网自动重连",title,Ui.Rect(32,90,325,48),Color.White);
        Ui.DrawText(g,"开机自动检查，掉线后重新认证。",intro,Ui.Rect(34,142,334,28),Color.FromArgb(228,235,255));
        var foot=Ui.Rect(0,452,400,156);
        using(var fade=new LinearGradientBrush(foot,Color.FromArgb(0,14,24,84),Color.FromArgb(218,14,24,84),90f))
            g.FillRectangle(fade,foot);
        Ui.Symbol(g,"shield",Ui.Px(32),Ui.Px(557),Ui.Px(19),Color.White);
        Ui.DrawText(g,"本机加密保存   ·   仅用于深大认证",small,Ui.Rect(59,552,313,30),Color.White);
        g.Restore(state);
        Ui.DrawText(g,"连接设置",heading,Ui.Rect(LeftEdge,17,240,40),Ui.Ink);
        Ui.DrawText(g,"深圳大学   /   教学办公区有线网络",body,Ui.Rect(LeftEdge,55,FieldWidth,24),Ui.Muted);
        int bw=badge.Length>4?114:badge.Length>3?96:84;
        Ui.Box(g,Ui.Rect(867-bw,23,bw,28),13,badgeFill,Color.Transparent);
        Ui.Fill(g,Ui.Rect(881-bw,34,6,6),3,badgeColor);
        Ui.DrawText(g,badge,boldSmall,Ui.Rect(892-bw,23,bw-33,28),badgeColor,true);
        if(hasSaved)Ui.Box(g,Ui.Rect(LeftEdge,88,FieldWidth,41),10,Ui.Segment,Color.Transparent);
        string[] captions={"有线网卡","校园网账号","校园网密码","确认密码"};
        for(int i=0;i<(Maintain?1:captions.Length);i++){
            int y=hasSaved?131+i*74:94+i*83;
            Ui.DrawText(g,captions[i],caption,Ui.Rect(LeftEdge,y,195,26),Ui.Ink);
        }
        if(Maintain)DrawSaved(g);
        Ui.Fill(g,Ui.Rect(LeftEdge,430,FieldWidth,36),9,noteColor==Ui.Danger?Ui.ErrorTint:Ui.Canvas);
        Ui.Symbol(g,noteColor==Ui.Danger?"warning":Maintain?"pulse":"lock",Ui.Px(LeftEdge+11),Ui.Px(439),Ui.Px(18),noteColor);
        Ui.DrawText(g,note,small,Ui.Rect(LeftEdge+37,432,FieldWidth-44,32),noteColor);
        using(var pen=new Pen(Ui.Edge))g.DrawLine(pen,Ui.Px(LeftEdge),Ui.Px(544),Ui.Px(867),Ui.Px(544));
    }
}
