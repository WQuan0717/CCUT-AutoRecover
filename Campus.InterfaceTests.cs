using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
namespace CcutRecovery {
    internal static class InterfaceTests {
        static string output;
        static void Require(bool ok,string check){if(!ok)throw new Exception(check);}
        // Whole-form DrawToBitmap may prepaint the parent behind each button.
        // Check the independent paint pass using a dirty buffer like a live repaint.
        sealed class ButtonProbe : Control {
            public void Check(ActionButton button) {
                using(var bitmap=new Bitmap(button.Width,button.Height))
                using(var g=Graphics.FromImage(bitmap))
                using(var paint=new PaintEventArgs(g,button.ClientRectangle)){
                    g.Clear(Color.Magenta);
                    InvokePaint(button,paint);
                    foreach(int x in new[]{0,bitmap.Width-1})
                    foreach(int y in new[]{0,bitmap.Height-1})
                        Require(bitmap.GetPixel(x,y).ToArgb()==button.BackColor.ToArgb(),"Stale corner on "+button.Symbol+" "+button.Text);
                }
            }
        }
        static void Capture(Control form,string name) {
            form.CreateControl();form.PerformLayout();Application.DoEvents();
            using(var probe=new ButtonProbe()){
                foreach(Control c in form.Controls)if(c is ActionButton)probe.Check((ActionButton)c);
            }
            Size size=form.ClientSize;
            using(var b=new Bitmap(size.Width,size.Height)){
                form.DrawToBitmap(b,new Rectangle(Point.Empty,size));
                b.Save(Path.Combine(output,name+".png"),ImageFormat.Png);
            }
        }
        static void Page(Form f,string name) {
            Require(!f.IsHandleCreated,"Form created its window handle before placement");
            f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;
            f.Location=new Point(-20000,-20000);f.Show();Application.DoEvents();
            if(f is SettingsWindow)((SettingsWindow)f).UserBox.Select(0,0);
            Capture(f.Controls[0],name);
        }
        static void TestEditor() {
            string folder=Path.Combine(Path.GetTempPath(),"CCUT-EditorTest-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"config.json");
            Guid saved=Guid.NewGuid();
            try {
                File.WriteAllText(file,"{\"AdapterId\":\""+saved+"\",\"Profiles\":[\"CCUT-5G\",\"CCUT-STU5G\"]}");
                using(var gate=new System.Threading.ManualResetEventSlim(false))
                using(var form=AccountEditor.Open(folder,delegate{
                    if(!gate.Wait(5000))throw new TimeoutException();
                    return new System.Collections.Generic.List<AccountEditor.Adapter>{
                        new AccountEditor.Adapter{Id=Guid.NewGuid(),Label="Other"},
                        new AccountEditor.Adapter{Id=saved,Label="Test Wi-Fi"}};
                })){
                    form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;
                    form.Location=new Point(-20000,-20000);form.Show();Application.DoEvents();
                    Require(form.Visible&&form.ProfilesBox.Lines.Length==2&&!form.SaveAction.Enabled&&!form.AdapterBox.Enabled,
                            "Open before adapter discovery finishes");
                    form.UserBox.Text="demo-student";
                    gate.Set();
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    while(!form.SaveAction.Enabled&&timer.ElapsedMilliseconds<5000){
                        Application.DoEvents();System.Threading.Thread.Sleep(5);
                    }
                    Require(form.SaveAction.Enabled&&form.AdapterBox.Text=="Test Wi-Fi"&&form.UserBox.Text=="demo-student",
                            "Restore saved adapter by GUID without losing edits");
                    form.Close();
                }
            }finally{
                File.Delete(file);Directory.Delete(folder);
            }
        }
        [STAThread] static int Main(string[] args){
            try {
                if(args.Length>1)CampusWindow.EnableDpi();
                Art.Dark=args.Length>2;
                Application.EnableVisualStyles();
                float scale;
                using(var g=Graphics.FromHwnd(IntPtr.Zero))scale=Math.Max(1f,g.DpiX/96f);
                output=Path.GetFullPath(args[0]);Directory.CreateDirectory(output);
                Console.WriteLine("Scale: "+scale);
                foreach(float factor in new[]{1f,1.25f,1.5f,1.75f,2f}) {
                    var online=new MonitorView{State="Online",Campus=true,Targets="CCUT-5G",PauseInfo=null};
                    Action empty=delegate{};
                    using(var sample=new TrayMenu(factor,()=>online,empty,empty,empty,empty,empty,empty)){
                        sample.CreateControl();sample.PerformLayout();sample.Size=sample.GetPreferredSize(Size.Empty);
                        Capture(sample,"tray-"+(int)(factor*100));
                    }
                }

                TestEditor();
                foreach(bool editing in new[]{false,true})using(var f=new SettingsWindow(editing,editing)){
                    f.AdapterBox.Items.Add("Wi-Fi  ·  Wireless 802.11ax");f.AdapterBox.SelectedIndex=0;
                    f.ProfilesBox.Text="CCUT-5G\r\nCCUT-STU5G";f.DesktopBox.Checked=!editing;
                    if(editing)f.UserBox.Text="demo-student";
                    Require(f.PasswordBox.UseSystemPasswordChar&&f.ProfilesBox.Multiline&&f.AcceptButton==f.SaveAction,"Settings inputs");
                    Page(f,editing?"settings":"setup");
                    var eye=(Button)f.PasswordBox.Parent.Controls[f.PasswordBox.Parent.Controls.GetChildIndex(f.PasswordBox)+1];
                    eye.PerformClick();Require(!f.PasswordBox.UseSystemPasswordChar,"Reveal password");
                    eye.PerformClick();Require(f.PasswordBox.UseSystemPasswordChar,"Mask password");
                    f.Close();
                }
                var v=new MonitorView{State="Online",Targets="CCUT-5G  /  CCUT-STU5G",Checks=12,Campus=true,Next=DateTime.MaxValue};
                int actions=0;Action hit=delegate{actions++;};
                using(var status=new MonitorWindow(()=>v,hit,hit,hit,hit))
                using(var menu=new TrayMenu(scale,()=>v,hit,hit,hit,hit,hit,hit)){
                    Page(status,"status");
                    menu.AutoClose=false;menu.CreateControl();menu.PerformLayout();
                    menu.Size=menu.GetPreferredSize(Size.Empty);
                    Require(menu.Width>=scale*235 && menu.Height>=scale*270,"Tray dimensions");
                    Capture(menu,"tray");
                    using(var p=new PausePicker()) Page(p,"pause-menu");
                    using(var d=new Diagnosis()){d.Report(new[]{"已连接校园网","可达 · 6 ms","解析成功","探测通过","探测通过","系统代理 / 隧道网卡"}); Page(d,"diagnose");}
                    Require(menu.Retry.Enabled&&menu.Pause.Text=="暂停自动连接"&&menu.Retry.Text=="检查连接","Ready actions");
                    v.Campus=false;menu.Sync();
                    Require(v.SwitchNetwork&&menu.Retry.Text=="改连校园网","Confirm when switching");
                    status.Sync();Capture(status.Controls[0],"other");
                    v.Campus=true;
                    v.State="Paused";status.Sync();menu.Sync();
                    Capture(status.Controls[0],"paused");Capture(menu,"tray-paused");
                    Require(!menu.Retry.Enabled&&menu.Pause.Text=="恢复自动连接","Pause actions");
                    v.State="WaitingForCampus";v.Next=DateTime.UtcNow.AddSeconds(60);status.Sync();menu.Sync();
                    Capture(status.Controls[0],"waiting");
                    Require(menu.Retry.Enabled&&v.Plan.Contains("秒"),"Waiting countdown");
                    v.State="WifiOff";menu.Sync();Require(!menu.Retry.Enabled,"Wi-Fi off");
                    v.State="Checking";v.Busy=true;menu.Sync();Require(!menu.Retry.Enabled,"Busy");
                    v.State="AccountNeedsAttention";v.Busy=false;v.Next=DateTime.MaxValue;menu.Sync();
                    Require(menu.Retry.Enabled&&v.Attention,"Account action");
                    foreach(ToolStripItem item in menu.Items)if(item is ToolStripMenuItem)item.PerformClick();
                    Require(actions==6,"Menu callbacks");
                    status.Close();
                }
                Console.WriteLine("PASS: Windows forms, independent button repaints, asynchronous editor, account inputs, menu states, actions and countdown. No network or installed settings used.");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
