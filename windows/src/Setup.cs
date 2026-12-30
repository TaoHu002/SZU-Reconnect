using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Drawing.Drawing2D;

internal sealed partial class Setup : Form {
    const int LeftEdge=435,FieldWidth=432;
    readonly ActionButton existing=new ActionButton("active","当前配置","shield");
    readonly ActionButton edit=new ActionButton("segment","更新账号密码","user");
    readonly GuardSwitch guard=new GuardSwitch();
    GuardInfo protection;
    bool hasSaved,editing,guardLoading;
    bool GuardChanged {get{return Maintain && protection!=null && protection.Available && guard.Checked!=protection.Enabled;}}
    string originalId;
    bool Maintain {get{return hasSaved && !editing;}}
    bool Switching {get{return Maintain && current!=null && !string.Equals(current.Id,originalId,StringComparison.OrdinalIgnoreCase);}}
    readonly ToolTip tips = new ToolTip{InitialDelay=350,ReshowDelay=100,AutoPopDelay=10000};
    readonly ContextMenuStrip picker = new ContextMenuStrip{ShowImageMargin=false,ShowCheckMargin=false};
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer{Interval=1500};
    readonly ActionButton select = new ActionButton("adapter","选择有线网卡");
    readonly ActionButton refresh = new ActionButton("link","刷新","refresh");
    readonly ActionButton save = new ActionButton("primary","保存并启用");
    readonly ActionButton history=new ActionButton("link","连接概览","pulse");
    readonly ActionButton remove = new ActionButton("remove","卸载并删除凭据");
    Entry user,pass,again;
    Adapter current;
    bool busy,closing;
    string note,checkLine,badge,detail;
    Color noteColor,badgeColor,badgeFill;
    Image scene;
    Font brand,title,intro,heading,body,caption,small,boldSmall,buttonFont;

    public Setup(){
        using(var g=CreateGraphics()){
            var room=Screen.FromPoint(Cursor.Position).WorkingArea;
            Ui.Scale=Math.Min(g.DpiX/96f,Math.Min((room.Width-24)/(float)HistoryView.WidthAt96,(room.Height-62)/(float)HistoryView.HeightAt96));
            Ui.Scale=Math.Max(.60f,Ui.Scale);
        }
        AutoScaleMode=AutoScaleMode.None;
        Text="SZU Reconnect  ·  连接设置";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        ClientSize=new Size(Ui.Px(902),Ui.Px(676));
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        DoubleBuffered=true;BackColor=Ui.Surface;
        brand=Ui.Face(18,true,"Segoe UI");title=Ui.Face(29,true);
        intro=Ui.Face(14);heading=Ui.Face(24,true);body=Ui.Face(14);
        caption=Ui.Face(14,true);small=Ui.Face(13);boldSmall=Ui.Face(13,true);buttonFont=Ui.Face(16,true);
        Font=body;
        using(var stream=typeof(Setup).Assembly.GetManifestResourceStream("campus.png"))
        using(var original=Image.FromStream(stream)){
            var bounds=Ui.Rect(0,0,452,678);
            scene=new Bitmap(original,bounds.Size);
        }
        user=new Entry("校园网账号","请输入校园网账号",false,tips);
        pass=new Entry("校园网密码","请输入校园网密码",true,tips);
        again=new Entry("确认密码","请再次输入密码",true,tips);
        Add(existing,439,92,210,33,boldSmall,0);Add(edit,653,92,210,33,boldSmall,1);
        existing.BackColor=edit.BackColor=Ui.Segment;
        existing.Click+=delegate{Mode(false);};edit.Click+=delegate{Mode(true);};
        Add(select,LeftEdge,124,FieldWidth,43,body,2);
        Add(refresh,809,91,58,30,small,3);
        Add(user,LeftEdge,207,FieldWidth,43,body,4);
        Add(pass,LeftEdge,290,FieldWidth,43,body,5);
        Add(again,LeftEdge,373,FieldWidth,43,body,6);
        Add(guard,LeftEdge,428,FieldWidth,58,body,7);
        guard.CheckedChanged+=delegate{
            if(guardLoading||busy)return;
            SaveCaption();Message();
        };
        tips.SetToolTip(guard,"双站持续超时 3 分钟且复核通过时，每次故障最多注销一次。可能中断远程连接。关闭不影响常规掉线重连。");
        Add(save,LeftEdge,548,FieldWidth,48,buttonFont,8);
        Add(history,648,620,96,32,boldSmall,9);
        Add(remove,752,620,118,32,small,10);
        Add(statusText,432,616,215,42,small,11);
        select.AccessibleName="选择有线网卡";select.AccessibleRole=AccessibleRole.ButtonDropDown;
        AcceptButton=save;ActiveControl=select;
        picker.Font=body;
        select.Click+=delegate{picker.Show(select,new Point(0,select.Height+Ui.Px(3)));};
        select.KeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.KeyCode==Keys.Down){e.SuppressKeyPress=true;select.PerformClick();}
        };
        refresh.Click+=delegate{RefreshAdapters();};
        save.Click+=async delegate{await Submit();};
        history.Click+=delegate{
            if(!busy)using(var view=new HistoryView(current))view.ShowDialog(this);
        };
        remove.Click+=async delegate{await RemoveTask();};
        foreach(var field in new[]{user,pass,again}){
            field.Input.TextChanged+=delegate{if(!busy && current!=null)Message();};
        }
        Shown+=delegate{Ui.Title(this);Ui.Menu(picker);LoadMode();RefreshAdapters();UpdateStatus();timer.Start();};
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;else closing=true;};
        Deactivate+=delegate{if(!closing){pass.Mask(true);again.Mask(true);}};
        timer.Tick+=delegate{UpdateStatus();};
        LoadMode();Message();UpdateStatus();
    }

    void Add(Control c,int x,int y,int w,int h,Font f,int tab){
        c.Bounds=Ui.Rect(x,y,w,h);c.Font=f;c.TabIndex=tab;Controls.Add(c);
    }
    void LoadMode(){
        originalId=null;
        if(Campus.Installed && File.Exists(Campus.Key) && File.Exists(Campus.AdapterFile)){
            try{
                string id=File.ReadAllText(Campus.AdapterFile).Trim();
                Guid nic;
                if(Guid.TryParse(id,out nic))originalId=id;
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        hasSaved=originalId!=null;
        editing=false;
        RefreshProtection(true);
        SetLayout();
    }
    void RefreshProtection(bool reset){
        bool pending=GuardChanged;
        var next=new GuardInfo(hasSaved,hasSaved?Campus.InstalledVersion():"",GuardState.Current(),DateTime.Now);
        if(!reset && protection!=null && protection.Summary==next.Summary)return;
        protection=next;
        guardLoading=true;
        if(reset || (Maintain && (!pending || !next.Available)))guard.Checked=next.Enabled;
        guardLoading=false;
        guard.AccessibleDescription=hasSaved?next.Summary:"可选。自动注销可能中断远程连接。";
        SaveCaption();
        if(!reset && pending!=GuardChanged)Message();
        Invalidate();
    }
    void Mode(bool update){
        if(busy || editing==update)return;
        editing=update;
        RefreshProtection(true);
        if(!editing)ClearInputs();
        SetLayout();
        if(current!=null)Message();
        if(editing)user.Input.Focus();else select.Focus();
    }
    void ClearInputs(){
        foreach(var entry in new[]{user,pass,again}){
            entry.Input.Clear();entry.Invalid=false;entry.Mask(true);entry.Invalidate();
        }
    }
    void SetLayout(){
        existing.Visible=edit.Visible=hasSaved;
        existing.Kind=editing?"segment":"active";edit.Kind=editing?"active":"segment";
        existing.Invalidate();edit.Invalidate();
        select.Top=Ui.Px(hasSaved?161:124);
        refresh.Top=Ui.Px(hasSaved?129:92);
        int i=1;
        foreach(var field in new[]{user,pass,again}){
            field.Top=Ui.Px(hasSaved?161+i*74:124+i*83);
            field.Visible=!Maintain;i++;
        }
        SaveCaption();Invalidate();
    }
    void SaveCaption(){
        guard.Enabled=!busy && !Switching && (!Maintain || (protection!=null && protection.Available));
        save.Enabled=!busy && (GuardChanged || current!=null);
        select.Enabled=!busy && !GuardChanged && (current!=null || picker.Items.Count>0);
        refresh.Enabled=edit.Enabled=!busy && !GuardChanged;
        save.Text=busy?"正在处理…":GuardChanged?"保存重登设置":Maintain?(Switching?"保存并切换网卡":"立即检测所选网卡"):
            Campus.Installed?"保存新配置":"保存并启用";
    }
    void Message(string text=null,bool error=false){
        if(text==null && GuardChanged)text="保存后仅变更保护性重登，不修改账号、网卡和重试记录。";
        if(text==null && current!=null && current.IsVirtual){text="当前为虚拟网卡，请确认它可直连校园网。";error=true;}
        if(text==null && current==null && IsHandleCreated){text="等待有线网卡就绪，请检查网线并刷新。";error=true;}
        note=text??(Maintain?(Switching?"只更换网卡，保留原账号、密码和重试次数。":"本次只读检测不会提交密码或改动后台。"):
            hasSaved?"新配置保存成功后才会替换原有账号和密码。":"保存后开机自动运行，关闭窗口不影响后台。");
        noteColor=error?Ui.Danger:text==null?Ui.HintInk:Ui.Blue;
        statusText.AccessibleDescription=note;
        Invalidate(Ui.Rect(430,495,442,48));
    }
    void Pick(Adapter item){
        current=item;select.Text=item!=null?item.Label:"未检测到有线网卡";
        select.Enabled=!busy && (item!=null||picker.Items.Count>0);save.Enabled=!busy && item!=null;
        select.AccessibleDescription=select.Text;
        SaveCaption();tips.SetToolTip(select,select.Text);
        if(item==null)Message("请接好校园网网线，获取 IPv4 地址后点击刷新。",true);
        else Message();
    }
    void RefreshAdapters(){
        try{
            string chosen=current==null?null:current.Id;
            if(chosen==null)chosen=originalId;
            var list=Adapter.Available();
            while(picker.Items.Count>0)picker.Items[0].Dispose();
            Adapter best=null;
            foreach(var adapter in list){
                if((chosen==null && best==null && !adapter.IsVirtual) || string.Equals(adapter.Id,chosen,StringComparison.OrdinalIgnoreCase))best=adapter;
                var item=new ToolStripMenuItem(adapter.Label.Replace("&","&&"));
                item.AutoSize=false;item.Size=new Size(Math.Max(select.Width,Math.Min(Ui.Px(620),
                    TextRenderer.MeasureText(item.Text,body).Width+Ui.Px(30))),Ui.Px(36));
                item.ToolTipText=adapter.Label;
                item.Click+=delegate{Pick(adapter);if(Maintain)select.Focus();else user.Input.Focus();};
                picker.Items.Add(item);
            }
            Pick(best);
            if(best==null && list.Length>0){
                select.Text="请手动选择有线网卡";select.AccessibleDescription=select.Text;
                SaveCaption();tips.SetToolTip(select,select.Text);
                Message(chosen!=null?"原网卡不可用，未切换网卡。请检查网线。":"仅发现虚拟网卡，请确认后再选择。",true);
            }
        }catch(Exception e){Pick(null);Error(e);}
    }
    void UpdateStatus(){
        bool installed=Campus.Installed;
        if(!busy)RefreshProtection(false);
        remove.Visible=installed;
        remove.Enabled=installed&&!busy;
        string label="未启用", line="v"+Campus.Version+"   ·   非官方工具", status="";
        Color ink=Ui.Muted, fill=Ui.Canvas;
        if(installed){
            label="待检查";line="正在等待后台检查…";
            int code; DateTime time;
            var snapshot=StateFile.Current();
            if(snapshot!=null){
                code=snapshot.Code;time=snapshot.At;
                string value=Campus.Explain(code);
                line="检查时间  "+time.ToString("MM-dd HH:mm:ss");
                status=line+"  "+value;
                if(snapshot.Ahead(DateTime.Now)){
                    label="时间异常";line="请核对电脑的日期和时间";ink=Ui.Amber;fill=Ui.WarningTint;
                }else if(snapshot.Stale(DateTime.Now)){
                    label="状态过期";line="超过 3 分钟未更新，请查任务";
                    ink=Ui.Amber;fill=Ui.WarningTint;
                }else if(snapshot.Paused && code!=20){
                    label="已暂停";line="等待手动确认  ·  "+time.ToString("HH:mm:ss");
                    ink=Ui.Amber;fill=Ui.WarningTint;
                }else if(code==0||code==1){
                    label=code==0?"已在线":"已重连";
                    ink=Ui.Green;fill=Ui.GoodTint;
                }else{
                    bool waiting=code==21||code==22||((code==13||code==14) && snapshot.Attempts>0);
                    label=code==20?"重连中":waiting?"待重试":code==23||code==48?"已暂停":
                        code==41||code==46?"DNS 异常":code==45?"外网可用":
                        code>=40&&code<=44?"外网异常":"待连接";
                    line=waiting?snapshot.RetryNote(DateTime.UtcNow,Overview.FixedInterval(Campus.InstalledVersion())):Health.Result(code)+"  ·  "+time.ToString("HH:mm:ss");
                    ink=Ui.Amber;fill=Ui.WarningTint;
                }
            }
        }
        if(badge!=label||checkLine!=line||detail!=status){
            badge=label;checkLine=line;detail=status;badgeColor=ink;badgeFill=fill;
            tips.SetToolTip(statusText,status);
            statusText.Text=line;statusText.AccessibleName="重连状态 "+label+" "+line;
            Invalidate(Ui.Rect(734,15,140,49));
        }
    }
    readonly Label statusText=new Label{TextAlign=ContentAlignment.MiddleLeft,ForeColor=Ui.Muted,AutoEllipsis=true,UseMnemonic=false};
    void Busy(bool state){
        busy=state;pass.Mask(true);again.Mask(true);
        foreach(Control c in new Control[]{user,pass,again,refresh,remove,history,existing,edit})c.Enabled=!state;
        select.Enabled=!state && picker.Items.Count>0;save.Enabled=!state && current!=null;
        history.Enabled=!state;SaveCaption();
    }
    void Error(Exception e){
        Message("操作未完成，请检查配置后重试。",true);
        MessageBox.Show(this,"操作未完成。反馈时只需提供错误代码，请勿透露账号或密码。\r\n"+
            e.GetType().Name+"  0x"+e.HResult.ToString("X8"),"配置提示",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    void Invalid(Entry field,string message){
        field.Invalid=true;field.Invalidate();field.Input.Focus();Message(message,true);
    }
    async Task UseExisting(){
        string id=current.Id,address=current.Address,original=originalId;
        bool change=Switching;
        try{
            Busy(true);
            if(!change){
                Message("正在检查所选网卡、外网和 UU 服务…");
                var h=new Health();var watch=Stopwatch.StartNew();
                int code=await Task.Run(()=>Campus.Diagnose(id,h));
                if(closing)return;
                var result=Reading.Local(h,code,watch.ElapsedMilliseconds);
                using(var dialog=new DiagnosticDialog(result,true))dialog.ShowDialog(this);
                if(!closing)Message();
                return;
            }
            Message("正在验证新网卡能否访问深大认证服务…");
            int check=await Task.Run(()=>Campus.CheckAdapter(id));
            if(closing)return;
            if((check!=0 && check!=11) || address!=Campus.GetIP()){
                Message("新网卡未通过检查，原配置保持不变。请刷新网卡。",true);return;
            }
            await Task.Run(()=>Installation.ChangeAdapter(original,id,address));
            if(closing)return;
            LoadMode();RefreshAdapters();
            Message("网卡已切换，原账号和密码已保留。");
        }catch(InvalidDataException){if(!closing)Message("重试记录无效，请先手动登录后再试。",true);}
        catch(InvalidOperationException){if(!closing)Message("后台或配置已变化，请重新打开设置核实。",true);}
        catch(Exception ex){if(!closing)Error(ex);}
        finally{if(!closing){Busy(false);UpdateStatus();}}
    }
    bool ConfirmGuard(){
        return MessageBox.Show(this,"开启后，若校园网显示在线但双站持续超时至少 3 分钟，后台会在凭据已验证并通过多项复核后尝试注销本机并重新登录，每次故障最多一次。认证和双站连续正常 3 分钟后，才会处理下一次故障。\r\n\r\n这可能中断 UU、VPN 和下载。若登录失败，可能需要现场恢复。确定开启吗？",
            "开启保护性重登",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    }
    async Task ApplyGuard(){
        bool enabled=guard.Checked;
        if(enabled && !ConfirmGuard())return;
        try{
            Busy(true);
            await Task.Run(()=>Installation.SetGuard(enabled));
            if(closing)return;
            RefreshProtection(true);
            if(!protection.Available || protection.Enabled!=enabled){
                Message("保护状态尚未确认，请核实后台版本及设置。",true);return;
            }
            Message(enabled?"已开启保护性重登，仍需满足凭据和线路检查。":"已关闭保护性重登。常规掉线重连不受影响。");
        }catch(Exception ex){if(!closing)Error(ex);}
        finally{if(!closing){Busy(false);UpdateStatus();}}
    }
    async Task Submit(){
        if(busy)return;
        if(GuardChanged){await ApplyGuard();return;}
        if(current==null)return;
        if(Maintain){await UseExisting();return;}
        if(user.Input.Text.Length>128){Invalid(user,"账号过长，请检查输入内容。");return;}
        if(pass.Input.Text.Length>128){Invalid(pass,"密码过长，请检查输入内容。");return;}
        if(user.Input.Text.Trim()==""){Invalid(user,"请输入校园网账号。");return;}
        if(pass.Input.Text==""){Invalid(pass,"请输入校园网密码。");return;}
        if(again.Input.Text.Length>128){Invalid(again,"确认密码过长，请检查输入内容。");return;}
        if(pass.Input.Text!=again.Input.Text){Invalid(again,"两次输入的密码不一致，请重新确认。");return;}
        bool enabled=guard.Checked;
        if(enabled && !protection.Enabled && !ConfirmGuard())return;
        string id=current.Id,expectedAddress=current.Address;
        try{
            Busy(true);Message("正在核对所选网卡与深大认证服务…");
            int check=await Task.Run(()=>Campus.CheckAdapter(id));
            if(closing)return;
            if(check!=0 && check!=11){
                Message("无法访问深大认证页，请检查网线和所选网卡。代码 "+check,true);return;
            }
            if(expectedAddress!=Campus.GetIP()){
                Message("网卡地址已变化，请刷新网卡后重试。",true);return;
            }
            string login=user.Input.Text.Trim(),pw=pass.Input.Text;
            await Task.Run(()=>Installation.Install(login,pw,id,expectedAddress,enabled));
            if(closing)return;
            ClearInputs();LoadMode();
            Message(check==0&&!protection.Verified?"已启用。当前在线，密码需等下次认证时验证。":"已启用，请稍后在连接概览中查看结果。");UpdateStatus();
        }catch(Exception e){if(!closing)Error(e);}
        finally{if(!closing){Busy(false);UpdateStatus();}}
    }
    async Task RemoveTask(){
        if(busy||!Campus.Installed)return;
        if(MessageBox.Show(this,"将停止自动重连并删除这台电脑上保存的校园网凭据。确定卸载吗？","确认卸载",
            MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        try{
            Busy(true);Message("正在等待后台检查结束并移除配置…");
            await Task.Run((Action)Installation.Uninstall);
            if(closing)return;
            ClearInputs();LoadMode();
            RefreshAdapters();Message("已卸载并删除本机凭据。");UpdateStatus();
        }catch(Exception e){if(!closing)Error(e);}
        finally{if(!closing){Busy(false);UpdateStatus();}}
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            closing=true;timer.Dispose();picker.Dispose();tips.Dispose();
            if(scene!=null)scene.Dispose();
        }
        base.Dispose(disposing);
        if(disposing)foreach(var font in new[]{brand,title,intro,heading,body,caption,small,boldSmall,buttonFont})
            if(font!=null)font.Dispose();
    }
}
