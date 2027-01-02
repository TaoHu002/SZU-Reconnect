using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal static partial class Ui
{
    public static Color Ink {get{return Dark?Color.FromArgb(235,240,253):Color.FromArgb(23,40,69);}}
    public static Color Muted {get{return Dark?Color.FromArgb(169,182,210):Color.FromArgb(79,99,129);}}
    public static Color Hint {get{return Dark?Color.FromArgb(152,166,196):Color.FromArgb(105,119,150);}}
    public static Color Blue {get{return Dark?Color.FromArgb(159,177,255):Color.FromArgb(42,83,207);}}
    public static Color Danger {get{return Dark?Color.FromArgb(255,140,148):Color.FromArgb(181,46,58);}}
    public static Color Border {get{return Dark?Color.FromArgb(65,76,102):Color.FromArgb(209,217,233);}}
    public static Color Canvas {get{return Dark?Color.FromArgb(13,20,34):Color.FromArgb(241,245,252);}}
    public static Color Edge {get{return Dark?Color.FromArgb(50,60,83):Color.FromArgb(222,229,244);}}
    public static Color Green {get{return Dark?Color.FromArgb(86,218,184):Color.FromArgb(5,119,97);}}
    public static Color Amber {get{return Dark?Color.FromArgb(255,195,111):Color.FromArgb(160,89,6);}}
    public static Color Violet {get{return Dark?Color.FromArgb(196,157,255):Color.FromArgb(124,80,188);}}
    public static Color Cyan {get{return Dark?Color.FromArgb(109,204,244):Color.FromArgb(22,124,173);}}
    public static Color HintInk {get{return Dark?Color.FromArgb(195,207,233):Color.FromArgb(61,81,122);}}
    public static Color Tint {get{return Dark?Color.FromArgb(41,50,74):Color.FromArgb(241,245,255);}}
#if UI_PREVIEW
    public static float Scale {get{return UiTest.Zoom;}set{}}
#else
    public static float Scale = 1;
#endif
    public static int Px(float n) { return (int)Math.Round(Scale*n); }
    public static Rectangle Rect(int x,int y,int w,int h) {
        return new Rectangle(Px(x),Px(y),Px(x+w)-Px(x),Px(y+h)-Px(y));
    }
    public static Font Face(float size, bool bold=false, string family="Microsoft YaHei UI") {
        return new Font(family, Px(size), bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
    }
    public static void DrawText(Graphics g,string text,Font font,Rectangle rect,Color color,bool centered=false) {
        using(var brush=new SolidBrush(color))
        using(var fmt=new StringFormat(StringFormat.GenericTypographic)){
            fmt.Trimming=StringTrimming.EllipsisCharacter;
            fmt.FormatFlags=StringFormatFlags.NoWrap;
            fmt.Alignment=centered?StringAlignment.Center:StringAlignment.Near;
            fmt.LineAlignment=StringAlignment.Center;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString(text,font,brush,rect,fmt);
        }
    }
    public static void Box(Graphics g,Rectangle rect,float radius,Color fill,Color stroke,float width=1) {
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float d=2*radius*Scale, pen=width*Scale;
        float x=rect.Left+pen/2,y=rect.Top+pen/2,r=rect.Right-pen/2,b=rect.Bottom-pen/2;
        using(var path=new GraphicsPath()){
            path.AddArc(x,y,d,d,180,90);path.AddArc(r-d,y,d,d,270,90);
            path.AddArc(r-d,b-d,d,d,0,90);path.AddArc(x,b-d,d,d,90,90);path.CloseFigure();
            using(var brush=new SolidBrush(fill))g.FillPath(brush,path);
            if(stroke.A!=0)using(var p=new Pen(stroke,pen))g.DrawPath(p,path);
        }
    }
    public static Color LevelColor(int level){
        return level==0?Green:level==1?Amber:level==2?Danger:Muted;
    }
    public static GraphicsPath Round(Rectangle r,int radius){
        int d=Math.Max(1,Math.Min(Math.Min(r.Width,r.Height),2*Ui.Px(radius)));
        var p=new GraphicsPath();
        p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);
        p.CloseFigure();
        return p;
    }
    public static void Fill(Graphics g,Rectangle r,int radius,Color color){
        using(var p=Round(r,radius))using(var b=new SolidBrush(color))g.FillPath(b,p);
    }
    public static void Brand(Graphics g,int x,int y,int size){
        var rect=Ui.Rect(x,y,size,size);
        using(var p=Round(rect,11))
        using(var b=new LinearGradientBrush(rect,Color.FromArgb(94,104,247),Color.FromArgb(46,57,194),54f))
            g.FillPath(b,p);
        Ui.Symbol(g,"orbit",rect.Left+Ui.Px(5),rect.Top+Ui.Px(5),rect.Width-Ui.Px(10),Color.White);
    }
    public static void Symbol(Graphics g,string key,int x,int y,int size,Color color) {
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(x,y);g.ScaleTransform(size/24f,size/24f);
        using(var p=new Pen(color,1.8f)){
            p.LineJoin=LineJoin.Round;p.StartCap=p.EndCap=LineCap.Round;
            switch(key){
                case "wifi":
                    g.DrawArc(p,0,4,24,24,222,96);g.DrawArc(p,4,8,16,16,222,96);
                    g.DrawArc(p,8,12,8,8,222,96);g.DrawEllipse(p,11,17,2,2);break;
                case "search":
                    g.DrawEllipse(p,3,3,14,14);g.DrawLine(p,15,15,21,21);break;
                case "close":
                    g.DrawLine(p,6,6,18,18);g.DrawLine(p,6,18,18,6);break;
                case "home":
                    g.DrawRectangle(p,3,3,7,7);g.DrawRectangle(p,14,3,7,7);
                    g.DrawRectangle(p,3,14,7,7);g.DrawRectangle(p,14,14,7,7);break;
                case "list":
                    g.DrawArc(p,3,3,18,18,200,302);
                    g.DrawLines(p,new[]{new Point(3,4),new Point(3,10),new Point(9,10)});
                    g.DrawLine(p,12,7,12,12);g.DrawLine(p,12,12,16,14);break;
                case "sun":
                    g.DrawEllipse(p,7,7,10,10);
                    for(int i=0;i<8;i++){
                        float dx=(float)Math.Cos(i*Math.PI/4),dy=(float)Math.Sin(i*Math.PI/4);
                        g.DrawLine(p,12+dx*8,12+dy*8,12+dx*10.5f,12+dy*10.5f);
                    }
                    break;
                case "moon":
                    using(var crescent=new GraphicsPath()){
                        crescent.AddBezier(20.7f,14,17,25,-.8f,20.6f,3.8f,8.4f);
                        crescent.AddBezier(3.8f,8.4f,5,5,8,3.2f,10.2f,3.2f);
                        crescent.AddBezier(10.2f,3.2f,7.8f,9.8f,13.6f,16.8f,20.7f,14);
                        g.DrawPath(p,crescent);
                    }
                    break;
                case "system":
                    g.DrawEllipse(p,3,3,18,18);
                    using(var brush=new SolidBrush(color))g.FillPie(brush,3,3,18,18,-90,180);
                    break;
                case "pulse":
                    g.DrawLines(p,new[]{new Point(2,12),new Point(7,12),new Point(10,4),new Point(14,20),new Point(17,12),new Point(22,12)});break;
                case "globe":
                    g.DrawEllipse(p,3,3,18,18);g.DrawEllipse(p,8,3,8,18);g.DrawLine(p,3,12,21,12);break;
                case "desktop":
                    g.DrawRectangle(p,2,4,20,13);g.DrawLine(p,12,17,12,21);g.DrawLine(p,8,21,16,21);break;
                case "route":
                    g.DrawEllipse(p,2,15,6,6);g.DrawEllipse(p,16,3,6,6);
                    g.DrawLine(p,8,18,16,18);g.DrawArc(p,13,11,7,7,-90,180);
                    g.DrawLine(p,16,11,8,11);g.DrawArc(p,4,4,7,7,90,180);g.DrawLine(p,8,4,12,4);break;
                case "sliders":
                    g.DrawLine(p,3,7,6,7);g.DrawLine(p,12,7,21,7);g.DrawEllipse(p,6,4,6,6);
                    g.DrawLine(p,3,17,12,17);g.DrawLine(p,18,17,21,17);g.DrawEllipse(p,12,14,6,6);break;
                case "check":
                    p.Width=2.3f;g.DrawLines(p,new[]{new Point(4,12),new Point(10,18),new Point(20,6)});break;
                case "user":
                    g.DrawEllipse(p,8,3,8,8);
                    g.DrawBezier(p,4,21,4,12,20,12,20,21);break;
                case "lock":
                    g.DrawArc(p,7,3,10,11,180,180);g.DrawLine(p,7,8,7,10);g.DrawLine(p,17,8,17,10);
                    g.DrawRectangle(p,4,10,16,11);g.DrawLine(p,12,14,12,17);break;
                case "ethernet":
                    g.DrawPolygon(p,new Point[]{new Point(3,5),new Point(21,5),new Point(21,16),new Point(16,16),new Point(16,20),new Point(8,20),new Point(8,16),new Point(3,16)});
                    for(int i=0;i<4;i++)g.DrawLine(p,7.5f+i*3,9,7.5f+i*3,11);break;
                case "down":g.DrawLines(p,new Point[]{new Point(6,9),new Point(12,15),new Point(18,9)});break;
                case "clock":
                    g.DrawEllipse(p,3,3,18,18);g.DrawLine(p,12,7,12,12);g.DrawLine(p,12,12,16,14);break;
                case "report":
                    g.DrawLines(p,new[]{new Point(4,3),new Point(15,3),new Point(20,8),new Point(20,21),new Point(4,21),new Point(4,3)});
                    g.DrawLine(p,14,3,14,9);g.DrawLine(p,14,9,20,9);
                    g.DrawLine(p,8,12,16,12);g.DrawLine(p,8,16,14,16);break;
                case "copy":
                    g.DrawRectangle(p,8,8,12,13);g.DrawLines(p,new[]{new Point(5,16),new Point(3,16),new Point(3,3),new Point(15,3),new Point(15,5)});break;
                case "save":
                    g.DrawLine(p,12,3,12,15);g.DrawLines(p,new[]{new Point(7,11),new Point(12,16),new Point(17,11)});
                    g.DrawLines(p,new[]{new Point(4,16),new Point(4,21),new Point(20,21),new Point(20,16)});break;
                case "right":g.DrawLines(p,new[]{new Point(9,5),new Point(16,12),new Point(9,19)});break;
                case "refresh":
                    g.DrawArc(p,4,4,16,16,195,135);g.DrawArc(p,4,4,16,16,15,135);
                    g.DrawLines(p,new Point[]{new Point(20,3),new Point(20,9),new Point(14,9)});
                    g.DrawLines(p,new Point[]{new Point(4,21),new Point(4,15),new Point(10,15)});break;
                case "eye":case "hide":
                    g.DrawBezier(p,2,12,7,3,17,3,22,12);g.DrawBezier(p,2,12,7,21,17,21,22,12);
                    g.DrawEllipse(p,9,9,6,6);if(key=="hide")g.DrawLine(p,3,3,21,21);break;
                case "shield":
                    g.DrawPolygon(p,new Point[]{new Point(12,2),new Point(21,6),new Point(20,14),new Point(17,18),new Point(12,22),new Point(7,18),new Point(4,14),new Point(3,6)});
                    g.DrawLines(p,new Point[]{new Point(8,12),new Point(11,15),new Point(16,9)});break;
                case "warning":
                    g.DrawEllipse(p,2,2,20,20);g.DrawLine(p,12,7,12,13);g.DrawLine(p,12,16,12,16.5f);break;
                case "arrow":
                    g.DrawLine(p,4,12,20,12);g.DrawLines(p,new Point[]{new Point(13,5),new Point(20,12),new Point(13,19)});break;
                case "orbit":
                    p.Width=1.35f;
                    using(var brush=new SolidBrush(color)){
                        using(var star=new GraphicsPath()){
                            star.AddBezier(12,1,13.4f,9,14,9.6f,21,11);
                            star.AddBezier(21,11,14,12.4f,13.4f,13,12,21);
                            star.AddBezier(12,21,10.6f,13,10,12.4f,3,11);
                            star.AddBezier(3,11,10,9.6f,10.6f,9,12,1);
                            g.FillPath(brush,star);
                        }
                        g.FillEllipse(brush,4,3,2.6f,2.6f);
                    }
                    g.DrawBezier(p,6,13,-11,35,36,-1,18,8);break;
            }
        }
        g.Restore(state);
    }
}

internal sealed class ActionButton : Button
{
    internal string Kind, Glyph;
    bool hover, pressed;
    internal ActionButton(string kind,string text,string glyph=""){
        Kind=kind;Glyph=glyph;Text=text;
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;BackColor=Ui.Surface;
        UseVisualStyleBackColor=false;Cursor=Cursors.Hand;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
    }
    void Accent(Graphics g,Color bg){
        if(!Enabled || pressed || Width<=1){Ui.Fill(g,ClientRectangle,11,bg);return;}
        var left=hover?Color.FromArgb(31,78,184):Color.FromArgb(37,103,214);
        var right=hover?Color.FromArgb(56,50,180):Color.FromArgb(72,67,209);
        using(var shape=Ui.Round(ClientRectangle,11))
        using(var grad=new LinearGradientBrush(ClientRectangle,left,right,18f)){
            var old=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
            g.FillPath(grad,shape);g.SmoothingMode=old;
        }
    }
    protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){hover=pressed=false;Invalidate();base.OnMouseLeave(e);}
    protected override void OnMouseDown(MouseEventArgs e){pressed=true;Invalidate();base.OnMouseDown(e);}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;Invalidate();base.OnMouseUp(e);}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(BackColor);
        var fg=Enabled?(Kind=="remove"?(hover?Ui.Danger:Ui.Muted):Ui.Blue):Ui.Hint;
        if(Kind=="nav"||Kind=="current"){
            bool selected=Kind=="current";
            var ink=!Enabled?Ui.Hint:selected?Color.White:hover?Ui.Ink:Ui.HintInk;
            if(selected)Accent(g,Ui.Primary);else if(hover||pressed)Ui.Fill(g,ClientRectangle,10,Ui.Tint);
            if(selected)Ui.Fill(g,new Rectangle(Width-Ui.Px(19),Height/2-Ui.Px(3),Ui.Px(6),Ui.Px(6)),3,Color.FromArgb(119,245,218));
            Ui.Symbol(g,Glyph,Ui.Px(15),(Height-Ui.Px(19))/2,Ui.Px(19),ink);
            Ui.DrawText(g,Text,Font,new Rectangle(Ui.Px(48),0,Width-Ui.Px(57),Height),ink);
        }else if(Kind=="choice"||Kind=="chosen"){
            bool on=Kind=="chosen";
            if(on||hover)Ui.Box(g,ClientRectangle,7,on?Ui.ActiveSegment:Ui.Tint,on?Ui.Border:Color.Transparent);
            Ui.Symbol(g,Glyph,(Width-Ui.Px(18))/2,(Height-Ui.Px(18))/2,Ui.Px(18),on?Ui.Blue:Ui.Muted);
        }else if(Kind=="tool" || Kind=="solid" || Kind=="soft" || Kind=="segment" || Kind=="active"){
            bool solid=Kind=="solid", active=Kind=="active", segmented=Kind=="segment"||active;
            var tint=Ui.Segment;
            var bg=solid?(Enabled?(pressed?Color.FromArgb(40,57,182):hover?Color.FromArgb(45,62,204):Ui.Primary):Ui.Hint):
                active?Ui.ActiveSegment:hover||pressed?Ui.Tint:segmented?tint:Kind=="soft"?BackColor:Ui.Surface;
            var icon=solid?Color.White:!Enabled?Ui.Hint:active||hover?Ui.Blue:segmented?Ui.Muted:Ui.Ink;
            if(solid)Accent(g,bg);else Ui.Box(g,ClientRectangle,segmented?7:10,bg,solid||Kind=="segment"||Kind=="soft"?Color.Transparent:Ui.Border);
            int label=TextRenderer.MeasureText(Text,Font,Size.Empty,TextFormatFlags.NoPadding).Width;
            int offset=Glyph==""?0:Ui.Px(24);
            if(offset>0)Ui.Symbol(g,Glyph,(Width-label-offset)/2,(Height-Ui.Px(17))/2,Ui.Px(17),icon);
            Ui.DrawText(g,Text,Font,new Rectangle(offset,0,Width-offset,Height),icon,true);
        }else if(Kind=="primary"){
            var bg=!Enabled?Color.FromArgb(155,170,208):pressed?Color.FromArgb(32,61,177):hover?Color.FromArgb(37,73,205):Ui.Primary;
            Accent(g,bg);
            var area=ClientRectangle;
            if(Enabled){
                int w=TextRenderer.MeasureText(Text,Font,Size.Empty,TextFormatFlags.NoPadding).Width;
                area.Width-=Ui.Px(26);
                Ui.Symbol(g,"arrow",(Width+w)/2-Ui.Px(1),(Height-Ui.Px(18))/2,Ui.Px(18),Color.White);
            }
            Ui.DrawText(g,Text,Font,area,Color.White,true);
        } else if(Kind=="adapter"){
            var line=Focused?Ui.Blue:hover?Color.FromArgb(142,163,213):Ui.Border;
            Ui.Box(g,ClientRectangle,9,hover?Ui.Tint:Ui.Surface,line,Focused?1.6f:1);
            Ui.Symbol(g,Glyph==""?"ethernet":Glyph,Ui.Px(13),(Height-Ui.Px(19))/2,Ui.Px(19),Ui.Muted);
            Ui.Symbol(g,"down",Width-Ui.Px(32),(Height-Ui.Px(17))/2,Ui.Px(17),Ui.Muted);
            Ui.DrawText(g,Text,Font,new Rectangle(Ui.Px(42),0,Width-Ui.Px(82),Height),Enabled?Ui.Ink:Ui.Hint);
        } else if(Kind=="eye"){
            Ui.Symbol(g,Glyph,(Width-Ui.Px(19))/2,(Height-Ui.Px(19))/2,Ui.Px(19),hover?Ui.Blue:Ui.Muted);
        } else {
            if(Glyph!="")Ui.Symbol(g,Glyph,Ui.Px(3),(Height-Ui.Px(16))/2,Ui.Px(16),fg);
            Ui.DrawText(g,Text,Font,new Rectangle(Glyph==""?0:Ui.Px(23),0,Width-(Glyph==""?0:Ui.Px(23)),Height),fg,true);
        }
        if(Focused && ShowFocusCues && Kind!="adapter")
            ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4),Kind=="primary"||Kind=="solid"||Kind=="current"?Color.White:Ui.Blue,BackColor);
    }
}

// Native text editing preserves Ctrl+V, IME and accessibility. Only the frame is custom.
internal sealed class PromptBox : TextBox
{
    internal string Prompt;
    protected override void WndProc(ref Message message){
        base.WndProc(ref message);
        const int Paint=0x000F, Print=0x0317, PrintClient=0x0318;
        if(message.Msg==Paint||message.Msg==Print||message.Msg==PrintClient){
            if(TextLength!=0||Focused||string.IsNullOrEmpty(Prompt))return;
            using(var g=message.WParam==IntPtr.Zero?CreateGraphics():Graphics.FromHdc(message.WParam)){
                Ui.DrawText(g,Prompt,Font,ClientRectangle,Ui.Hint);
            }
        }
    }
}

internal sealed class Entry : Panel
{
    internal readonly PromptBox Input = new PromptBox();
    internal readonly ActionButton Eye;
    internal readonly bool Secret;
    internal bool Invalid;
    readonly ToolTip hints;

    public Entry(string caption,string placeholder,bool secret,ToolTip tips){
        Secret=secret;hints=tips;Input.Prompt=placeholder;
        BackColor=Ui.Surface;DoubleBuffered=true;
        Input.BorderStyle=BorderStyle.None; Input.Font=Ui.Face(14);
        Input.ForeColor=Ui.Ink;Input.BackColor=Ui.Surface;
        Input.AccessibleName=caption;Input.MaxLength=129;Input.UseSystemPasswordChar=secret;
        Controls.Add(Input);
        if(secret){
            Eye=new ActionButton("eye","","eye");
            Eye.TabIndex=1;Controls.Add(Eye);Mask(true);
            Eye.Click+=delegate{Mask(!Input.UseSystemPasswordChar);Input.Focus();};
        }
        Input.TextChanged+=delegate{Invalid=false;Invalidate();Input.Invalidate();};
        Input.GotFocus+=delegate{Invalidate();Input.Invalidate();};
        Input.LostFocus+=delegate{Invalidate();Input.Invalidate();};
        Enter+=delegate{Invalidate();};Leave+=delegate{Invalidate();};
        MouseClick+=delegate{Input.Focus();};Cursor=Cursors.IBeam;
        SizeChanged+=delegate{LayoutEntry();};
    }
    internal void LayoutEntry(){
        int left=Ui.Px(42);
        Input.SetBounds(left,(Height-Input.PreferredHeight)/2,Math.Max(1,Width-left-Ui.Px(Secret?46:14)),Input.PreferredHeight);
        if(Secret)Eye.SetBounds(Width-Ui.Px(41),Ui.Px(3),Ui.Px(36),Height-Ui.Px(6));
    }
    protected override void Dispose(bool disposing){
        if(disposing && !Input.IsDisposed)Input.Font.Dispose();
        base.Dispose(disposing);
    }
    public void Mask(bool hidden){
        if(!Secret)return;
        int pos=Input.SelectionStart,len=Input.SelectionLength;
        Input.UseSystemPasswordChar=hidden;Input.Select(pos,len);
        Eye.Glyph=hidden?"eye":"hide";
        Eye.AccessibleName=(hidden?"显示":"隐藏")+Input.AccessibleName;
        hints.SetToolTip(Eye,Eye.AccessibleName);Eye.Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        var frame=Invalid?Ui.Danger:ContainsFocus?Ui.Blue:Ui.Border;
        Ui.Box(e.Graphics,ClientRectangle,9,Ui.Surface,frame,ContainsFocus||Invalid?1.6f:1);
        Ui.Symbol(e.Graphics,Secret?"lock":"user",Ui.Px(13),(Height-Ui.Px(19))/2,Ui.Px(19),ContainsFocus?Ui.Blue:Ui.Muted);
    }
}
