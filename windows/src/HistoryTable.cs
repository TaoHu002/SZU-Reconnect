using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class HistoryView {
    sealed class Grid:DataGridView {
        internal Grid(){
            DoubleBuffered=true;
            VerticalScrollBar.HandleCreated+=delegate{SetScrollTheme();};
        }
        internal void SetScrollTheme(){Ui.ScrollTheme(VerticalScrollBar);}
    }
    readonly Grid table=new Grid();
    int filter,windowCount,attention;
    string hour="";
    bool updating;
    Reading SelectedRow {
        get {
            var cell=table.CurrentCell;
            return cell!=null && cell.RowIndex>=0 && cell.RowIndex<rows.Count?rows[cell.RowIndex]:null;
        }
    }
    void InitGrid(){
        Place(table,43,478,970,181,text,10);
        table.AccessibleName="检查记录，按回车查看当前行详情";
        table.BorderStyle=BorderStyle.None;
        table.AllowUserToAddRows=table.AllowUserToDeleteRows=table.AllowUserToResizeRows=table.AllowUserToResizeColumns=false;
        table.ReadOnly=true;table.MultiSelect=false;table.VirtualMode=true;
        table.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
        table.RowHeadersVisible=table.EnableHeadersVisualStyles=false;
        table.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        table.ColumnHeadersHeight=Ui.Px(31);
        table.RowTemplate.Height=(table.Height-table.ColumnHeadersHeight)/5;
        table.ScrollBars=ScrollBars.Vertical;
        table.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
        table.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        table.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
        table.DefaultCellStyle.ForeColor=Ui.Ink;
        table.DefaultCellStyle.Padding=new Padding(Ui.Px(6),0,0,0);
        table.DefaultCellStyle.SelectionForeColor=Ui.Ink;
        table.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{
            BackColor=Ui.Canvas,ForeColor=Ui.Muted,Font=small,SelectionBackColor=Ui.Canvas,SelectionForeColor=Ui.Muted};
        string[] names={"检查时间","检查结果","校园认证","华为检测","Apple 检测","UU 服务","系统路由","耗时"};
        int[] widths={145,144,100,101,111,118,106,91};
        for(int i=0;i<names.Length;i++)table.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=names[i],
            FillWeight=widths[i],SortMode=DataGridViewColumnSortMode.NotSortable});
        table.CellValueNeeded+=delegate(object sender,DataGridViewCellValueEventArgs e){
            if(e.RowIndex<0||e.RowIndex>=rows.Count)return;
            var r=rows[e.RowIndex];
            switch(e.ColumnIndex){
                case 0:e.Value=r.Stamp.Substring(5);break;
                case 1:e.Value=r.Summary;break;
                case 2:e.Value=r.Portal;break;
                case 3:e.Value=r.A;break;
                case 4:e.Value=r.B;break;
                case 5:e.Value=r.UUText;break;
                case 6:e.Value=r.Route;break;
                case 7:e.Value=r.Duration;break;
            }
        };
        table.CellFormatting+=delegate(object sender,DataGridViewCellFormattingEventArgs e){
            if(e.RowIndex<0 || e.RowIndex>=rows.Count)return;
            var r=rows[e.RowIndex];
            Color ink=Ui.Ink;
            if(e.ColumnIndex==1){
                ink=r.Pending?Ui.Blue:Ui.LevelColor(r.Level);
                e.CellStyle.Font=bold;
            }
            if(e.ColumnIndex==0||e.ColumnIndex==7)ink=Ui.Muted;
            if((e.ColumnIndex==3&&r.A!=Health.Skip&&r.A!=Health.Good) ||
               (e.ColumnIndex==4&&r.B!=Health.Skip&&r.B!=Health.Good) ||
               (e.ColumnIndex==5&&r.UuWarning) || (e.ColumnIndex==6&&r.RouteWarning))ink=Ui.Amber;
            e.CellStyle.ForeColor=e.CellStyle.SelectionForeColor=ink;
        };
        table.CurrentCellChanged+=delegate{if(!closing&&!updating)DescribeRow();};
        table.CellDoubleClick+=delegate(object sender,DataGridViewCellEventArgs e){if(e.RowIndex>=0)ShowReading();};
        table.KeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;ShowReading();}
        };
        table.Paint+=delegate(object sender,PaintEventArgs e){
            if(rows.Count>0 || closing)return;
            var g=e.Graphics;
            var msg=windowCount==0?"这个时段没有完整的检查记录":filter==2?"此时段内没有重连成功记录":"这个时段没有需关注的记录";
            if(Query!="")msg="未找到匹配记录，请调整搜索内容或时间范围";
            int y=expanded?231:64;
            Ui.Symbol(g,Query==""?"clock":"search",Ui.Px(470),Ui.Px(y),Ui.Px(28),Ui.Muted);
            Ui.DrawText(g,msg,bold,Ui.Rect(15,y+35,940,30),Ui.Muted,true);
        };
    }
    void ShowReading(){
        var item=SelectedRow;
        if(item==null || closing)return;
        using(var view=new DiagnosticDialog(item,false))view.ShowDialog(this);
    }
    void DescribeRow(){
        var r=SelectedRow;
        showMore.Enabled=r!=null;
        if(r==null){
            detail.Text=Query!=""?"按 Esc 清除搜索，或选择其他时段。":windowCount>0?"选择“全部”查看此时段内的其他检查。":
                hour!=""?"请选择其他小时，或切换到所有时间。":"启用后台检查后，记录会自动出现在这里。";
            tip.SetToolTip(detail,"");
        }else{
            detail.Text=r.Guidance;
            tip.SetToolTip(detail,r.Stamp+"  ·  "+r.Action+"  ·  代码 "+r.Code+"\n双击记录或按回车查看详情");
        }
    }
    void ChooseHour(){
        while(periods.Items.Count>0)periods.Items[0].Dispose();
        periods.Items.Add("所有时间").Click+=delegate{SetHour("");};
        periods.Items.Add(new ToolStripSeparator());
        foreach(var day in data.GroupBy(r=>r.Hour.Substring(0,10)).OrderByDescending(g=>g.Key)){
            var item=new ToolStripMenuItem(day.Key);
            foreach(var group in day.GroupBy(r=>r.Hour).OrderByDescending(g=>g.Key)){
                string key=group.Key,hh=key.Substring(11);
                int count=group.Count(r=>r.Warning);
                var choice=new ToolStripMenuItem(hh+":00 – "+hh+":59    ·    "+group.Count()+" 条"+
                    (count==0?"":"    "+count+" 条需关注")){Checked=key==hour};
                choice.Click+=delegate{SetHour(key);};
                item.DropDownItems.Add(choice);
            }
            periods.Items.Add(item);
        }
        Ui.Menu(periods);periods.Show(period,new Point(0,period.Height+Ui.Px(3)));
    }
    void SetHour(string key){hour=key;UpdateTable(false);}
    static void Mark(ActionButton button,bool on){
        button.Kind=on?"active":"segment";
        button.AccessibleDescription=on?"已选择":"未选择";button.Invalidate();
    }
    void Filter(int next){
        filter=next;
        Mark(all,filter==0);Mark(alerts,filter==1);Mark(recovered,filter==2);UpdateTable(false);
    }
    void UpdateTable(bool preserve){
        int top=table.FirstDisplayedScrollingRowIndex;
        var keep=preserve && table.CurrentCell!=null && (table.CurrentCell.RowIndex>0 || top>0)?SelectedRow:null;
        var first=preserve && top>0 && top<rows.Count?rows[top]:null;
        updating=true;table.SuspendLayout();
        try{
            var window=hour==""?data:data.Where(r=>r.Hour==hour).ToList();
            period.Enabled=data.Count>0 || hour!="";
            period.Text=hour==""?"所有时间":hour.Substring(5)+" 时";
            windowCount=window.Count;attention=window.Count(r=>r.Warning);
            rows=filter==1?window.Where(r=>r.Warning).ToList():filter==2?window.Where(r=>r.Reconnected).ToList():window;
            string query=Query;
            if(query!="")rows=rows.Where(r=>r.Matches(query)).ToList();
            table.RowCount=rows.Count;
            if(rows.Count>0){
                int index=keep==null?0:Math.Max(0,rows.FindIndex(r=>r.Stamp==keep.Stamp && r.Code==keep.Code));
                table.CurrentCell=table[0,index];
                int position=first==null?0:rows.FindIndex(r=>r.Stamp==first.Stamp && r.Code==first.Code);
                if(position>=0 && position<table.RowCount)table.FirstDisplayedScrollingRowIndex=position;
            }
        }finally{table.ResumeLayout();updating=false;}
        table.Invalidate();DescribeRow();Invalidate();
    }
}
