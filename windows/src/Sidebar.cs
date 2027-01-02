using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed partial class HistoryView {
    internal const int Side=192;
    readonly ActionButton home=new ActionButton("current","连接概览","home");
    readonly ActionButton history=new ActionButton("nav","检查记录","list");
    readonly ActionButton light=new ActionButton("choice","","sun");
    readonly ActionButton dark=new ActionButton("choice","","moon");
    readonly ActionButton system=new ActionButton("choice","","system");
    readonly PromptBox search=new PromptBox{Prompt="搜索时间、结果或 #代码",BorderStyle=BorderStyle.None,
        MaxLength=64,AccessibleName="搜索检查记录，输入时间、结果或 #代码"};
    readonly ActionButton resetSearch=new ActionButton("eye","","close"){AccessibleName="清除搜索"};
    bool expanded;
    int TableTop {get{return expanded?70:423;}}
    string Query {get{return expanded?search.Text.Trim():"";}}

    void Nav(ActionButton b,int y,int sequence,string hint){
        b.Kind="nav";b.Bounds=Ui.Rect(14,y,Side-28,43);b.Font=navFont;b.TabIndex=sequence;
        Controls.Add(b);tip.SetToolTip(b,hint);
    }
    void Choice(ActionButton b,int x,string mode,string name,int index){
        b.AccessibleName=name;b.Bounds=Ui.Rect(x,661,47,32);b.TabIndex=index;
        b.Click+=delegate{SetTheme(mode);};tip.SetToolTip(b,name);
        Controls.Add(b);
    }
    void InitSidebar(){
        Nav(home,103,13,"显示连接概览    Ctrl+1");
        Nav(history,152,14,"浏览完整记录    Ctrl+2");
        Nav(remote,249,15,"只读检查后台、UU 服务和当前电源计划。");
        Nav(report,298,16,"预览所选时段的完整诊断摘要，不受搜索和类型筛选影响。");
        Nav(settings,560,17,"查看当前配置、更换网卡或更新登录信息。需要管理员权限。");
        home.Kind="current";home.AccessibleDescription="当前页面";
        home.Click+=delegate{ShowPage(false);};history.Click+=delegate{ShowPage(true);};
        Choice(light,21,"light","浅色",18);Choice(dark,72,"dark","深色",19);
        Choice(system,123,"system","跟随系统",20);
        light.Visible=dark.Visible=system.Visible=standalone;
        search.Visible=resetSearch.Visible=false;
        Place(search,82,85,247,29,text,1);
        search.Top=Ui.Px(98)-search.PreferredHeight/2;
        Place(resetSearch,334,83,28,29,text,2);
        tip.SetToolTip(search,"可搜 10:30、DNS、未见 TCP 或 #41。仅在本机筛选，不保存搜索内容。");
        tip.SetToolTip(resetSearch,"清除搜索    Esc");
        search.TextChanged+=delegate{
            if(closing||!expanded)return;
            resetSearch.Visible=search.TextLength!=0;
            UpdateTable(false);
        };
        search.KeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.KeyCode==Keys.Enter||e.KeyCode==Keys.Down){e.SuppressKeyPress=true;if(rows.Count>0)table.Focus();}
            else if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;search.Clear();}
        };
        search.Enter+=delegate{Invalidate();};search.Leave+=delegate{Invalidate();};
        resetSearch.Click+=delegate{search.Clear();search.Focus();};
        tip.SetToolTip(test,"只读检测，不用保存的凭据，不写入后台记录。    F5");
        ThemeColors();
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key){
        if(!closing){
            if(key==(Keys.Control|Keys.D1)){ShowPage(false);return true;}
            if(key==(Keys.Control|Keys.D2)){ShowPage(true);return true;}
            if(key==(Keys.Control|Keys.F)){ShowPage(true);search.Focus();search.SelectAll();return true;}
            if(key==Keys.Escape && expanded && search.TextLength>0){search.Clear();return true;}
            if(key==Keys.F5){if(!busy)test.PerformClick();return true;}
        }
        return base.ProcessCmdKey(ref msg,key);
    }
    void ShowPage(bool full){
        if(full==expanded||closing)return;
        Hover(-1);expanded=full;
        Text="SZU Reconnect  ·  "+(full?"检查记录":"连接概览");
        home.Kind=full?"nav":"current";history.Kind=full?"current":"nav";
        home.AccessibleDescription=full?"":"当前页面";history.AccessibleDescription=full?"当前页面":"";
        SuspendLayout();
        try{
            daily.Visible=byHour.Visible=byCheck.Visible=!full;
            search.Visible=full;resetSearch.Visible=false;
            bool clear=search.TextLength!=0;
            if(clear)search.Clear();
            period.Top=Ui.Px(TableTop+11);
            all.Top=alerts.Top=recovered.Top=Ui.Px(TableTop+13);
            table.Bounds=Ui.Rect(Side+43,TableTop+55,970,659-(TableTop+55));
            if(clear)UpdateTable(true);
            table.Invalidate();
        }finally{ResumeLayout();}
        Invalidate(true);
    }
    void SetTheme(string mode){
        bool saved=Ui.UseAppearance(mode,true);
        ThemeColors();
        if(!saved)MessageBox.Show(this,"本次窗口已切换外观，但无法保存偏好。下次打开时将重新读取设置。","外观");
    }
    void RefreshAppearance(){
        if(!standalone||!Enabled)return;
        string mode=Ui.Mode;bool previous=Ui.Dark;
        if(mode!="system")return;
        Ui.UseAppearance(mode,false);
        if(Ui.Mode!=mode||previous!=Ui.Dark)ThemeColors();
    }
    void ThemeColors(){
        BackColor=Ui.Canvas;
        foreach(var b in new[]{home,history,settings,report,remote})b.BackColor=Ui.Rail;
        foreach(var b in new[]{test,upgrade})b.BackColor=Ui.Canvas;
        foreach(var b in new[]{byHour,byCheck,all,alerts,recovered,light,dark,system})b.BackColor=Ui.Segment;
        foreach(var b in new[]{period,showMore,resetSearch})b.BackColor=Ui.Surface;
        foreach(var b in new[]{light,dark,system}){
            bool selected=Ui.Mode=="dark"?b==dark:Ui.Mode=="light"?b==light:b==system;
            b.Kind=selected?"chosen":"choice";b.AccessibleDescription=selected?"已选择":"";
        }
        detail.BackColor=search.BackColor=Ui.Surface;search.ForeColor=Ui.Ink;detail.ForeColor=Ui.HintInk;
        table.DefaultCellStyle.ForeColor=table.DefaultCellStyle.SelectionForeColor=Ui.Ink;
        table.BackgroundColor=table.DefaultCellStyle.BackColor=Ui.Surface;table.GridColor=Ui.Segment;
        table.DefaultCellStyle.SelectionBackColor=Ui.Selected;
        var header=table.ColumnHeadersDefaultCellStyle;
        header.BackColor=header.SelectionBackColor=Ui.Canvas;
        header.ForeColor=header.SelectionForeColor=Ui.Muted;
        table.SetScrollTheme();
        if(IsHandleCreated)Ui.Title(this);
        Invalidate(true);
    }
    void PaintRail(Graphics g){
        using(var fill=new SolidBrush(Ui.Rail))g.FillRectangle(fill,Ui.Rect(0,0,Side,HeightAt96));
        using(var p=new Pen(Ui.Edge)){
            g.DrawLine(p,Ui.Px(Side)-1,0,Ui.Px(Side)-1,Height);
            g.DrawLine(p,Ui.Px(22),Ui.Px(standalone?615:683),Ui.Px(169),Ui.Px(standalone?615:683));
        }
        Ui.Brand(g,19,20,36);
        Ui.DrawText(g,"SZU Reconnect",brand,Ui.Rect(64,15,127,27),Ui.Ink);
        Ui.DrawText(g,"v"+Campus.Version,small,Ui.Rect(65,39,105,23),Ui.Muted);
        Ui.DrawText(g,"网络监测",small,Ui.Rect(29,75,124,22),Ui.Muted);
        Ui.DrawText(g,"诊断工具",small,Ui.Rect(29,221,124,22),Ui.Muted);
        if(protection!=null){
            var p=protection;
            Color tone=!p.Available||!p.Enabled?Ui.Muted:p.Cooling||!p.Verified?Ui.Amber:Ui.Green;
            var tint=tone==Ui.Green?Ui.GoodTint:tone==Ui.Amber?Ui.WarningTint:Ui.Segment;
            Ui.Box(g,Ui.Rect(15,394,162,151),14,Ui.Canvas,Ui.Edge);
            Ui.Fill(g,Ui.Rect(25,434,140,28),9,tint);
            Ui.Symbol(g,"shield",Ui.Px(29),Ui.Px(410),Ui.Px(18),Ui.Blue);
            Ui.DrawText(g,"保护性重登",bold,Ui.Rect(54,405,108,28),Ui.Ink);
            Ui.Fill(g,Ui.Rect(31,447,7,7),4,tone);
            Ui.DrawText(g,p.Badge,mini,Ui.Rect(45,437,116,27),tone);
            Ui.DrawText(g,p.Advice,small,Ui.Rect(29,460,144,24),Ui.HintInk);
            using(var line=new Pen(Ui.Edge))g.DrawLine(line,Ui.Px(29),Ui.Px(491),Ui.Px(162),Ui.Px(491));
            Ui.DrawText(g,"本机凭据验证",small,Ui.Rect(29,495,139,22),Ui.Muted);
            Ui.DrawText(g,p.Credential,bold,Ui.Rect(29,515,139,23),Ui.Ink);
        }
        if(standalone){
            Ui.DrawText(g,"外观",small,Ui.Rect(26,625,58,26),Ui.Muted);
            string name=Ui.Mode=="dark"?"深色":Ui.Mode=="light"?"浅色":"跟随系统";
            Ui.DrawText(g,name,small,Ui.Rect(106,625,64,26),Ui.Muted,true);
            Ui.Box(g,Ui.Rect(17,657,157,40),10,Ui.Segment,Color.Transparent);
        }else Ui.DrawText(g,"已打开连接设置",small,Ui.Rect(17,692,157,31),Ui.Muted,true);
    }
    void PaintHeading(Graphics g){
        Ui.DrawText(g,expanded?"检查记录":"连接概览",pageTitle,Ui.Rect(28,10,126,49),Ui.Ink);
        using(var pen=new Pen(Ui.Border))g.DrawLine(pen,Ui.Px(137),Ui.Px(26),Ui.Px(137),Ui.Px(44));
        string caption=expanded?"双击一条记录或按 Enter 查看详情":"深圳大学   /   校园网连接中心";
        string steps=status.Item==null?"":status.Item.Action;
        string mode=steps.Contains("共享路由")?"共享路由器":steps.Contains("无线直连")?"Wi-Fi 直连":steps.Contains("有线直连")?"有线直连":null;
        if(!expanded&&mode!=null){
            Ui.DrawText(g,"深圳大学",text,Ui.Rect(155,16,78,39),Ui.Muted);
            Ui.Fill(g,Ui.Rect(228,21,141,28),14,Ui.GoodTint);
            Ui.Symbol(g,mode=="共享路由器"?"route":mode=="有线直连"?"ethernet":"wifi",Ui.Px(241),Ui.Px(27),Ui.Px(16),Ui.Green);
            Ui.DrawText(g,mode,small,Ui.Rect(265,21,102,28),Ui.Green);
        }else Ui.DrawText(g,caption,text,Ui.Rect(155,16,322,39),Ui.Muted);
        if(!expanded && status.Item!=null && status.Item.ConnectionHint!=""){
            var signal=status.Item;
            bool alert=signal.RouteWarning || signal.Action.Contains("认证默认路由异常") || signal.Code==41 || signal.Code==46;
            var ink=alert?Ui.Amber:Ui.Blue;
            Ui.Fill(g,Ui.Rect(425,21,161,28),14,Color.FromArgb(Ui.Dark?36:18,ink));
            Ui.Symbol(g,"route",Ui.Px(437),Ui.Px(27),Ui.Px(16),ink);
            Ui.DrawText(g,signal.ConnectionHint,small,Ui.Rect(461,21,124,28),ink);
        }
        if(expanded){
            Ui.Box(g,Ui.Rect(48,80,320,36),9,Ui.Surface,search.Focused?Ui.Blue:Ui.Border,search.Focused?1.5f:1);
            Ui.Symbol(g,"search",Ui.Px(59),Ui.Px(89),Ui.Px(17),Ui.Muted);
            string results="显示 "+rows.Count+" / "+windowCount+" 条";
            Ui.DrawText(g,results,small,Ui.Rect(381,80,231,36),Ui.Muted);
        }
    }
}
