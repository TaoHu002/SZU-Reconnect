using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class HistoryView {
    static Color SegmentBackground {get{return Ui.Segment;}}
    static readonly Color[] Signals={Color.FromArgb(32,175,147),Color.FromArgb(243,168,56),
        Color.FromArgb(227,85,99),Color.FromArgb(221,227,240)};
    int hovering=-1;
    bool individual;
    const int StripX=48,StripY=351,StripWidth=960;
    int Slots {get{return individual?60:24;}}
    int Unit {get{return StripWidth/Slots;}}
    int IndexOfReading(int slot){return slot-60+activity.Recent.Count;}
    void ChartMode(bool next){
        individual=next;Hover(-1);
        Mark(byHour,!individual);Mark(byCheck,individual);Invalidate();
    }
    int Hit(Point point){
        point.X-=Ui.Px(Side);
        if(expanded || activity==null || !Ui.Rect(StripX,StripY-4,StripWidth,28).Contains(point))return -1;
        int slot=Math.Min(Slots-1,(point.X-Ui.Px(StripX))*Slots/
            Ui.Rect(StripX,0,StripWidth,1).Width);
        return individual && IndexOfReading(slot)<0?-1:slot;
    }
    void Hover(int slot){
        if(hovering==slot)return;
        hovering=slot;
        Cursor=slot<0?Cursors.Default:Cursors.Hand;
        string message="";
        if(slot>=0 && activity!=null){
            if(!individual)message=activity.Hours[slot].Hint;
            else{
                var r=activity.Recent[IndexOfReading(slot)];
                message=r.Stamp+"  ·  "+r.Summary+"\n点击定位到这条检查记录";
            }
        }
        tip.SetToolTip(this,message);
        Invalidate(Ui.Rect(Side+40,343,975,66));
    }
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);if(!closing)Hover(Hit(e.Location));
    }
    protected override void OnMouseLeave(EventArgs e){
        if(!closing)Hover(-1);base.OnMouseLeave(e);
    }
    protected override void OnMouseClick(MouseEventArgs e){
        base.OnMouseClick(e);
        if(closing || e.Button!=MouseButtons.Left)return;
        int slot=Hit(e.Location);
        if(slot<0)return;
        if(!individual){
            string key=activity.Hours[slot].Key;
            hour=key==hour?"":key;
            Filter(0);
        }else{
            var r=activity.Recent[IndexOfReading(slot)];
            if(hour!="" && hour!=r.Hour)hour="";
            if((filter==1 && !r.Warning) || (filter==2 && !r.Reconnected))Filter(0);
            else UpdateTable(false);
            int index=rows.IndexOf(r);
            if(index>=0){table.CurrentCell=table[0,index];table.Focus();}
        }
    }
    void Legend(Graphics g,int x,int level,string label){
        Ui.Fill(g,Ui.Rect(x,320,9,9),3,level==3?Ui.NoData:Signals[level]);
        Ui.DrawText(g,label,small,Ui.Rect(x+14,311,70,26),Ui.Muted);
    }
    void DrawActivity(Graphics g){
        Ui.Box(g,Ui.Rect(28,298,1000,113),15,Ui.Surface,Ui.Edge);
        Ui.DrawText(g,"连接趋势",heading,Ui.Rect(48,305,84,36),Ui.Ink);
        int count=individual?activity.Recent.Count:activity.Count;
        int alertsCount=individual?activity.Recent.Count(r=>r.Warning):activity.Attention;
        int successes=individual?activity.Recent.Count(r=>r.Reconnected):activity.Reconnections;
        string subtitle=count+" 次检查    ·    "+alertsCount+" 次需关注    ·    "+successes+" 次重连成功";
        if(!individual && activity.GapCount>0)subtitle+="    ·    "+activity.GapCount+" 处间隔";
        Ui.DrawText(g,subtitle,small,Ui.Rect(137,309,386,29),Ui.Muted);
        Legend(g,541,0,"正常");Legend(g,612,1,"需关注");
        Legend(g,692,2,"异常");Legend(g,760,3,"无记录");
        Ui.Box(g,Ui.Rect(851,306,161,36),10,SegmentBackground,Color.Transparent);
        for(int i=0;i<Slots;i++){
            bool gap=false,active=false;
            int level=3;
            if(individual){
                int position=IndexOfReading(i);
                if(position>=0)level=activity.Recent[position].Level;
            }else{
                var bucket=activity.Hours[i];active=hour==bucket.Key;
                if(bucket.Count>0)level=bucket.Level;
                gap=bucket.Gap;
            }
            int pad=individual?2:3;
            int y=StripY-(hovering==i?3:0);
            var r=Ui.Rect(StripX+i*Unit+pad,y,Unit-2*pad,18+2*(StripY-y));
            Ui.Fill(g,r,individual?3:5,level==3?Ui.NoData:Signals[level]);
            if(gap){
                using(var p=Ui.Round(r,5))
                using(var fill=new HatchBrush(HatchStyle.ForwardDiagonal,Color.FromArgb(145,Color.White),Color.Transparent))
                    g.FillPath(fill,p);
            }
            if(level==1 || level==2){
                // Dots and short crossbars distinguish alerts without relying on hue.
                int cx=StripX+i*Unit+Unit/2;
                if(level==1)Ui.Fill(g,Ui.Rect(cx-2,StripY+7,4,4),2,Color.FromArgb(127,75,4));
                else Ui.Fill(g,Ui.Rect(cx-3,StripY+8,6,2),1,Color.White);
            }
            if(active){
                var outside=Rectangle.Inflate(r,Ui.Px(2),Ui.Px(2));
                using(var p=Ui.Round(outside,6))using(var pen=new Pen(Ui.Blue,1.5f*Ui.Scale))g.DrawPath(pen,p);
            }
        }
        if(!individual){
            for(int i=0;i<Slots;i++){
                var start=activity.Hours[i].Start;
                var caption=start.Hour==0?"00":start.ToString("HH",CultureInfo.InvariantCulture);
                Ui.DrawText(g,caption,small,Ui.Rect(StripX+Unit*i,371,Unit,23),
                    hour==activity.Hours[i].Key?Ui.Blue:Ui.Muted,true);
            }
        }else{
            Ui.DrawText(g,"较早",small,Ui.Rect(49,372,80,25),Ui.Muted);
            Ui.DrawText(g,"每格代表一次完整检查，点击可定位记录",small,Ui.Rect(292,371,472,26),Ui.Muted,true);
            Ui.DrawText(g,"最新",small,Ui.Rect(978,372,44,25),Ui.Muted);
        }
    }
}
