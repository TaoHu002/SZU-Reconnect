using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

// A normal, unprivileged window. Background ticks run in separate processes.
internal sealed partial class HistoryView : Form {
    internal const int WidthAt96=Side+1056,HeightAt96=738;
    readonly DayPanel daily=new DayPanel();
    readonly Timer timer=new Timer{Interval=4000};
    readonly ToolTip tip=new ToolTip{InitialDelay=250,ReshowDelay=100,AutoPopDelay=13000};
    readonly ActionButton settings=new ActionButton("tool","连接设置","sliders");
    readonly ActionButton test=new ActionButton("solid","立即检测","pulse");
    readonly ActionButton upgrade=new ActionButton("tool","升级后台","refresh");
    readonly ActionButton remote=new ActionButton("tool","远程自检","desktop");
    readonly ActionButton report=new ActionButton("tool","诊断报告","report");
    readonly ActionButton byHour=new ActionButton("active","按小时");
    readonly ActionButton byCheck=new ActionButton("segment","最近 60 次");
    readonly ActionButton all=new ActionButton("active","全部");
    readonly ActionButton alerts=new ActionButton("segment","需关注");
    readonly ActionButton recovered=new ActionButton("segment","重连成功");
    readonly ActionButton period=new ActionButton("tool","所有时间","clock");
    readonly ContextMenuStrip periods=new ContextMenuStrip{ShowImageMargin=false};
    readonly Adapter selected;
    readonly NetworkProfile chosenProfile;
    readonly Font text,small,bold,mini,title,brand,heading,value,navFont,pageTitle;
    readonly Bitmap art;
    readonly bool standalone;
    readonly Label detail;
    readonly ActionButton showMore=new ActionButton("link","查看详情","right");
    bool busy,closing,incomplete;
    string proxy="",installed="";
    DateTime refreshed=DateTime.MinValue,older=DateTime.MinValue;
    List<Reading> data=new List<Reading>(),rows=new List<Reading>();
    Activity activity;
    Overview status;
    GuardInfo protection;

    internal HistoryView(Adapter adapter,NetworkProfile selection=null){
        chosenProfile=selection;
        selected=adapter;
        standalone=Application.OpenForms.Count==0;
        if(standalone){
            using(var g=CreateGraphics()){
                var area=Screen.FromPoint(Cursor.Position).WorkingArea;
                Ui.Scale=Math.Max(.60f,Math.Min(g.DpiX/96f,Math.Min((area.Width-26)/(float)WidthAt96,
                    (area.Height-58)/(float)HeightAt96)));
            }
        }
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        StartPosition=standalone?FormStartPosition.CenterScreen:FormStartPosition.CenterParent;
        Text="SZU Reconnect  ·  连接概览";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor=Ui.Canvas;DoubleBuffered=true;
        ClientSize=Ui.Rect(0,0,WidthAt96,HeightAt96).Size;
        text=Ui.Face(13);small=Ui.Face(12);bold=Ui.Face(13,true);mini=Ui.Face(12,true);title=Ui.Face(28,true);
        brand=Ui.Face(15,true,"Segoe UI");navFont=Ui.Face(14,true);pageTitle=Ui.Face(22,true);heading=Ui.Face(16,true);value=Ui.Face(17,true);
        Font=text;
        art=MakeArt();
        Place(upgrade,735,17,158,38,bold,3);
        Place(test,909,17,119,38,bold,0);
        daily.Owner=this;
        Place(daily,699,85,313,106,bold,21);
        daily.Click+=delegate{ShowReport(true);};
        tip.SetToolTip(daily,"从本机今日零时起汇总。按连续异常估算时长，跳过记录空白。点击查看时间和恢复结果。");
        Place(byHour,855,310,66,28,mini,4);
        Place(byCheck,924,310,84,28,mini,5);
        Place(period,624,434,144,34,bold,6);
        Place(all,785,436,62,30,bold,7);
        Place(alerts,850,436,71,30,bold,8);
        Place(recovered,924,436,84,30,bold,9);
        tip.SetToolTip(alerts,"包括单站异常、UU 提示、路由异常和网络故障。");
        tip.SetToolTip(recovered,"已重新认证，且至少一项外网检测通过。");
        tip.SetToolTip(period,"选择日期和小时，可与右侧筛选条件一起使用。");
        tip.SetToolTip(byHour,"按本机时间显示当前小时和之前的 23 个小时。");
        tip.SetToolTip(byCheck,"按从旧到新的顺序显示最近 60 次已完成的检查。");
        settings.Visible=standalone;
        upgrade.Visible=false;
        settings.Click+=delegate{OpenSettings();};
        upgrade.Click+=async delegate{await UpdateBinary();};
        report.Click+=delegate{ShowReport();};
        remote.Click+=async delegate{await RemoteStatus();};
        all.Click+=delegate{Filter(0);};alerts.Click+=delegate{Filter(1);};recovered.Click+=delegate{Filter(2);};
        byHour.Click+=delegate{ChartMode(false);};byCheck.Click+=delegate{ChartMode(true);};
        periods.Font=text;period.Click+=delegate{ChooseHour();};
        test.Click+=async delegate{await CheckNow();};
        detail=new Label{BackColor=Ui.Surface,TextAlign=ContentAlignment.MiddleLeft,
            AutoEllipsis=true,UseMnemonic=false,ForeColor=Ui.HintInk};
        Place(detail,48,664,846,34,text,12);
        Place(showMore,914,665,96,32,bold,11);
        showMore.Click+=delegate{ShowReading();};
        InitGrid();InitSidebar();
        timer.Tick+=delegate{if(WindowState!=FormWindowState.Minimized){RefreshAppearance();Reload(false);}};
        Shown+=delegate{Ui.Title(this);Reload(true);timer.Start();};
        Activated+=delegate{if(!closing&&!busy && Visible && activity!=null)Reload(false);};
        FormClosing+=delegate(object o,FormClosingEventArgs e){
            if(busy&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
            else closing=true;
        };
    }
    void Place(Control c,int x,int y,int w,int h,Font f,int order){
        c.Bounds=Ui.Rect(Side+x,y,w,h);c.Font=f;c.TabIndex=order;Controls.Add(c);
    }
    void Reload(bool force){
        if(closing||IsDisposed)return;
        DateTime changed,rotation;
        try{
            changed=File.GetLastWriteTimeUtc(Journal.Current);
            rotation=File.GetLastWriteTimeUtc(Journal.Previous);
        }catch(IOException){changed=rotation=DateTime.MinValue;force=true;}
        catch(UnauthorizedAccessException){changed=rotation=DateTime.MinValue;force=true;}
#if UI_PREVIEW
        var now=UiTest.Now;
#else
        var now=DateTime.Now;
#endif
        bool reload=force || incomplete || activity==null || refreshed!=changed || older!=rotation;
        if(reload){
            bool a,b;
            var list=Journal.Read(Journal.Current,out a);
            list.AddRange(Journal.Read(Journal.Previous,out b));
            incomplete=a||b;
            data=list.ConvertAll(row=>new Reading(row));
            refreshed=changed;older=rotation;
        }
        if(reload || Activity.Floor(activity.Now)!=Activity.Floor(now) ||
           (now-activity.Now).Duration().TotalSeconds>30){
            Hover(-1);
            activity=new Activity(data,now);
            daily.AccessibleDescription=activity.Today.Summary;
            daily.Invalidate();
        }
        bool installedHere=Campus.Installed;
        installed=installedHere?Campus.InstalledVersion():"";
        upgrade.Visible=standalone && installedHere && Upgrade.Offered(installed);
        if(!busy)upgrade.Text="升级至 "+Campus.Version;
#if UI_PREVIEW
        proxy="未设手动代理";
#else
        proxy=Health.UserProxy();
#endif
        var current=StateFile.Current();
        status=Overview.Describe(installedHere,installed,current,data.FirstOrDefault(),now,now.ToUniversalTime());
        status.ShowCause(current,data);
        protection=new GuardInfo(installedHere,installed,GuardState.Current(),now);
        protection.Explain(status);
        settings.AccessibleDescription=protection.Summary;
        // A status update can race an append. Retry on the next refresh even
        // when the file timestamp did not advance (e.g. a transient lock).
        if(status.Item==null && current!=null && !current.Stale(now) && installed!="1.1.0.0")
            refreshed=DateTime.MinValue;
        AccessibleDescription=status.Headline+"  "+status.Subtitle+"  "+status.Foot+"  "+protection.Summary;
        if(reload)UpdateTable(true);
        Invalidate();
    }

    void OpenSettings(){
        if(busy)return;
        try{
            using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--settings"){
                UseShellExecute=true,Verb="runas"})){}
        }catch(System.ComponentModel.Win32Exception e){
            if(e.NativeErrorCode!=1223)MessageBox.Show(this,"无法打开设置，请检查管理员权限。");
        }catch(InvalidOperationException){MessageBox.Show(this,"未找到设置程序，请重新打开应用。");}
    }
    void SetBusy(bool state){
        busy=state;settings.Enabled=test.Enabled=upgrade.Enabled=remote.Enabled=!state;
    }
    async Task UpdateBinary(){
        if(busy)return;
        SetBusy(true);upgrade.Text="正在升级…";
        try{
            using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--upgrade"){
                    UseShellExecute=true,Verb="runas"})){
                if(p==null)throw new InvalidOperationException();
                await Task.Run(()=>p.WaitForExit());
                if(!closing && p.ExitCode!=0)MessageBox.Show(this,Upgrade.Error(p.ExitCode)+"\r\n代码 "+p.ExitCode,
                    "后台更新未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                else if(!closing)MessageBox.Show(this,"后台已更新至 v"+Campus.Version+"，原配置已保留。","更新完成");
            }
        }catch(System.ComponentModel.Win32Exception e){
            if(e.NativeErrorCode!=1223 && !closing)MessageBox.Show(this,"无法启动更新程序。");
        }catch(Exception){if(!closing)MessageBox.Show(this,"未能核实更新结果，请刷新版本和最新检查记录。");}
        finally{if(!closing){SetBusy(false);Reload(true);}}
    }
    async Task CheckNow(){
        if(busy)return;
        try{
            if(selected!=null){await RunCheck(selected);return;}
            var list=Adapter.Available();
            if(list.Length==0){MessageBox.Show(this,"没有已就绪的网络接口，请先检查网线和地址。","立即检测");return;}
            if(list.Length==1&&!list[0].IsVirtual){await RunCheck(list[0]);return;}
            var menu=new ContextMenuStrip{Font=text,ShowImageMargin=false};
            menu.Items.Add("选择检测网卡，本次不修改配置").Enabled=false;
            foreach(var item in list){
                var chosen=item;
                var entry=menu.Items.Add((item.IsVirtual?"[虚拟] ":"")+item.Label.Replace("&","&&"));
                entry.Click+=async delegate{await RunCheck(chosen);};
            }
            menu.Closed+=delegate{if(!closing && IsHandleCreated)BeginInvoke((Action)(()=>menu.Dispose()));};
            Ui.Menu(menu);menu.Show(test,new Point(0,test.Height+Ui.Px(4)));
        }catch{if(!closing)MessageBox.Show(this,"无法读取网卡，请稍后再试。");}
    }
    async Task RunCheck(Adapter adapter){
        if(busy || closing)return;
        SetBusy(true);test.Text="检测中…";
        try{
            var h=new Health();var watch=Stopwatch.StartNew();
            bool router=status!=null&&status.Item!=null&&status.Item.Action.Contains("共享路由");
            var target=chosenProfile??NetworkProfile.Select(adapter,router);
            int code=await Task.Run(()=>target==null?(router?16:15):Campus.Diagnose(target,h));
            if(!closing){
                var local=Reading.Local(h,code,watch.ElapsedMilliseconds);
                using(var view=new DiagnosticDialog(local,true))view.ShowDialog(this);
            }
        }catch{if(!closing)MessageBox.Show(this,"本次检测未完成，请检查网卡连接。");}
        finally{if(!closing){SetBusy(false);test.Text="立即检测";}}
    }
    async Task RemoteStatus(){
        if(busy||closing)return;
        SetBusy(true);remote.Text="检测中…";
        try{
            Reload(false);
            var displayed=status;
            var result=await Task.Run(()=>RemoteCheck.Inspect(displayed,StateFile.Current()));
            if(!closing)using(var dialog=new RemoteDialog(result))dialog.ShowDialog(this);
        }catch{if(!closing)MessageBox.Show(this,"未能完成远程自检，请稍后再试。");}
        finally{if(!closing){remote.Text="远程自检";SetBusy(false);}}
    }
    void ShowReport(bool today=false){
        if(activity==null)return;
        Reload(false);
        var snapshot=activity;
        string prefix=incomplete?"注意，部分历史文件暂时无法读取，以下统计仅覆盖已读取的记录。\r\n":"";
        if(protection!=null)prefix+=protection.Summary+"（当前设置）\r\n";
        using(var dialog=new ReportDialog(prefix+snapshot.Report(data,today?"":hour,today),hour!="",today))dialog.ShowDialog(this);
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            closing=true;
            timer.Dispose();periods.Dispose();tip.Dispose();
        }
        base.Dispose(disposing);
        if(disposing){
            if(art!=null)art.Dispose();
            foreach(var f in new[]{text,small,bold,title,brand,heading,value,mini,navFont,pageTitle})if(f!=null)f.Dispose();
        }
    }
}
