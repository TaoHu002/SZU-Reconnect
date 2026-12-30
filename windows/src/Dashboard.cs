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
            var deep=Color.FromArgb(11,35,73);
            var sky=Color.FromArgb(49,92,165);
            using(var grad=new LinearGradientBrush(area,deep,sky,0f))g.FillRectangle(grad,area);
            // Reuse the embedded portrait at its native aspect ratio.
            var box=Ui.Rect(417,-408,583,875);
            g.DrawImage(image,box);
            var blend=Ui.Rect(414,0,251,136);
            using(var fade=new LinearGradientBrush(blend,Color.FromArgb(36,54,126),Color.FromArgb(0,sky),0f))
            {
                var start=Color.FromArgb(27,59,111);
                fade.InterpolationColors=new ColorBlend{
                    Colors=new[]{start,start,Color.FromArgb(0,start)},Positions=new[]{0f,.06f,1f}};
                fade.WrapMode=WrapMode.TileFlipX;g.FillRectangle(fade,blend);
            }
            // Edge vignette keeps the campus visible between the two surfaces.
            var edge=Ui.Rect(635,0,365,136);
            using(var veil=new LinearGradientBrush(edge,Color.FromArgb(0,15,26,70),Color.FromArgb(115,15,26,70),0f)){
                veil.WrapMode=WrapMode.TileFlipX;g.FillRectangle(veil,edge);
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
            Ui.Symbol(g,"orbit",Ui.Px(526),Ui.Px(25),Ui.Px(25),Color.FromArgb(178,235,242,255));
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
        Ui.DrawText(g,status.Subtitle,text,Ui.Rect(118,131,478,28),Color.FromArgb(234,240,255));
        Ui.Symbol(g,"clock",Ui.Px(118),Ui.Px(169),Ui.Px(14),Color.FromArgb(191,209,252));
        Ui.DrawText(g,status.Foot,small,Ui.Rect(140,163,466,27),Color.FromArgb(207,220,255));
    }
    // A keyboard-accessible entry to the same period as the three totals.
    // Draw the real banner crop under it to avoid transparency seams in WinForms.
    sealed class DayPanel:Button {
        internal HistoryView Owner;
        bool hover;
        internal DayPanel(){
            Text="今日详情";AccessibleName="查看今日异常时段与恢复详情";
            FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e){
            var view=Owner;
            if(view==null || view.closing || view.art==null || view.activity==null)return;
            var g=e.Graphics;
            g.DrawImageUnscaled(view.art,Ui.Px(Side+28)-Left,Ui.Px(70)-Top);
            Ui.Box(g,ClientRectangle,13,Color.FromArgb(hover?232:210,18,35,79),Color.FromArgb(hover?155:64,Color.White));
            var subtle=Color.FromArgb(209,224,255);
            var day=view.activity.Today;
            Ui.Symbol(g,"pulse",Ui.Px(15),Ui.Px(13),Ui.Px(17),Color.FromArgb(119,245,218));
            Ui.DrawText(g,"今日概况",view.bold,Ui.Rect(39,8,72,26),Color.White);
            string date=view.activity.Now.ToString("MM / dd",CultureInfo.InvariantCulture);
            Ui.DrawText(g,view.incomplete?"部分数据":date,view.small,Ui.Rect(111,8,87,26),subtle);
            Ui.DrawText(g,"详情",view.small,Ui.Rect(258,8,31,26),subtle);
            Ui.Symbol(g,"right",Ui.Px(286),Ui.Px(15),Ui.Px(13),subtle);
            string[] captions={"异常时段","估计时长","自动重连"};
            string[] values={day.Count>0?day.Events.Count+" 段":"—",day.Span,day.Count>0?day.Logins+" 次":"—"};
            int[] widths={94,123,96};
            int x=0;
            for(int i=0;i<3;i++){
                if(i!=0)using(var line=new Pen(Color.FromArgb(52,Color.White)))
                    g.DrawLine(line,Ui.Px(x),Ui.Px(49),Ui.Px(x),Ui.Px(87));
                Ui.DrawText(g,values[i],view.value,Ui.Rect(x,39,widths[i],32),i==2?Color.FromArgb(134,251,220):Color.White,true);
                Ui.DrawText(g,captions[i],view.small,Ui.Rect(x,70,widths[i],23),subtle,true);
                x+=widths[i];
            }
            if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-6,-6),Color.White,Ui.Surface);
        }
    }
    void Metric(Graphics g,int index,string symbol,string caption,string result,Color tint){
        int x=28+253*index;
        Ui.Box(g,Ui.Rect(x,220,241,68),14,Color.FromArgb(14,17,38,79),Color.Transparent);
        Ui.Box(g,Ui.Rect(x,218,241,68),14,Ui.Surface,Ui.Edge);
        Ui.Fill(g,Ui.Rect(x+215,233,8,8),4,tint);
        Ui.Fill(g,Ui.Rect(x+16,230,44,44),22,Color.FromArgb(Ui.Dark?35:21,tint));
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
