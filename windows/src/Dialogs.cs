using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

internal abstract class LocalDialog : Form {
    protected readonly Font body=Ui.Face(13),strong=Ui.Face(14,true),large=Ui.Face(21,true),small=Ui.Face(12);
    protected readonly Label note;
    protected readonly string summary;
    protected readonly ActionButton copy,done;
    protected LocalDialog(string title,string content,int width,int height){
        Text=title;summary=content;Shown+=delegate{Ui.Title(this);};
        FormBorderStyle=FormBorderStyle.FixedDialog;MinimizeBox=MaximizeBox=ShowInTaskbar=false;
        ShowIcon=false;StartPosition=FormStartPosition.CenterParent;AutoScaleMode=AutoScaleMode.None;
        ClientSize=Ui.Rect(0,0,width,height).Size;
        Font=body;BackColor=Ui.Canvas;DoubleBuffered=true;
        copy=ButtonAt("tool","复制摘要","copy",width-242,height-57,120);
        done=ButtonAt("solid","完成","",width-112,height-57,88);
        copy.Click+=delegate{CopyBrief();};
        done.DialogResult=DialogResult.OK;CancelButton=done;AcceptButton=done;
        note=LabelAt("",23,height-59,width-285,40,small,Ui.Muted,Ui.Canvas);
    }
    protected Label LabelAt(string caption,int x,int y,int w,int h,Font font,Color ink,Color back){
        var label=new Label{Text=caption,Font=font,Bounds=Ui.Rect(x,y,w,h),TextAlign=ContentAlignment.MiddleLeft,
            AutoEllipsis=true,ForeColor=ink,BackColor=back,UseMnemonic=false};
        Controls.Add(label);return label;
    }
    protected ActionButton ButtonAt(string kind,string caption,string glyph,int x,int y,int width){
        var button=new ActionButton(kind,caption,glyph){Font=strong,Bounds=Ui.Rect(x,y,width,36),BackColor=Ui.Canvas};
        Controls.Add(button);return button;
    }
    void CopyBrief(){
        try{Clipboard.SetText(summary);note.ForeColor=Ui.Green;note.Text="摘要已复制，请核对后再分享。";}
        catch{note.ForeColor=Ui.Danger;note.Text="剪贴板正忙，请稍后重试。";}
    }
    protected override void Dispose(bool disposing){
        base.Dispose(disposing);
        if(disposing)foreach(var f in new[]{body,strong,large,small})if(f!=null)f.Dispose();
    }
}

internal sealed class DiagnosticDialog : LocalDialog {
    readonly Reading item;
    readonly bool manual;
    readonly Color accent;
    internal DiagnosticDialog(Reading reading,bool local)
        :base(local?"即时检测结果":"检查详情",reading.Brief,600,528){
        item=reading;manual=local;
        accent=item.Pending?Ui.Blue:Ui.LevelColor(item.Level);
        string label=manual?"即时检测":"后台检查";
        LabelAt(label+"    /    "+item.Stamp+"    ·    "+item.Duration+"    ·    代码 "+item.Code,
            24,12,553,31,small,Ui.Muted,Ui.Canvas);
        LabelAt(item.Headline,84,61,468,35,large,Ui.Ink,Ui.Surface);
        LabelAt(item.Guidance,85,97,462,46,body,Ui.HintInk,Ui.Surface);
        Row(0,"校园网认证",item.Portal, "系统路由",item.RouteText);
        Row(1,"华为检测",item.A,"Apple 检测",item.B);
        Row(2,"UU 服务",item.UUText,"VPN 迹象",item.Vpn);
        Row(3,"代理进程",item.Proxy,"外网检测",item.Internet);
        LabelAt("处理记录",42,319,193,26,strong,Ui.Ink,Ui.Surface);
        LabelAt(item.Action,42,344,513,49,body,Ui.HintInk,Ui.Surface);
        LabelAt("UU 的 TCP 连接只能说明本机状态。检测到代理进程或虚拟网卡，无法据此确定断网原因。",
            24,410,551,44,small,Ui.Muted,Ui.Canvas);
        note.Text=manual?"本次仅检测，没有提交凭据或修改配置。":"复制内容仅包含本次诊断，不含账号或 IP。";
        ActiveControl=done;
    }
    void Row(int index,string label,string left,string other,string right){
        int y=164+index*36;
        LabelAt(label,43,y,98,31,body,Ui.Muted,Ui.Surface);
        LabelAt(left,142,y,137,31,strong,Ui.Ink,Ui.Surface);
        LabelAt(other,309,y,105,31,body,Ui.Muted,Ui.Surface);
        LabelAt(right,417,y,143,31,strong,Ui.Ink,Ui.Surface);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);if(item==null)return;
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        Ui.Box(g,Ui.Rect(22,49,556,353),15,Ui.Surface,Ui.Edge);
        Ui.Fill(g,Ui.Rect(41,64,35,35),12,Color.FromArgb(24,accent));
        Ui.Symbol(g,item.Pending?"clock":item.Level==0?"check":"warning",Ui.Px(48),Ui.Px(71),Ui.Px(21),accent);
        using(var pen=new Pen(Ui.Edge))foreach(int y in new[]{153,312})
            g.DrawLine(pen,Ui.Px(43),Ui.Px(y),Ui.Px(552),Ui.Px(y));
    }
}

internal sealed class ReportDialog : LocalDialog {
    internal ReportDialog(string text,bool oneHour,bool today=false):base("诊断报告",text,684,565){
        LabelAt(today?"今日概况":"诊断报告",24,17,300,35,large,Ui.Ink,Ui.Canvas);
        LabelAt((today?"今日零时至今":oneHour?"所选小时":"当前及之前 23 个小时")+"，含所有检查结果。报告保留时间和网络状态，不含账号、密码或 IP。",
            24,54,632,34,body,Ui.Muted,Ui.Canvas);
        var preview=new TextBox{Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,
            BorderStyle=BorderStyle.None,BackColor=Ui.Surface,ForeColor=Ui.Ink,Font=body,Text=summary,
            Bounds=Ui.Rect(39,112,607,357),AccessibleName="诊断报告预览",HideSelection=false};
        preview.HandleCreated+=delegate{Ui.ScrollTheme(preview);};
        Controls.Add(preview);preview.Select(0,0);
        var save=ButtonAt("tool","保存文本","save",310,508,120);
        save.Click+=delegate{SaveLocal();};
        note.Bounds=Ui.Rect(23,505,271,40);note.Text="仅在本机生成，分享前请核对内容。";
        ActiveControl=done;
    }
    void SaveLocal(){
        using(var dialog=new SaveFileDialog{
            Title="保存诊断报告",FileName="SZU-Reconnect-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt",
            DefaultExt="txt",Filter="文本文档 (*.txt)|*.txt",RestoreDirectory=true,AddExtension=true,OverwritePrompt=true}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            try{
                if(!string.Equals(Path.GetExtension(dialog.FileName),".txt",StringComparison.OrdinalIgnoreCase)){
                    note.ForeColor=Ui.Danger;note.Text="请选择 .txt 文本文件。";return;
                }
                if(File.Exists(dialog.FileName)&& (File.GetAttributes(dialog.FileName)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException();
                File.WriteAllText(dialog.FileName,summary,new UTF8Encoding(true));
                note.ForeColor=Ui.Green;note.Text="报告已保存到所选位置。";
            }catch{note.ForeColor=Ui.Danger;note.Text="保存失败，请换一个可写入的位置。";}
        }
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);Ui.Box(e.Graphics,Ui.Rect(22,95,640,392),14,Ui.Surface,Ui.Edge);
    }
}

internal sealed class RemoteDialog : LocalDialog {
    readonly RemoteCheck result;
    internal RemoteDialog(RemoteCheck info):base("远程自检",info.Summary,650,592){
        result=info;
        LabelAt(info.Headline,25,14,396,40,large,Ui.Ink,Ui.Canvas);
        LabelAt("检测于 "+info.At.ToString("HH:mm:ss"),505,18,136,32,small,Ui.Muted,Ui.Canvas);
        LabelAt("网络状态取自最近一次后台检查。UU 服务和当前电源计划在打开自检时读取。",
            25,54,601,24,body,Ui.Muted,Ui.Canvas);
        for(int i=0;i<info.Items.Count;i++){
            var item=info.Items[i];int y=96+i*75;
            LabelAt(item.Title,76,y,149,29,strong,Ui.Ink,Ui.Surface);
            LabelAt(item.Status,226,y,374,29,strong,Ui.LevelColor(item.Level),Ui.Surface);
            LabelAt(item.Advice,76,y+28,533,34,body,Ui.HintInk,Ui.Surface);
        }
        LabelAt("离开前可用手机移动网络试连一次。合盖、手动睡眠或断电仍可能使电脑离线。",
            25,478,597,42,small,Ui.Muted,Ui.Canvas);
        note.Text="只读自检，未修改网络、UU 或电源设置。";
        ActiveControl=done;
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);if(result==null)return;
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        Ui.Box(g,Ui.Rect(22,89,606,382),14,Ui.Surface,Ui.Edge);
        using(var pen=new Pen(Ui.Edge))for(int i=0;i<result.Items.Count;i++){
            var item=result.Items[i];int y=96+i*75;
            if(i>0)g.DrawLine(pen,Ui.Px(42),Ui.Px(y-7),Ui.Px(608),Ui.Px(y-7));
            var accent=Ui.LevelColor(item.Level);
            Ui.Fill(g,Ui.Rect(39,y+4,27,27),13,Color.FromArgb(22,accent));
            Ui.Symbol(g,item.Level==0?"check":"warning",Ui.Px(44),Ui.Px(y+9),Ui.Px(17),accent);
        }
    }
}
