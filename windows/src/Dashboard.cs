using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

internal sealed partial class HistoryView {
    Bitmap MakeArt(){
        var area=Ui.Rect(0,0,1000,136);
        var banner=new Bitmap(area.Width,area.Height);
        using(var g=Graphics.FromImage(banner))
        using(var stream=typeof(HistoryView).Assembly.GetManifestResourceStream("campus.png"))
        using(var image=Image.FromStream(stream)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            var deep=Color.FromArgb(24,37,103);
            var sky=Color.FromArgb(47,66,171);
            using(var grad=new LinearGradientBrush(area,deep,sky,0f))g.FillRectangle(grad,area);
            // Reuse the embedded portrait at its native aspect ratio.
            var box=Ui.Rect(515,-316,485,728);
            g.DrawImage(image,box);
            var blend=Ui.Rect(510,0,222,136);
            using(var fade=new LinearGradientBrush(blend,Color.FromArgb(36,52,138),Color.FromArgb(0,sky),0f))
            {
                var start=Color.FromArgb(36,52,138);
                fade.InterpolationColors=new ColorBlend{
                    Colors=new[]{start,start,Color.FromArgb(0,start)},Positions=new[]{0f,.06f,1f}};
                fade.WrapMode=WrapMode.TileFlipX;g.FillRectangle(fade,blend);
            }
            using(var pen=new Pen(Color.FromArgb(34,214,231,255),Ui.Scale)){
                g.DrawArc(pen,Ui.Rect(285,-201,472,329),10,94);
                g.DrawArc(pen,Ui.Rect(308,-198,452,309),12,82);
            }
            var rnd=new Random(96);
            for(int i=0;i<72;i++){
                float s=(float)(rnd.NextDouble()*1.6+.6)*Ui.Scale;
                using(var brush=new SolidBrush(Color.FromArgb(rnd.Next(38,176),Color.White)))
                    g.FillEllipse(brush,Ui.Px(rnd.Next(367,688)),Ui.Px(rnd.Next(4,133)),s,s);
            }
            Ui.Symbol(g,"orbit",Ui.Px(543),Ui.Px(38),Ui.Px(28),Color.FromArgb(178,235,242,255));
        }
        return banner;
    }
    void DrawStatus(Graphics g){
        var area=Ui.Rect(28,70,1000,136);
        var state=g.Save();
        using(var clip=Ui.Round(area,18)){
            g.SetClip(clip,CombineMode.Intersect);g.DrawImageUnscaled(art,area.Location);
        }
        g.Restore(state);
        Color c=status.Level==2?Color.FromArgb(255,174,163):status.Level==1?Color.FromArgb(255,213,128):Color.FromArgb(104,244,210);
        Ui.Fill(g,Ui.Rect(53,91,49,49),24,Color.FromArgb(47,c));
        Ui.Fill(g,Ui.Rect(59,97,37,37),18,c);
        Ui.Symbol(g,status.Level==0?"check":"warning",Ui.Px(66),Ui.Px(104),Ui.Px(23),Color.FromArgb(23,48,107));
        Ui.DrawText(g,status.Headline,title,Ui.Rect(117,85,498,51),Color.White);
        Ui.DrawText(g,status.Subtitle,text,Ui.Rect(118,131,515,28),Color.FromArgb(234,240,255));
        Ui.Symbol(g,"clock",Ui.Px(118),Ui.Px(169),Ui.Px(14),Color.FromArgb(191,209,252));
        Ui.DrawText(g,status.Foot,small,Ui.Rect(140,163,466,27),Color.FromArgb(207,220,255));
    }
    void Metric(Graphics g,int index,string symbol,string caption,string result,Color tint){
        int x=28+253*index;
        Ui.Box(g,Ui.Rect(x,218,241,68),13,Ui.Surface,Ui.Edge);
        Ui.Fill(g,Ui.Rect(x+18,232,40,40),13,Color.FromArgb(Ui.Dark?35:21,tint));
        Ui.Symbol(g,symbol,Ui.Px(x+27),Ui.Px(241),Ui.Px(22),tint);
        Ui.DrawText(g,caption,small,Ui.Rect(x+71,224,156,24),Ui.Muted);
        Ui.DrawText(g,result,value,Ui.Rect(x+70,245,162,32),Ui.Ink);
    }
    internal static string CompactVersion(string version){
        if(string.IsNullOrEmpty(version))return "";
        return version.EndsWith(".0",StringComparison.Ordinal)?version.Substring(0,version.Length-2):version;
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        if(closing || art==null || activity==null || status==null)return;
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        PaintRail(g);
        var canvas=g.Save();
        g.TranslateTransform(Ui.Px(Side),0);
        int top=TableTop;
        Ui.Box(g,Ui.Rect(28,top,1000,705-top),15,Ui.Surface,Ui.Edge);
        PaintHeading(g);
        if(!expanded)PaintOverview(g);
        Ui.Box(g,Ui.Rect(781,top+9,231,38),10,SegmentBackground,Color.Transparent);
        using(var pen=new Pen(Ui.Edge))g.DrawLine(pen,Ui.Px(48),Ui.Px(660),Ui.Px(1008),Ui.Px(660));
        string note=incomplete?"部分历史文件暂时无法读取，将自动重试。":"当前用户  ·  "+proxy+"    /    UU 状态仅反映本机连接，无法确认远端控制";
        Ui.DrawText(g,note,small,Ui.Rect(31,706,743,29),incomplete?Ui.Amber:Ui.Muted);
        string footer=installed==""?"未读取到后台版本":"后台 v"+CompactVersion(installed);
        Ui.DrawText(g,footer,small,Ui.Rect(863,706,180,29),Ui.Muted,true);
        g.Restore(canvas);
    }
    void PaintOverview(Graphics g){
        DrawStatus(g);
        var r=status.Item;
        Metric(g,0,"shield","校园网认证",r==null?"待确认":r.Portal,
            r==null?Ui.Muted:r.Portal=="在线"?Ui.Green:Ui.Amber);
        Metric(g,1,"globe","外网连通性",r==null?"待确认":r.Internet,
            r==null||!r.Tested?Ui.Muted:r.Passed==2?Ui.Blue:r.Passed==1?Ui.Amber:Ui.Danger);
        Metric(g,2,"desktop","UU 远程服务",r==null?"待确认":r.UUText,
            r==null?Ui.Muted:r.UuWarning?Ui.Amber:Ui.Violet);
        Metric(g,3,"route","系统路由",r==null?"待确认":r.RouteText,
            r==null?Ui.Muted:r.RouteWarning?Ui.Amber:Ui.Cyan);
        DrawActivity(g);
        Ui.DrawText(g,"检查记录",heading,Ui.Rect(48,432,79,36),Ui.Ink);
        string stats="共 "+windowCount+" 条    ·    "+attention+" 条需关注";
        if(filter>0)stats+="    ·    已筛选 "+rows.Count+" 条";
        Ui.DrawText(g,stats,small,Ui.Rect(137,434,463,33),Ui.Muted);
    }
}
