using System.Linq;
using System;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Reflection;

#if UI_PREVIEW
class UiTest {
    internal static readonly string Sandbox=Path.Combine(Environment.CurrentDirectory,"mock-"+Guid.NewGuid().ToString("N"));
    internal static float Zoom=1.25f;
    internal static readonly DateTime Now=new DateTime(2026,12,26,21,39,16);
    static Button Button(Form f,string name){return f.Controls.OfType<Button>().Single(b=>b.Text==name);}
    static void Preview(Form f,string name){
        using(f){f.Opacity=0;f.ShowInTaskbar=false;f.Show();Snap(f,name);f.Close();}
    }
    static T Field<T>(Form f,string name){return (T)typeof(Setup).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);}
    static void Run(Form f,string name){typeof(Setup).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,null);}
    static void Snap(Form f,string name){
        Application.DoEvents();
        using(var image=new Bitmap(f.ClientSize.Width,f.ClientSize.Height)){
            using(var full=new Bitmap(f.Width,f.Height)){
                f.DrawToBitmap(full,new Rectangle(0,0,f.Width,f.Height));
                var p=f.PointToScreen(Point.Empty);
                using(var g=Graphics.FromImage(image))g.DrawImageUnscaled(full,f.Left-p.X,f.Top-p.Y);
            }
            image.Save(Path.Combine(Environment.CurrentDirectory,name+".png"));
        }
    }
    [STAThread] static void Main(string[] args){try {if(args.Length>0)Zoom=int.Parse(args[0])/100f; if(Zoom<.60f||Zoom>2.5f)throw new ArgumentOutOfRangeException("scale"); RunAll(); } catch(Exception ex){Console.WriteLine(ex.Message+" "+ex.StackTrace);Environment.ExitCode=1;} } static void RunAll(){
        Ui.LoadAppearance();
        Application.ThreadException+=(o,a)=>{Console.WriteLine(a.Exception.Message+" "+a.Exception.StackTrace);Environment.ExitCode=1;}; Application.EnableVisualStyles();
        if(Campus.Dir!=Sandbox || Directory.Exists(Sandbox))throw new Exception("refuse");
        Directory.CreateDirectory(Campus.Dir);
        Console.WriteLine("Preview scenario");
        var now=Now;
        File.Copy(Application.ExecutablePath,Campus.Binary,true);
        File.WriteAllText(Campus.State,now.ToString("yyyy-MM-dd HH:mm:ss")+"|0|0|0");
            var log=new System.Collections.Generic.List<string>();
            for(int i=1439;i>=0;i--){
                var h=new Health{Portal="在线",A=Health.Good,B=Health.Good,Route="所选网卡",UU="已有连接",Vpn="虚拟网卡开",Proxy="发现进程"};
                int c=0;
                if(i==23){c=1;h.Note("确认掉线，认证第 1 次");h.Note("已重新认证");}
                if(i==9||i==198){h.B=Health.Timeout;}
                if(i==455||i==830){c=45;h.Portal=Health.Timeout;h.Note("复查认证");}
                if(i>999 && i<1101)continue;
                if(i==134||i==135){c=41;h.A=h.B=Health.DnsError;h.UU="未见 TCP";h.Note("认证在线但外网未通");}
                log.Add(Journal.Line(h,c,now.AddMinutes(-i).ToString("yyyy-MM-dd HH:mm:ss"),i==9||i==198?6101:227+i%223));
            }
            File.WriteAllLines(Journal.Current,log);
            using(var v=new HistoryView(null)){
                v.Opacity=0;v.ShowInTaskbar=false;v.Show();Application.DoEvents();
                var grid=(DataGridView)v.Controls.OfType<DataGridView>().Single();
                if(grid.RowCount!=log.Count)throw new Exception("Missing rows "+grid.RowCount);
                Snap(v,"overview");
                var buttons=v.Controls.OfType<ActionButton>();
                var themeDark=buttons.Single(b=>b.Glyph=="moon");
                var themeLight=buttons.Single(b=>b.Glyph=="sun");
                themeDark.PerformClick();
                if(!Ui.Dark)throw new Exception("dark theme");
                Snap(v,"dark");
                Button(v,"检查记录").PerformClick();
                if(grid.Height<Ui.Px(510)||Button(v,"按小时").Visible)throw new Exception("full table");
                Snap(v,"dark-history");
                themeLight.PerformClick();
                if(Ui.Dark)throw new Exception("light theme");
                Snap(v,"history");
                var search=v.Controls.OfType<PromptBox>().Single();
                search.Text="dns";
                if(grid.RowCount!=2)throw new Exception("DNS result "+grid.RowCount);
                Snap(v,"search");
                themeDark.PerformClick();Snap(v,"dark-search");themeLight.PerformClick();
                search.Text="#45";
                if(grid.RowCount!=2)throw new Exception("exact code");
                search.Text="invalid query";
                if(grid.RowCount!=0)throw new Exception("empty search");
                Snap(v,"no-matches");
                Button(v,"连接概览").PerformClick();
                if(grid.RowCount!=log.Count||search.Text!=""||search.Visible)throw new Exception("hidden filter");
                buttons.Single(b=>b.Glyph=="system").PerformClick();
                if(Ui.Mode!="system")throw new Exception("system theme");
                var btn=Button(v,"需关注");
                btn.PerformClick();
                if(grid.RowCount!=6)throw new Exception("Warning filter "+grid.RowCount);
                Snap(v,"warning");
                var click=typeof(HistoryView).GetMethod("OnMouseClick",BindingFlags.NonPublic|BindingFlags.Instance);
                Action<int,int> hit=(i,n)=>click.Invoke(v,new object[]{new MouseEventArgs(MouseButtons.Left,1,Ui.Px(HistoryView.Side+48+(i+.5f)*960/n),Ui.Px(359),0)});
                hit(22,24);
                if(grid.RowCount!=60)throw new Exception("hour filter "+grid.RowCount);
                btn.PerformClick();Snap(v,"hour-empty");
                if(grid.RowCount!=0)throw new Exception("hour empty "+grid.RowCount);
                Button(v,"最近 60 次").PerformClick();
                hit(50,60);
                if(grid.RowCount!=6 || grid.CurrentCell.RowIndex!=0)throw new Exception("warning hit");
                hit(39,60);
                if(grid.RowCount!=log.Count || grid.CurrentCell.RowIndex!=20)throw new Exception("all hit");
                Snap(v,"hit");
                Button(v,"重连成功").PerformClick();
                if(grid.RowCount!=1 || (string)grid[1,0].Value!="重连成功")throw new Exception("reconnect filter");
                Button(v,"全部").PerformClick();
                grid.CurrentCell=grid[1,134];Application.DoEvents();
                if(!v.Controls.OfType<Label>().Single().Text.Contains("DNS"))throw new Exception("row details");
                Snap(v,"dns-history");
                Button(v,"按小时").PerformClick();
                var list=Journal.Read(Journal.Current).ConvertAll(r=>new Reading(r));
                var summary=new Activity(list,now);
                var info=RemoteCheck.Evaluate(now,StateFile.Current(),list[0],new Health{UU="已有连接"},"自动",
                    new PowerPlan{Sleep=0,Hibernate=0,Source="接通电源"});
                Preview(new RemoteDialog(info),"remote");
                Preview(new RemoteDialog(RemoteCheck.Evaluate(now,StateFile.Current(),list[0],new Health{UU="服务停止"},
                    "已禁用",new PowerPlan{Sleep=900,Hibernate=3600,Source="使用电池"})),"remote-alert");
                Preview(new DiagnosticDialog(list[134],false),"incident");
                Preview(new DiagnosticDialog(list[0],true),"manual");
                Preview(new ReportDialog(summary.Report(list,""),false),"report");
                themeDark.PerformClick();
                Preview(new RemoteDialog(info),"dark-remote");
                Preview(new DiagnosticDialog(list[134],false),"dark-incident");
                Preview(new ReportDialog(summary.Report(list,""),false),"dark-report");
                themeLight.PerformClick();
                var refreshView=typeof(HistoryView).GetMethod("Reload",BindingFlags.NonPublic|BindingFlags.Instance);
                File.WriteAllText(Journal.Previous,log[0]+Environment.NewLine);
                using(File.Open(Journal.Previous,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                    refreshView.Invoke(v,new object[]{true});
                    if(grid.RowCount!=log.Count)throw new Exception("locked history");
                }
                refreshView.Invoke(v,new object[]{false});
                if(grid.RowCount!=log.Count+1)throw new Exception("unlocked history");
                File.Delete(Journal.Previous);
                foreach(var item in new[]{list[134],list[9],list[455],list[23]}){
                    var r=log[log.Count-1-(int)(now-item.Time).TotalMinutes].Split('\t');
                    r[0]=now.ToString(Journal.Stamp);
                    File.WriteAllText(Journal.Current,string.Join("\t",r)+"\r\n");
                    File.WriteAllText(Campus.State,r[0]+"|"+r[1]+"|0|0");
                    refreshView.Invoke(v,new object[]{true});Snap(v,"state-"+r[1]);
                }
                // Simulated VPN outage with a stable NIC and delayed retries.
                var simulated=new System.Collections.Generic.List<string>(log.Take(log.Count-5));
                for(int age=4;age>=0;age--){
                    var h=new Health{Portal="未登录",Vpn="虚拟网卡开",Proxy="发现进程",UU="已有连接"};
                    if(age==4)h.Note("网卡 DNS 复查，确认掉线，认证第 3 次，认证请求超时，延迟复查，复查未登录，间隔 20 分钟");
                    else h.Note("按间隔等待重试");
                    simulated.Add(Journal.Line(h,age==4?22:21,now.AddMinutes(-age).ToString(Journal.Stamp),age==4?14825:206+age));
                }
                File.WriteAllLines(Journal.Current,simulated);
                File.WriteAllText(Campus.State,now.ToString(Journal.Stamp)+"|21|4|"+now.ToUniversalTime().AddMinutes(-4).Ticks);
                refreshView.Invoke(v,new object[]{true});
                if(!v.AccessibleDescription.Contains("16 分钟") || v.AccessibleDescription.Contains("暂停"))throw new Exception("retry stage");
                Snap(v,"retry");
                var failure=new Reading(simulated[simulated.Count-5].Split('\t'));
                Preview(new DiagnosticDialog(failure,false),"retry-detail");
                themeDark.PerformClick();Snap(v,"dark-retry");
                Preview(new DiagnosticDialog(failure,false),"dark-retry-detail");
                themeLight.PerformClick();
                File.WriteAllText(Campus.State,now.AddMinutes(-12).ToString("yyyy-MM-dd HH:mm:ss")+"|0|0|0");
                refreshView.Invoke(v,new object[]{true});
                if(!v.AccessibleDescription.Contains("过期"))throw new Exception("stale dashboard");
                File.WriteAllText(Journal.Current,"broken");
                refreshView.Invoke(v,new object[]{true});
                Snap(v,"empty");v.Close();
            }
            File.Delete(Campus.Binary);File.Delete(Campus.State);
        Ui.UseAppearance("dark",false);
        Preview(new Setup(),"dark-setup");
        Ui.UseAppearance("light",false);
        using(var f=new Setup()){
            f.ShowInTaskbar=false;f.Opacity=0;f.Show();Application.DoEvents();
            var save=Field<ActionButton>(f,"save");
            var select=Field<ActionButton>(f,"select");
            var user=Field<Entry>(f,"user");var pw=Field<Entry>(f,"pass");var check=Field<Entry>(f,"again");
            var refresh=Field<ActionButton>(f,"refresh");
            refresh.PerformClick();Application.DoEvents();
            var list=Field<ContextMenuStrip>(f,"picker");
            if(list.Items.Count==0)throw new Exception("empty picker");
            list.Items[0].PerformClick();
            if(!select.Text.Contains(Field<Adapter>(f,"current").Address))throw new Exception("pick failed");
            refresh.PerformClick();Application.DoEvents();
            if(!save.Enabled)throw new Exception("Missing adapter");
            select.Text="以太网  ·  192.0.2.1  ·  Gigabit Ethernet";
            select.Focus();Snap(f,"new-setup");
            save.PerformClick();
            if(!user.Invalid)throw new Exception("Missing user validation");
            user.Input.Text=new string('u',150);save.PerformClick();
            if(!user.Invalid)throw new Exception("length validation");
            user.Input.Text="student";pw.Input.Text="demo";check.Input.Text="other";
            pw.Eye.PerformClick();
            if(pw.Input.UseSystemPasswordChar)throw new Exception("eye failed");
            typeof(Setup).GetMethod("OnDeactivate",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(f,new object[]{EventArgs.Empty});
            if(!pw.Input.UseSystemPasswordChar)throw new Exception("mask failed");
            save.PerformClick();
            if(!check.Invalid)throw new Exception("Missing mismatch validation");
            Snap(f,"new-error");
            user.Input.Clear();pw.Input.Clear();check.Input.Clear();select.Focus();
            File.WriteAllText(Campus.Binary,"sample");
            File.WriteAllText(Campus.State,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"|0|0|0");
            Run(f,"UpdateStatus");Snap(f,"new-online");
            File.WriteAllText(Campus.State,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"|41|0|0");
            Run(f,"UpdateStatus");Snap(f,"dns");
            File.WriteAllText(Campus.State,DateTime.Now.AddMinutes(-10).ToString("yyyy-MM-dd HH:mm:ss")+"|0|0|0");
            Run(f,"UpdateStatus");Snap(f,"new-stale");
            if(Field<string>(f,"badge")!="状态过期")throw new Exception("stale failed");
            File.WriteAllText(Campus.State,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"|23|3|"+DateTime.UtcNow.Ticks);
            Run(f,"UpdateStatus");Snap(f,"new-paused");
            if(Field<string>(f,"badge")!="已暂停")throw new Exception("pause failed");
            Directory.CreateDirectory(Campus.Vault);
            File.WriteAllText(Campus.Key,"synthetic");
            File.WriteAllText(Campus.AdapterFile,"00000000-0000-0000-0000-000000000010");
            File.WriteAllText(Campus.State,Journal.Now()+"|0|0|0");Run(f,"UpdateStatus");
            Run(f,"LoadMode");Run(f,"RefreshAdapters");
            if(pw.Visible || !save.Text.Contains("检测"))throw new Exception("stored mode");
            Snap(f,"saved");
            list.Items[1].PerformClick();Application.DoEvents();
            if(!save.Text.Contains("切换"))throw new Exception("switch adapter");
            Snap(f,"switch");
            Button(f,"更新账号密码").PerformClick();
            if(!pw.Visible)throw new Exception("edit mode");
            Snap(f,"edit");
            pw.Input.Text="temporary";Button(f,"当前配置").PerformClick();
            if(pw.Visible || pw.Input.Text.Length!=0)throw new Exception("clear inactive field");
            File.Delete(Campus.Key);File.Delete(Campus.AdapterFile);Directory.Delete(Campus.Vault,false);
            File.Delete(Campus.Binary);File.Delete(Campus.State);Run(f,"LoadMode");
            typeof(Setup).GetMethod("Pick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,new object[]{null});
            Run(f,"UpdateStatus");
            if(save.Enabled)throw new Exception("must disable save when no NIC");
            Snap(f,"new-missing");
            if(!f.IsDisposed)f.Close();
            File.Delete(Journal.Current);
            Directory.Delete(Sandbox,false);
            Console.WriteLine("UI checks OK "+Zoom);
        }
    }
}

#endif
