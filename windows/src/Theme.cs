using Microsoft.Win32;
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static partial class Ui {
    const string Personalize=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    const string Preference=@"HKEY_CURRENT_USER\Software\SZUReconnect";
    internal static bool Dark {get;private set;}
    internal static string Mode {get;private set;}
    internal static Color Surface {get{return Dark?Color.FromArgb(26,37,56):Color.White;}}
    internal static Color Rail {get{return Dark?Color.FromArgb(18,28,46):Color.FromArgb(255,255,255);}}
    internal static Color Selected {get{return Dark?Color.FromArgb(49,58,98):Color.FromArgb(227,239,255);}}
    internal static Color Segment {get{return Dark?Color.FromArgb(22,27,40):Color.FromArgb(237,241,250);}}
    internal static Color Primary {get{return Dark?Color.FromArgb(53,94,206):Color.FromArgb(45,85,204);}}
    internal static Color WarningTint {get{return Dark?Color.FromArgb(65,51,36):Color.FromArgb(255,244,222);}}
    internal static Color GoodTint {get{return Dark?Color.FromArgb(27,62,59):Color.FromArgb(227,248,239);}}
    internal static Color ErrorTint {get{return Dark?Color.FromArgb(69,39,51):Color.FromArgb(255,240,240);}}
    internal static Color NoData {get{return Dark?Color.FromArgb(73,84,108):Color.FromArgb(221,227,240);}}
    internal static Color ActiveSegment {get{return Dark?Color.FromArgb(47,56,83):Color.White;}}

    // Appearance is the only user preference. Background checks never touch HKCU.
    internal static void LoadAppearance(){
        string mode=null;
#if !UI_PREVIEW
        try{mode=Registry.GetValue(Preference,"Appearance",null) as string;}catch{}
#endif
        UseAppearance(mode,false);
    }
    internal static bool UseAppearance(string mode,bool remember){
        Mode=mode=="dark"||mode=="light"?mode:"system";
        Dark=Mode=="dark";
#if !UI_PREVIEW
        if(Mode=="system"){
            try{Dark=Convert.ToInt32(Registry.GetValue(Personalize,"AppsUseLightTheme",1)??1)==0;}catch{}
        }
        if(remember){
            try{Registry.SetValue(Preference,"Appearance",Mode,RegistryValueKind.String);}
            catch{return false;}
        }
#endif
        return true;
    }
    [DllImport("dwmapi.dll",ExactSpelling=true)]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int bytes);
    internal static void Title(Form window){
        int active=Dark?1:0;
        try{DwmSetWindowAttribute(window.Handle,20,ref active,sizeof(int));}
        catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
    }
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SetWindowTheme(IntPtr handle,string app,string id);
    internal static void ScrollTheme(Control c){
        if(!c.IsHandleCreated)return;
        try{SetWindowTheme(c.Handle,Dark?"DarkMode_Explorer":null,null);}
        catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
    }
    internal static void Menu(ToolStrip strip){
        strip.Renderer=new MenuRenderer();
        ColorMenu(strip);
    }
    static void ColorMenu(ToolStrip strip){
        strip.BackColor=Surface;strip.ForeColor=Ink;
        foreach(ToolStripItem entry in strip.Items){
            var item=entry as ToolStripMenuItem;
            if(item!=null&&item.HasDropDownItems)ColorMenu(item.DropDown);
        }
    }
    sealed class MenuRenderer:ToolStripProfessionalRenderer{
        internal MenuRenderer():base(new Palette()){RoundedEdges=false;}
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e){
            e.ArrowColor=Muted;base.OnRenderArrow(e);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
            e.TextColor=e.Item.Enabled?Ink:Muted;base.OnRenderItemText(e);
        }
    }
    sealed class Palette:ProfessionalColorTable{
        public override Color ToolStripDropDownBackground {get{return Surface;}}
        public override Color MenuItemSelected {get{return Selected;}}
        public override Color MenuItemSelectedGradientBegin {get{return Selected;}}
        public override Color MenuItemSelectedGradientEnd {get{return Selected;}}
        public override Color MenuItemBorder {get{return Border;}}
        public override Color MenuBorder {get{return Border;}}
        public override Color ImageMarginGradientBegin {get{return Surface;}}
        public override Color ImageMarginGradientMiddle {get{return Surface;}}
        public override Color ImageMarginGradientEnd {get{return Surface;}}
        public override Color SeparatorLight {get{return Surface;}}
        public override Color SeparatorDark {get{return Border;}}
    }
}
