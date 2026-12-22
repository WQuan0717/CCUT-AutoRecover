using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CcutRecovery {
    internal static class Ui {
        public static Font Type(float size,bool bold=false) {
            return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        }
        public static void Write(Graphics g,string text,float x,float y,float w,float h,float size,Color color,bool bold=false,StringAlignment align=StringAlignment.Near) {
            using(var font=Type(size,bold))
            using(var brush=new SolidBrush(color))
            using(var fmt=new StringFormat{Alignment=align,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap})
                g.DrawString(text,font,brush,new RectangleF(x-1,y,w+2,h),fmt);
        }
        public static void Ready(Graphics g,float scale) {
            g.ScaleTransform(scale,scale);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
        }
        public static void Glyph(Graphics g,string name,float x,float y,Color color,float size=20) {
            var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(size/24f,size/24f);
            using(var p=Art.Stroke(color,1.9f))using(var brush=new SolidBrush(color)){
                switch(name){
                    case "wifi":
                        g.DrawArc(p,-2,4,28,28,225,90);g.DrawArc(p,3,9,18,18,225,90);g.DrawArc(p,8,14,8,8,225,90);
                        g.FillEllipse(brush,10,18,4,4);break;
                    case "clock":
                        g.DrawEllipse(p,2.5f,2.5f,19,19);g.DrawLines(p,new[]{new Point(12,6),new Point(12,12),new Point(16,14)});break;
                    case "chart":
                        g.DrawLine(p,4,19,4,13);g.DrawLine(p,12,19,12,5);g.DrawLine(p,20,19,20,9);break;
                    case "pause":
                        Art.Box(g,color,5,4,5,16,1.5f);Art.Box(g,color,14,4,5,16,1.5f);break;
                    case "play":
                        g.FillPolygon(brush,new[]{new Point(6,3),new Point(20,12),new Point(6,21)});break;
                    case "retry":
                        // Clockwise arc ending at 315 degrees. Follow the tangent to the arrow tip.
                        using(var arrow=new GraphicsPath()){
                            arrow.AddArc(3,3,18,18,10,305);
                            arrow.AddLine(arrow.GetLastPoint(),new PointF(21,8.27f));
                            g.DrawPath(p,arrow);
                            g.DrawLines(p,new[]{new PointF(15,8.27f),new PointF(21,8.27f),new PointF(21,2.27f)});
                        }
                        break;
                    case "settings":
                        g.DrawLine(p,3,7,6,7);g.DrawLine(p,12,7,21,7);g.DrawEllipse(p,6,4,6,6);
                        g.DrawLine(p,3,17,12,17);g.DrawLine(p,18,17,21,17);g.DrawEllipse(p,12,14,6,6);break;
                    case "log":
                        using(var path=Art.Round(4,2.5f,16,19,2.3f))g.DrawPath(p,path);
                        g.DrawLine(p,8,8,16,8);g.DrawLine(p,8,12,16,12);g.DrawLine(p,8,16,13,16);break;
                    case "eye":case "hide":
                        g.DrawBezier(p,2,12,7,3,17,3,22,12);g.DrawBezier(p,2,12,7,21,17,21,22,12);
                        g.DrawEllipse(p,9,9,6,6);if(name=="hide")g.DrawLine(p,4,3,20,21);break;
                    case "exit":
                        g.DrawLine(p,12,2,12,11);g.DrawArc(p,3,3,18,18,-57,294);break;
                    case "status":
                        using(var path=Art.Round(2,3,20,17,3))g.DrawPath(p,path);
                        g.DrawLines(p,new[]{new Point(5,12),new Point(9,12),new Point(11,8),new Point(14,15),new Point(16,12),new Point(19,12)});break;
                    case "lock":
                        using(var path=Art.Round(5,10,14,11,2))g.DrawPath(p,path);
                        g.DrawArc(p,8,2,8,10,180,180);g.DrawLine(p,8,7,8,10);g.DrawLine(p,16,7,16,10);g.DrawLine(p,12,14,12,17);break;
                    case "check":
                        g.DrawLines(p,new[]{new Point(4,12),new Point(10,18),new Point(20,6)});break;
                }
            }
            g.Restore(state);
        }
    }
    internal sealed class ActionButton : Button {
        readonly int kind;
        readonly float scale;
        bool over,down;
        public string Symbol;
        public ActionButton(float scale,int kind,string text,string symbol) {
            this.kind=kind;this.scale=scale;Symbol=symbol;Text=text;
            Cursor=Cursors.Hand;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
            UseVisualStyleBackColor=false;BackColor=Art.Paper;
            SetStyle(ControlStyles.Opaque|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnMouseEnter(EventArgs e){over=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){over=down=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){down=true;Invalidate();base.OnMouseDown(e);}
        protected override void OnMouseUp(MouseEventArgs e){down=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnPaint(PaintEventArgs e){
            // The buffered client area is rectangular, including the pixels outside the rounded face.
            Graphics g=e.Graphics;
            g.Clear(BackColor);
            Ui.Ready(g,scale);
            float w=Width/scale,h=Height/scale;
            Color ink=kind==1?(Art.Dark?Art.Paper:Art.Panel):Art.Pine;
            Color fill=kind==1?Art.Pine:kind==2?Art.Panel:BackColor;
            if(Enabled&&(over||down))fill=Art.Dark?(kind==1?Art.C(0xB1E6D3):Art.Mint):kind==1?Art.C(down?0x174B45:0x347D72):Art.C(down?0xD3E7DF:0xEBF6EF);
            if(!Enabled){fill=Art.Dark?Art.Border:Art.C(0xE8EEEB);ink=Art.Soft;}
            Art.Box(g,fill,1,1,w-2,h-2,Math.Min(10,(h-2)/2),
                Focused&&ShowFocusCues?Art.C(0x448FB6):kind==2?Art.Border:fill);
            float shift=Text.Length==0?0:Text.Length*7f+4;
            if(!String.IsNullOrEmpty(Symbol))Ui.Glyph(g,Symbol,w/2-shift-9,h/2-9,ink,18);
            if(Text.Length!=0)Ui.Write(g,Text,Symbol==""?0:23,0,w-(Symbol==""?0:23),h,14,ink,kind==1,StringAlignment.Center);
        }
    }
    internal sealed class Surface : Panel {
        public Surface(){DoubleBuffered=true;BackColor=Art.Paper;}
    }
    public class CampusWindow : Form {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        public static void EnableDpi(){SetProcessDPIAware();}
        protected readonly float Zoom;
        readonly Surface page=new Surface();
        readonly Icon mark;
        protected readonly int PageWidth;
        protected readonly int Banner;
        protected int D(float n){return (int)Math.Round(n*Zoom);}
        protected CampusWindow(int w,int h,int hero,string caption) {
            Text=caption;AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.FixedSingle;
            StartPosition=FormStartPosition.CenterScreen;MaximizeBox=false;BackColor=Art.Paper;
            PageWidth=w;Banner=hero;
            // Creating the form handle here would center its default size before layout.
            using(Graphics g=Graphics.FromHwnd(IntPtr.Zero))Zoom=Math.Max(1f,g.DpiX/96f);
            Font=Ui.Type(14*Zoom);
            mark=Art.AppIcon(32,0);Icon=mark;
            AutoScroll=true;page.Size=new Size(D(w),D(h));Controls.Add(page);
            Rectangle screen=Screen.FromPoint(Cursor.Position).WorkingArea;
            int height=Math.Min(D(h),screen.Height-SystemInformation.CaptionHeight-28);
            ClientSize=new Size(Math.Min(screen.Width-20,D(w)+(height<D(h)?SystemInformation.VerticalScrollBarWidth:0)),height);
            page.Paint+=delegate(object sender,PaintEventArgs e){
                Ui.Ready(e.Graphics,Zoom);
                if(Banner>0)Art.Landscape(e.Graphics,PageWidth,Banner);
                Render(e.Graphics);
            };
            KeyPreview=true;
            KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyCode==Keys.Escape&&CancelButton==null){e.Handled=true;Close();}
            };
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int size);
        bool paletteDark=Art.Dark;
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);TitleTone();
        }
        protected override void WndProc(ref Message m){
            base.WndProc(ref m);
            if((m.Msg==0x1A||m.Msg==0x31A)&&IsHandleCreated&&!IsDisposed)ApplyTheme();
        }
        void ApplyTheme(){
            Art.Dark=Art.SystemDark();
            if(Art.Dark==paletteDark)return;
            paletteDark=Art.Dark;
            BackColor=page.BackColor=Art.Paper;
            foreach(Control control in page.Controls){
                if(control.BackColor.ToArgb()==Color.White.ToArgb()||control.BackColor.ToArgb()==Art.C(0x192A28).ToArgb())
                    control.BackColor=Art.Panel;
                else if(control.BackColor.ToArgb()==Art.C(0xF5F8F6).ToArgb()||control.BackColor.ToArgb()==Art.C(0x101B1B).ToArgb())control.BackColor=Art.Paper;
                if(control is TextBox||control is ComboBox||control is CheckBox)control.ForeColor=Art.Ink;
                else if(control is Label)control.ForeColor=Art.Soft;
            }
            TitleTone();Invalidate(true);
        }
        void TitleTone(){
            try{int dark=Art.Dark?1:0;DwmSetWindowAttribute(Handle,20,ref dark,4);}catch{}
        }
        protected override void Dispose(bool disposing){if(disposing&&mark!=null)mark.Dispose();base.Dispose(disposing);}
        protected virtual void Render(Graphics g){}
        protected void Redraw(){page.Invalidate();}
        protected T Place<T>(T control,int x,int y,int w,int h) where T:Control{
            control.SetBounds(D(x),D(y),D(w),D(h));page.Controls.Add(control);return control;
        }
        internal ActionButton ActionAt(string title,string glyph,int kind,int x,int y,int w,int h,Action action) {
            var b=new ActionButton(Zoom,kind,title,glyph);
            if(action!=null)b.Click+=delegate{action();};
            return Place(b,x,y,w,h);
        }
        protected void Card(Graphics g,int y,int h) {
            Art.Box(g,Art.Panel,20,y,PageWidth-40,h,15,Art.Border);
        }
        protected void Eyebrow(Graphics g,string text,bool stopped,bool issue) {
            Color dot=stopped?Art.Soft:issue?Art.Gold:Art.Pine;
            Art.Box(g,Color.FromArgb(195,Art.Panel),24,20,40+text.Length*12,27,13);
            using(var b=new SolidBrush(dot))g.FillEllipse(b,36,30,7,7);
            Ui.Write(g,text,49,20,96,26,12,dot,true);
        }
    }
    public sealed class SettingsWindow : CampusWindow {
        public readonly TextBox UserBox,PasswordBox,ProfilesBox;
        public readonly ComboBox AdapterBox;
        public readonly CheckBox DesktopBox;
        public readonly Button SaveAction,CancelAction;
        public readonly Label Feedback;
        readonly bool editing,stored;
        readonly ActionButton reveal;
        public void MaskPassword(){if(!PasswordBox.UseSystemPasswordChar)TogglePassword();}
        public SettingsWindow(bool editing,bool stored) : base(560,628,116,
            editing?"CCUT 自动恢复  ·  账号与设置":"CCUT 自动恢复  ·  安装") {
            this.editing=editing;this.stored=stored;MinimizeBox=false;
            UserBox=Input("学号或校园网账号",47,199,210,24,false);
            PasswordBox=Input("校园网认证密码",303,199,175,24,false);
            PasswordBox.UseSystemPasswordChar=true;
            reveal=ActionAt("","eye",0,488,193,31,31,TogglePassword);reveal.BackColor=Art.Panel;
            reveal.AccessibleName="显示密码";
            AdapterBox=Place(new ComboBox{AccessibleName="无线网卡",DropDownStyle=ComboBoxStyle.DropDownList,
                FlatStyle=FlatStyle.Flat,DisplayMember="Label",ForeColor=Art.Ink,BackColor=Art.Panel},46,337,468,28);
            AdapterBox.DropDownWidth=D(490);
            ProfilesBox=Input("校园网 Wi-Fi 名称，每行一个",47,423,467,48,true);
            DesktopBox=Place(new CheckBox{Text="创建桌面设置快捷方式",AutoSize=false,ForeColor=Art.Ink,BackColor=Art.Paper},26,500,300,30);
            Feedback=Place(new Label{TextAlign=ContentAlignment.MiddleLeft,ForeColor=Art.Soft,Font=Ui.Type(12*Zoom),
                Text="密码由当前 Windows 用户加密保存。"},46,532,492,28);
            CancelAction=ActionAt("取消","",2,282,566,92,42,null);
            CancelAction.DialogResult=DialogResult.Cancel;
            SaveAction=ActionAt(editing?"保存设置":"安装并启用","check",1,386,566,154,42,null);
            AcceptButton=SaveAction;CancelButton=CancelAction;
        }
        TextBox Input(string caption,int x,int y,int width,int height,bool multi){
            var t=new TextBox{AccessibleName=caption,ForeColor=Art.Ink,BackColor=Art.Panel,
                BorderStyle=BorderStyle.None,Multiline=multi,ScrollBars=multi?ScrollBars.Vertical:ScrollBars.None};
            t.Enter+=delegate{Redraw();};t.Leave+=delegate{Redraw();};
            return Place(t,x,y,width,height);
        }
        void TogglePassword(){
            bool show=PasswordBox.UseSystemPasswordChar;
            PasswordBox.UseSystemPasswordChar=!show;
            reveal.Symbol=show?"hide":"eye";reveal.AccessibleName=show?"隐藏密码":"显示密码";
            reveal.Invalidate();PasswordBox.Focus();PasswordBox.SelectionStart=PasswordBox.TextLength;
        }
        protected override void OnDeactivate(EventArgs e){
            if(PasswordBox!=null&&!PasswordBox.UseSystemPasswordChar){
                PasswordBox.UseSystemPasswordChar=true;reveal.Symbol="eye";reveal.AccessibleName="显示密码";reveal.Invalidate();
            }
            base.OnDeactivate(e);
        }
        void Field(Graphics g,Control c,int x,int y,int width,int height) {
            Art.Box(g,Art.Panel,x,y,width,height,8,c.Focused?Art.Pine:Art.Border);
        }
        protected override void Render(Graphics g){
            Ui.Write(g,"CCUT   ·   自动恢复",26,17,250,25,13,Art.Pine,true);
            Ui.Write(g,editing?"账号与设置":"连接校园网",24,42,300,38,25,Art.Ink,true);
            Ui.Write(g,editing?"修改后保存，下一次连接时使用新设置。":"先保存设置，回到学校就能自动连接。",26,80,318,23,13,Art.Soft);
            Card(g,132,140);
            Ui.Write(g,"学号或校园网账号",36,145,223,30,14,Art.Ink,true);
            Ui.Write(g,"校园网密码",292,145,222,30,14,Art.Ink,true);
            Field(g,UserBox,36,186,231,43);Field(g,PasswordBox,292,186,232,43);
            Ui.Write(g,stored?"密码留空将沿用已保存的密码。更换账号时需重新填写。":"请填写校园网认证页面使用的密码，与 Wi-Fi 接入密码区分。",36,234,486,28,12,Art.Soft);
            Card(g,286,207);
            Ui.Glyph(g,"wifi",36,303,Art.Pine,19);
            Ui.Write(g,"无线网卡",61,297,220,30,14,Art.Ink,true);
            Field(g,AdapterBox,36,329,488,40);
            Ui.Write(g,"校园网 Wi-Fi 名称",36,374,206,32,14,Art.Ink,true);
            Ui.Write(g,"每行一个，先在 Windows 连接并保存",210,374,313,32,12,Art.Soft,false,StringAlignment.Far);
            Field(g,ProfilesBox,36,411,488,67);
            Ui.Glyph(g,"lock",24,538,Art.Pine,16);
        }
    }

#if !SETTINGS_ONLY
    // A view of the last observation. Refreshing a window never triggers a network check.
    internal sealed class PausePicker : CampusWindow {
        public int Minutes;
        public PausePicker():base(336,318,0,"暂停自动连接"){
            Add("15 分钟",15,65); Add("1 小时",60,123);
            Add("直到下次启动程序",-1,181); Add("直到手动恢复",-2,239);
        }
        void Add(string text,int minutes,int y){
            ActionAt(text,"",2,22,y,292,46,delegate{Minutes=minutes;DialogResult=DialogResult.OK;});
        }
        protected override void Render(Graphics g){
            Ui.Write(g,"保持当前网络，暂停多久？",24,13,300,40,17,Art.Ink,true);
        }
    }
    internal sealed class Diagnosis : CampusWindow {
        public string[] Values = new string[0];
        public Diagnosis():base(454,405,0,"网络诊断"){
            ActionAt("关闭","",1,314,343,118,42,Close);
        }
        public void Report(string[] values){Values=values;Redraw();}
        protected override void Render(Graphics g){
            Ui.Write(g,"网络诊断",24,15,190,36,19,Art.Ink,true);
            Ui.Write(g,"仅检测，不切换网络或提交认证",24,54,410,24,13,Art.Soft);
            Card(g,90,238);
            string[] headers={"无线网络","校园网关","DNS 解析","校园出口","互联网","代理与隧道"};
            for(int i=0;i<headers.Length;i++){
                int y=97+i*37;
                Ui.Write(g,headers[i],37,y,105,37,14,Art.Soft);
                Ui.Write(g,i<Values.Length?Values[i]:"检测中…",137,y,275,37,14,Art.Ink,true,StringAlignment.Far);
            }
        }
    }
    internal sealed class MonitorView {
        public string State,Targets,PauseInfo;
        public int Checks;
        public bool Campus,Busy;
        public DateTime Next;
        public bool Paused {get{return State=="Paused";}}
        public bool Attention {get{return State=="AccountNeedsAttention"||State=="WifiPermissionRequired"||State=="InternetOrProxyFault";}}
        public bool CanRetry {get{return !Paused&&!Busy&&State!="WifiOff"&&State!="Starting";}}
        public bool CheckOnly {get{return Campus&&(State=="Online"||State=="Stabilizing");}}
        public bool SwitchNetwork {get{return !Campus&&(State=="Online"||State=="Stabilizing"||State=="ManualGrace");}}
        public string AttemptLabel {
            get{
                if((Busy||State=="Starting")&&!Paused)return "正在检查";
                if(CheckOnly)return "检查连接";
                return SwitchNetwork?"改连校园网":"尝试校园网";
            }
        }
        public string PauseLabel {get{return Paused?"恢复自动连接":"暂停自动连接";}}
        public string Title {
            get{
                switch(State) {
                    case "Online": return "网络已连接";
                    case "Stabilizing": return "正在确认连接";
                    case "ManualGrace": return "等待手动切换";
                    case "Paused": return "自动恢复已暂停";
                    case "WifiOff": return "Wi-Fi 已关闭";
                    case "Authenticating": return "正在认证";
                    case "WaitingForCampus": return "等待校园网";
                    case "WaitingForPortal": return "等待认证服务";
                    case "AccountNeedsAttention": return "请检查校园账号";
                    case "InternetOrProxyFault": return "网络出口异常";
                    case "WifiPermissionRequired": return "需要无线访问权限";
                    case "Connecting": return "正在连接 Wi-Fi";
                    case "ConnectingCampus": return "正在连接校园网";
                    case "AuthenticationCooldown": return "等待再次认证";
                    case "Starting": return "准备检查网络";
                    case "Checking": return "正在检查网络";
                    default:return "等待重试";
                }
            }
        }
        public string Hint {
            get{
                switch(State){
                    case "Online": return Campus?"校园网已连接，正在监听网络变化。":"当前网络可用，将保留现有连接。";
                    case "Stabilizing": return "连接稳定后将停止定时检查。";
                    case "Paused": return PauseInfo??"保持当前网络，恢复后再检查连接。";
                    case "ManualGrace": return "暂时保留你的网络选择。";
                    case "WifiOff": return "开启 Wi-Fi 后再尝试连接。";
                    case "WaitingForPortal":return "已连上 Wi-Fi，稍后重试认证。";
                    case "AccountNeedsAttention":return "请核对账号与密码，再手动重试。";
                    case "WifiPermissionRequired":return "请检查 Windows 定位访问权限。";
                    case "WaitingForCampus":return "暂未发现可用的校园 Wi-Fi。";
                    case "InternetOrProxyFault":return "请检查代理或系统网络设置。";
                    case "AuthenticationCooldown":return "稍后再试，避免重复提交。";
                    case "Authenticating":return "正在等待校园认证服务响应。";
                    case "Connecting":case "ConnectingCampus":return "等待无线网络完成连接。";
                    case "Checking":case "Starting":return "先确认当前网络是否可用。";
                    default:return "连接尚未恢复，稍后自动重试。";
                }
            }
        }
        public string Plan {
            get{
                if(Paused)return "恢复后检查";
                if(Busy)return "检查中";
                if(Next!=DateTime.MaxValue)return Math.Max(0,(int)Math.Ceiling((Next-DateTime.UtcNow).TotalSeconds))+" 秒后";
                if(State=="AccountNeedsAttention")return "等待手动重试";
                if(State=="WifiOff")return "等待开启 Wi-Fi";
                return "网络变化时";
            }
        }
    }
    internal sealed class MonitorWindow : CampusWindow {
        readonly Func<MonitorView> read;
        readonly ActionButton retry,pause;
        readonly ToolTip tip=new ToolTip();
        readonly Timer timer=new Timer{Interval=1000};
        MonitorView view;
        string previousPlan;
        public MonitorWindow(Func<MonitorView> read,Action toggle,Action attempt,Action settings,Action logs,Action diagnose=null)
          :base(500,478,144,"CCUT 校园网自动恢复") {
            this.read=read;
            ActionAt("网络诊断","wifi",0,224,174,114,32,diagnose).BackColor=Art.Panel;
            ActionAt("打开日志","log",0,350,174,113,32,logs).BackColor=Art.Panel;
            ActionAt("账号与设置","settings",0,20,405,137,46,settings);
            pause=ActionAt("","pause",2,169,405,145,46,toggle);
            retry=ActionAt("","retry",1,326,405,154,46,attempt);
            timer.Tick+=delegate{if(previousPlan!=view.Plan)Sync();};Sync();
        }
        protected override void OnVisibleChanged(EventArgs e){
            base.OnVisibleChanged(e); if(timer!=null)timer.Enabled=Visible;
        }
        protected override void Dispose(bool disposing){if(disposing){timer.Dispose();tip.Dispose();}base.Dispose(disposing);}
        public void Sync(){
            view=read();previousPlan=view.Plan;
            pause.Symbol=view.Paused?"play":"pause";pause.Text=view.PauseLabel;pause.Invalidate();
            if(retry.Text!=view.AttemptLabel){
                retry.Text=view.AttemptLabel;
                tip.SetToolTip(retry,view.CheckOnly?"立即按当前策略检查连接。":"主动尝试连接名单中的校园网，可能切换当前网络。");
            }
            retry.Enabled=view.CanRetry;
            AccessibleName=Text+" "+view.Title+" "+view.Hint+" "+view.Targets+" "+previousPlan;
            Redraw();
        }
        void Row(Graphics g,int y,string symbol,string label,string value){
            Art.Box(g,Art.Mint,39,y+9,32,32,10);
            Ui.Glyph(g,symbol,46,y+16,Art.Pine,18);
            Ui.Write(g,label,82,y,114,50,14,Art.Soft);
            Ui.Write(g,value,195,y,263,50,14,Art.Ink,true,StringAlignment.Far);
        }
        protected override void Render(Graphics g){
            Eyebrow(g,view.Paused?"已暂停":view.Attention?"需要处理":"自动恢复已开启",view.Paused,view.Attention);
            Ui.Write(g,view.Title,23,51,274,47,27,Art.Ink,true);
            Ui.Write(g,view.Hint,25,97,262,28,13,Art.Soft);
            Card(g,162,222);
            Ui.Write(g,"运行概况",39,172,215,36,16,Art.Ink,true);
            using(var pen=new Pen(Art.Border)){
                g.DrawLine(pen,40,216,460,216);g.DrawLine(pen,83,270,460,270);g.DrawLine(pen,83,324,460,324);
            }
            Row(g,218,"wifi","目标网络",view.Targets);
            Row(g,272,"chart","本次运行检查",view.Checks+" 次");
            Row(g,326,"clock","下次检查",previousPlan);
        }
    }
    internal sealed class TrayMenu : ContextMenuStrip {
        readonly Func<MonitorView> read;
        internal readonly ToolStripMenuItem Header,Pause,Retry;
        readonly float scale;
        int D(int value){return (int)Math.Round(value*scale);}
        public TrayMenu(float scale,Func<MonitorView> read,Action show,Action toggle,Action attempt,Action settings,Action logs,Action quit) {
            this.scale=scale;this.read=read;
            MinimumSize=new Size(D(248),0);
            ShowImageMargin=false;ShowCheckMargin=false;BackColor=Art.Panel;
            Padding=new Padding(D(6),D(6),D(6),D(6));
            Renderer=new MenuPainter(scale);
            Header=Item("查看运行状态","status",show,74);
            Retry=Item("立即尝试校园网","retry",attempt,40);
            Pause=Item("暂停自动连接","pause",toggle,40);
            Items.Add(new ToolStripSeparator());
            Item("账号与设置","settings",settings,40);
            Item("打开运行日志","log",logs,40);
            Items.Add(new ToolStripSeparator());
            Item("退出本次运行","exit",quit,40);
            Opening+=delegate {Art.Dark=Art.SystemDark();BackColor=Art.Panel;Sync();};Sync();
        }
        private ToolStripMenuItem Item(string label,string symbol,Action run,int height){
            var item=new ToolStripMenuItem(label,null,delegate{run();});
            item.AutoSize=false;item.Size=new Size(D(241),D(height));item.Tag=symbol;
            Items.Add(item);return item;
        }
        public void Sync(){
            MonitorView v=read();Header.Text=v.Title;
            Header.AccessibleName=v.Title+"，查看运行状态";
            Pause.Text=v.PauseLabel;Pause.Tag=v.Paused?"play":"pause";
            Retry.Text=v.AttemptLabel=="尝试校园网"?"立即尝试校园网":v.AttemptLabel;
            Retry.Enabled=v.CanRetry;
            Invalidate();
        }
        private sealed class MenuPainter : ToolStripRenderer {
            readonly float scale;
            public MenuPainter(float scale){this.scale=scale;}
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(Art.Panel);}
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
                using(var p=new Pen(Art.Border))e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
                using(var p=new Pen(Art.Border))e.Graphics.DrawLine(p,14*scale,e.Item.Height/2,e.Item.Width-14*scale,e.Item.Height/2);
            }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
                var g=e.Graphics;var saved=g.Save();Ui.Ready(g,scale);
                var item=e.Item;
                // WinForms gives fixed items and separators different widths. Center the drawing on the menu.
                int inset=Math.Max(item.Bounds.Left,e.ToolStrip.ClientSize.Width-item.Bounds.Right);
                float w=(e.ToolStrip.ClientSize.Width-2*inset)/scale,h=item.Height/scale;
                g.TranslateTransform((inset-item.Bounds.Left)/scale,0);
                string tag=(string)item.Tag;
                Color ink=item.Enabled?Art.Ink:Art.C(0xA9B5B0);
                if(tag=="status"){
                    Art.Box(g,item.Selected?Art.Mint:(Art.Dark?Art.Paper:Art.C(0xEDF6EF)),3,4,w-6,h-9,12);
                    using(var mark=Art.Mark((int)Math.Round(scale*44),0))g.DrawImage(mark,12,15,44,44);
                    Ui.Write(g,item.Text,65,13,w-70,27,15,Art.Ink,true);
                    Ui.Write(g,"查看运行状态  ›",65,38,w-73,23,12,Art.Pine);
                }else{
                    if(item.Selected&&item.Enabled)Art.Box(g,Art.Mint,3,1,w-6,h-2,7);
                    Ui.Glyph(g,tag,17,(h-19)/2,item.Enabled?Art.Pine:ink,19);
                    Ui.Write(g,item.Text,49,0,w-52,h,14,ink);
                }
                g.Restore(saved);
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){}
        }
    }
#endif
}
