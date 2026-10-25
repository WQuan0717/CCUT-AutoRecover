using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml;

namespace CcutRecovery {
    internal sealed class Reply { public int Status; public string Body = ""; public string Location = ""; }
    internal static class Transport {
        public static string Run(string file, string arguments, CancellationToken cancel, int timeout) {
            ProcessStartInfo start = new ProcessStartInfo(file, arguments) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true, StandardOutputEncoding=Encoding.GetEncoding(936) };
            using (Process p = Process.Start(start)) {
                Task<string> output = p.StandardOutput.ReadToEndAsync(); Task<string> errors = p.StandardError.ReadToEndAsync();
                Stopwatch timer = Stopwatch.StartNew();
                try {
                    while (!p.WaitForExit(100)) { cancel.ThrowIfCancellationRequested(); if (timer.ElapsedMilliseconds > timeout) throw new IOException("RequestTimeout"); }
                    cancel.ThrowIfCancellationRequested();
                    string result = output.Result; string ignored = errors.Result;
                    if (p.ExitCode != 0) throw new IOException("RequestFailed");
                    if (result.Length > 131072) throw new IOException("ResponseTooLarge");
                    return result;
                } catch { if (!p.HasExited) { p.Kill(); p.WaitForExit(); } throw; }
            }
        }
        public static Reply Get(string url, string address, CancellationToken cancel) {
            string curl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "curl.exe");
            string args = "--noproxy \"*\" --silent --show-error --max-time 5 --connect-timeout 3 --max-filesize 131072 --dump-header - ";
            if (!String.IsNullOrEmpty(address)) args += "--interface " + System.Net.IPAddress.Parse(address).ToString() + " ";
            string output = Run(curl, args + "--url \"" + url + "\"", cancel, 7000);
            int offset = 0;
            while (true) {
                int end = output.IndexOf("\r\n\r\n", offset, StringComparison.Ordinal);
                if (end < 0) throw new IOException("InvalidResponse");
                string[] headers = output.Substring(offset, end-offset).Split(new string[] { "\r\n" }, StringSplitOptions.None);
                int status = Int32.Parse(headers[0].Split(' ')[1]); offset = end+4;
                if (status >= 100 && status < 200) continue;
                Reply reply = new Reply { Status=status, Body=output.Substring(offset) };
                foreach (string header in headers) if (header.StartsWith("Location:", StringComparison.OrdinalIgnoreCase)) reply.Location=header.Substring(9).Trim();
                return reply;
            }
        }
        public static bool Online(CancellationToken cancel) {
            // Check effective application route (including the user's TUN), not the NCSI icon alone.
            try { Reply r = Get("http://www.msftconnecttest.com/connecttest.txt", null, cancel); if (r.Status==200 && r.Body.Trim()=="Microsoft Connect Test") return true; }
            catch (OperationCanceledException) { throw; } catch {}
            try { Reply r = Get("https://cp.cloudflare.com/generate_204", null, cancel); if (r.Status==204 && r.Body.Length==0) return true; }
            catch (OperationCanceledException) { throw; } catch {}
            return false;
        }
    }
    public sealed class Controller : Form {
        private readonly string directory, dataDirectory;
        private readonly Configuration config;
        private readonly Policy policy;
        private readonly Wifi wifi;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly List<EventLogWatcher> watchers = new List<EventLogWatcher>();
        private readonly System.Windows.Forms.Timer due = new System.Windows.Forms.Timer();
        private readonly NotifyIcon tray;
        private readonly ToolStripMenuItem pauseItem;
        private CancellationTokenSource cancellation;
        private bool busy, disposed, suspended;
        private long revision;
        private DateTime ownConnectUntil, ignoreScanUntil, lastCycle;
        private string ownConnectProfile = "";
        private string[] visibleProfiles = new string[0];
        private int profileAttempt;
        private DateTime plannedTime = DateTime.MaxValue;
        private string trigger = "Startup";
        private int checks;
        private bool warnedPermission, warnedAccount;
        private string lastLoggedState="";
        private bool lastVisible, lastConnected, lastPortal;
        private EventWaitHandle retryEvent;
        private RegisteredWaitHandle retryRegistration;
        private EventWaitHandle stopEvent;
        private RegisteredWaitHandle stopRegistration;
        public Controller(string root, Configuration configuration) {
            directory=root; dataDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CCUT-AutoLogin"); config=configuration;
            policy = LoadPolicy(); policy.SuccessSince=DateTime.MinValue;
            wifi = new Wifi(config.AdapterId);
            ShowInTaskbar=false; FormBorderStyle=FormBorderStyle.FixedToolWindow; Opacity=0;
            ContextMenuStrip menu = new ContextMenuStrip();
            pauseItem = new ToolStripMenuItem("暂停自动恢复", null, delegate { policy.Paused=!policy.Paused; CancelWork(); if (!policy.Paused) { policy.Progress(); Schedule(1,"Resume",true); } else { due.Stop(); plannedTime=DateTime.MaxValue; Update("Paused"); } Save(); });
            menu.Items.Add(pauseItem);
            menu.Items.Add("立即尝试校园网", null, delegate { RequestRetry(); });
            menu.Items.Add("账号与设置", null, delegate { OpenSettings(); });
            menu.Items.Add("查看状态与日志", null, delegate { ShowStatus(); });
            menu.Items.Add("退出本次运行", null, delegate { Close(); });
            tray = new NotifyIcon { Icon=SystemIcons.Application, Text="CCUT 自动恢复：启动中", ContextMenuStrip=menu, Visible=true };
            tray.DoubleClick += delegate { ShowStatus(); };
            due.Tick += delegate { due.Stop(); plannedTime=DateTime.MaxValue; BeginCycle(); };
            wifi.Changed += delegate(string kind) {
                if (DateTime.UtcNow < ignoreScanUntil || policy.State=="Online" || policy.State=="Paused") return;
                Signal(kind, true);
            };
            NetworkChange.NetworkAddressChanged += AddressChanged;
            Microsoft.Win32.SystemEvents.PowerModeChanged += PowerChanged;
            Watch("Microsoft-Windows-WLAN-AutoConfig/Operational", "*[System[(EventID=8000 or EventID=8001 or EventID=8003)]]", WirelessEvent);
            Watch("Microsoft-Windows-NetworkProfile/Operational", "*[System[(EventID=10000 or EventID=10001)]]", delegate(XmlDocument e) { Signal("NetworkChange",false); });
            Watch("Microsoft-Windows-NCSI/Operational", "*[System[EventID=4042]]", delegate(XmlDocument e) {
                if (Field(e,"InterfaceGuid").Equals(config.AdapterId,StringComparison.OrdinalIgnoreCase) && Field(e,"Family")=="0" && Field(e,"Capability")!=Field(e,"PreviousCapability")) Signal("CampusConnectivity",true);
            });
            Watch("System", "*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1]]", delegate(XmlDocument e) { Signal("Wake",true); });
            Watch("System", "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=42]]", delegate(XmlDocument e) { Post(delegate { CancelWork(); due.Stop(); plannedTime=DateTime.MaxValue; }); });
            Shown += delegate { Hide(); Schedule(20,"Startup",true); Log("监听器已启动：正常联网期间不轮询；离线时按 30/60/120/300 秒重试。"); };
            CreateHandle();
            retryEvent=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\CCUT-Recovery-Retry-"+WindowsIdentity.GetCurrent().User.Value);
            retryRegistration=ThreadPool.RegisterWaitForSingleObject(retryEvent,delegate(object unused,bool timeout) { Post(delegate { RequestRetry(); }); },null,Timeout.Infinite,false);
            stopEvent=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\CCUT-Recovery-Stop-"+WindowsIdentity.GetCurrent().User.Value);
            stopRegistration=ThreadPool.RegisterWaitForSingleObject(stopEvent,delegate(object unused,bool timeout) { Post(delegate { Close(); }); },null,Timeout.Infinite,false);
        }
        protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); if (!IsHandleCreated) CreateHandle(); }
        public void Start() { Schedule(20,"Startup",true); Log("监听器已启动：正常联网期间不轮询；离线时按 30/60/120/300 秒重试。"); }
        public void RequestRetry() { policy.RetryNow(); CancelWork(); warnedAccount=false; Schedule(1,"ExplicitRetry",true); Save(); }
        private void Watch(string channel, string query, Action<XmlDocument> handler) {
            try {
                EventLogWatcher watcher = new EventLogWatcher(new EventLogQuery(channel,PathType.LogName,query));
                watcher.EventRecordWritten += delegate(object sender, EventRecordWrittenEventArgs args) {
                    if (args.EventRecord==null) return;
                    using (args.EventRecord) {
                        try { XmlDocument doc=new XmlDocument(); doc.LoadXml(args.EventRecord.ToXml()); handler(doc); } catch {}
                    }
                };
                watcher.Enabled=true; watchers.Add(watcher);
            } catch { Log("事件通道不可用："+channel); }
        }
        private static string Field(XmlDocument doc, string name) {
            XmlNode node=doc.SelectSingleNode("//*[local-name()='Data' and @Name='"+name+"']"); return node==null ? "" : node.InnerText;
        }
        private void WirelessEvent(XmlDocument doc) {
            if(suspended) return;
            if (!Field(doc,"InterfaceGuid").Equals(config.AdapterId,StringComparison.OrdinalIgnoreCase)) return;
            string mode=Field(doc,"ConnectionMode"), profile=Field(doc,"ProfileName"), reason=Field(doc,"Reason"), code=Field(doc,"ReasonCode");
            int id=Int32.Parse(doc.SelectSingleNode("//*[local-name()='EventID']").InnerText);
            bool ourRequest = DateTime.UtcNow < ownConnectUntil && profile==ownConnectProfile;
            if (id==8000 && !ourRequest && (mode.Contains("手动") || mode.IndexOf("manual",StringComparison.OrdinalIgnoreCase)>=0)) {
                Post(delegate { CancelWork(); policy.ManualChoice(config.IsCampusProfile(profile),DateTime.UtcNow); Save(); Schedule(15,"ManualChoice",true); }); return;
            }
            if (id==8003 && config.IsCampusProfile(profile)) {
                bool manual=code=="2" || code=="4" || reason.Contains("用户") || reason.IndexOf("user",StringComparison.OrdinalIgnoreCase)>=0;
                bool unknown=String.IsNullOrEmpty(code) || code=="0";
                Post(delegate {
                    CancelWork();
                    if (manual) { policy.ManualChoice(false,DateTime.UtcNow); Log("检测到主动断开校园网，进入 5 分钟手动切换保护期。"); }
                    else if (unknown) { policy.AmbiguousDisconnect(DateTime.UtcNow); Log("断开原因不明确，留出 60 秒切换时间。"); }
                    else { policy.ExplicitCampus=false; policy.Progress(); }
                    Save(); Schedule(15,"CampusDisconnect",true);
                }); return;
            }
            Signal(id==8001 ? "ConnectionReady" : "WifiChange", id==8001);
        }
        private void AddressChanged(object sender, EventArgs args) { Signal("AddressChange",false); }
        private void PowerChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs args) {
            if(args.Mode==Microsoft.Win32.PowerModes.Suspend) Post(delegate { suspended=true; CancelWork(); due.Stop(); plannedTime=DateTime.MaxValue; });
            else if(args.Mode==Microsoft.Win32.PowerModes.Resume) Signal("Wake",true);
        }
        private void Post(Action action) {
            if (disposed) return;
            try { BeginInvoke(action); } catch (InvalidOperationException) {}
        }
        private void Signal(string kind, bool progress) {
            Post(delegate {
                if (policy.Paused) return;
                if (kind=="Wake") { suspended=false; CancelWork(); policy.Progress(); }
                else if (progress) policy.Progress();
                // Events during our own scan/connect are collected; they never launch a parallel recovery.
                if ((DateTime.UtcNow-lastCycle).TotalSeconds<5 && !progress) return;
                Schedule(15,kind,false);
            });
        }
        private void CancelWork() {
            Interlocked.Increment(ref revision);
            if (cancellation!=null) cancellation.Cancel();
            try { string ticket=Path.Combine(dataDirectory,"auth-ticket.txt"); if(File.Exists(ticket)) File.Delete(ticket); } catch {}
        }
        private void Schedule(int seconds, string kind, bool replace) {
            if (policy.Paused) return;
            DateTime when=DateTime.UtcNow.AddSeconds(Math.Max(1,seconds));
            if (!replace && when>=plannedTime) return;
            trigger=kind; plannedTime=when; due.Stop(); due.Interval=Math.Max(1,seconds)*1000; due.Start();
            Save();
        }
        private void BeginCycle() {
            if (disposed || policy.Paused || suspended) return;
            if (busy) { Schedule(2,trigger,true); return; }
            busy=true; cancellation=new CancellationTokenSource();
            CancellationToken cancel=cancellation.Token; long version=revision; lastCycle=DateTime.UtcNow; checks++;
            string origin=trigger;
            Task.Run(delegate { return Observe(cancel); }).ContinueWith(delegate(Task<Observation> result) {
                Post(delegate {
                    busy=false;
                    if (disposed) return;
                    if (version!=revision || result.IsCanceled || (result.IsFaulted && result.Exception.InnerException is OperationCanceledException)) return;
                    if (result.IsFaulted) { policy.Backoff(DateTime.UtcNow); Update("TemporaryFailure"); Schedule((int)Math.Max(1,(policy.NextAttempt-DateTime.UtcNow).TotalSeconds),"Retry",true); return; }
                    Observation o=result.Result;
                    if ((!lastVisible && o.CampusVisible) || (!lastConnected && o.CampusConnected) || (!lastPortal && o.PortalReady)) policy.Progress();
                    lastVisible=o.CampusVisible; lastConnected=o.CampusConnected; lastPortal=o.PortalReady;
                    Decision decision=policy.Choose(o,DateTime.UtcNow); Update(decision.State); Save();
                    if(decision.Delay==0 && decision.Action=="Wait") { due.Stop(); plannedTime=DateTime.MaxValue; Save(); }
                    if (decision.Delay>0) Schedule(decision.Delay,"Retry",false);
                    if (o.AccessDenied && !warnedPermission) { warnedPermission=true; Notify("需要允许无线信息访问", "无法读取 Wi-Fi 信息。请检查 Windows 的定位设置和桌面应用访问权限；工具不会擅自开启 Wi-Fi。"); }
                    if (decision.Action=="Connect") Connect(o,version,cancel);
                    else if (decision.Action=="Authenticate") Authenticate(o,version,cancel);
                });
            });
        }
        private Observation Observe(CancellationToken cancel) {
            Observation o=new Observation();
            WifiSnapshot w;
            try { w=wifi.Read(false,config.CampusProfiles(),cancel); }
            catch (Win32Exception ex) { if(ex.NativeErrorCode==5) { o.AccessDenied=true; o.Online=Transport.Online(cancel); return o; } throw; }
            o.RadioOn=w.RadioOn; o.WifiConnecting=w.Connecting; o.CampusConnected=w.Connected && (config.IsCampusProfile(w.Profile) || (w.Restricted && CampusAddress()!=null));
            // Radio-off means user intent: no scans or connection attempts, even after prolonged offline.
            if (!o.RadioOn) return o;
            o.Online=Transport.Online(cancel);
            if (o.Online && !(policy.ExplicitCampus && !policy.AccountBlocked)) return o;
            if (o.CampusConnected) {
                o.Address=CampusAddress();
                if (String.IsNullOrEmpty(o.Address)) return o;
                try { Reply probe=Transport.Get("http://www.msftconnecttest.com/connecttest.txt",o.Address,cancel); o.CampusOnline=probe.Status==200 && probe.Body.Trim()=="Microsoft Connect Test"; }
                catch (OperationCanceledException) { throw; } catch {}
                if (o.CampusOnline) return o;
                try {
                    Reply page=Transport.Get(config.Portal,o.Address,cancel);
                    Match ip=Regex.Match(page.Body,"v46ip\\s*=\\s*['\"]\\s*([^'\"]+)['\"]");
                    o.PortalReady=page.Status==200 && page.Body.Contains("Dr.COMWebLoginID") && Regex.IsMatch(page.Body,"name=['\"]DDDDD['\"]") && Regex.IsMatch(page.Body,"name=['\"]upass['\"]") && ip.Success && ip.Groups[1].Value.Trim()==o.Address;
                } catch (OperationCanceledException) { throw; } catch {}
            } else if (policy.ManualUntil <= DateTime.UtcNow && !w.Connecting) {
                ignoreScanUntil=DateTime.UtcNow.AddSeconds(10);
                try { WifiSnapshot scanned=wifi.Read(true,config.CampusProfiles(),cancel); visibleProfiles=scanned.VisibleProfiles; o.CampusVisible=scanned.CampusVisible; o.VisibilityUnknown=scanned.Restricted; }
                catch (Win32Exception ex) { if(ex.NativeErrorCode==5) o.AccessDenied=true; else throw; }
            }
            return o;
        }
        private string CampusAddress() {
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces()) {
                if (!adapter.Id.Equals(config.AdapterId,StringComparison.OrdinalIgnoreCase) || adapter.OperationalStatus!=OperationalStatus.Up) continue;
                IPInterfaceProperties p=adapter.GetIPProperties();
                foreach (UnicastIPAddressInformation ip in p.UnicastAddresses) {
                    foreach (GatewayIPAddressInformation gateway in p.GatewayAddresses) {
                        if (config.IsCampusAddress(ip.Address.ToString(),gateway.Address.ToString())) return ip.Address.ToString();
                    }
                }
            }
            return null;
        }
        private void Connect(Observation o,long version,CancellationToken cancel) {
            busy=true;
            Task.Run(delegate {
                // Revalidate effective internet and user intent immediately before switching Wi-Fi.
                if (Transport.Online(cancel) && !policy.ExplicitCampus) return "Online";
                cancel.ThrowIfCancellationRequested();
                WifiSnapshot current=wifi.Read(false,config.CampusProfiles(),cancel);
                if (!current.RadioOn || current.Connecting || config.IsCampusProfile(current.Profile) || CampusAddress()!=null) return "Changed";
                if (version!=Interlocked.Read(ref revision)) throw new OperationCanceledException();
                string target=config.SelectProfile(current.Profile,visibleProfiles,profileAttempt++);
                ownConnectProfile=target;
                ownConnectUntil=DateTime.UtcNow.AddSeconds(45);
                Log("尝试连接校园网："+target);
                wifi.Connect(target); return "Connecting";
            }).ContinueWith(delegate(Task<string> task) { Post(delegate {
                busy=false;
                if(version!=revision) return;
                if (task.IsFaulted) { policy.Backoff(DateTime.UtcNow); Update("WaitingForCampus"); Schedule((int)Math.Max(1,(policy.NextAttempt-DateTime.UtcNow).TotalSeconds),"Retry",true); }
                else { policy.Backoff(DateTime.UtcNow); Schedule(task.Result=="Online" ? 1 : 30,"ConnectResult",true); }
                Save();
            }); });
        }
        private void Authenticate(Observation o,long version,CancellationToken cancel) {
            policy.LastPost=DateTime.UtcNow; Save(); busy=true;
            string ticket=Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(dataDirectory,"auth-ticket.txt"),ticket);
            Task.Run(delegate {
                cancel.ThrowIfCancellationRequested();
                if(version!=Interlocked.Read(ref revision) || CampusAddress()!=o.Address) return "SourceChanged";
                string powershell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
                return Transport.Run(powershell,"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+Path.Combine(directory,"Campus.Auth.ps1")+"\" -Address "+o.Address+" -Ticket "+ticket,cancel,40000).Trim();
            }).ContinueWith(delegate(Task<string> task) { Post(delegate {
                busy=false;
                if(version!=revision) return;
                string result=task.IsFaulted ? "TemporaryFailure" : task.Result;
                policy.AuthResult(result,DateTime.UtcNow); Save();
                if(policy.AccountBlocked) { Update("AccountNeedsAttention"); if(!warnedAccount) { warnedAccount=true; Notify("校园网账号需要处理","认证返回账号、密码或验证码问题。请检查后用托盘菜单重新尝试。"); } return; }
                Log(result=="Online" ? "校园网自动认证成功。" : "认证暂未完成，继续按退避间隔等待恢复。");
                Schedule(result=="Online" ? 2 : (int)Math.Max(1,(policy.NextAttempt-DateTime.UtcNow).TotalSeconds),"AuthResult",true);
            }); });
        }
        private Policy LoadPolicy() {
            try { return json.Deserialize<Policy>(File.ReadAllText(Path.Combine(dataDirectory,"recovery-state.json"))) ?? new Policy(); } catch { return new Policy(); }
        }
        private void Save() {
            try {
                Directory.CreateDirectory(dataDirectory); string path=Path.Combine(dataDirectory,"recovery-state.json");
                File.WriteAllText(path+".tmp",json.Serialize(policy),Encoding.UTF8);
                if(File.Exists(path)) File.Replace(path+".tmp",path,null); else File.Move(path+".tmp",path);
                File.WriteAllText(Path.Combine(dataDirectory,"runtime-status.json"),json.Serialize(new {
                    State=policy.State, Checks=checks, NextCheckUtc=plannedTime==DateTime.MaxValue ? (DateTime?)null : plannedTime,
                    UpdatedUtc=DateTime.UtcNow
                }),Encoding.UTF8);
            } catch {}
        }
        private void Log(string text) {
            try { string path=Path.Combine(dataDirectory,"recovery.log"); if(File.Exists(path) && new FileInfo(path).Length>262144) { string old=path+".previous"; if(File.Exists(old)) File.Delete(old); File.Move(path,old); } File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+text+Environment.NewLine,Encoding.UTF8); } catch {}
        }
        private void Update(string state) {
            if(lastLoggedState!=state) { Log("状态："+state); lastLoggedState=state; }
            policy.State=state; tray.Text=("CCUT 自动恢复："+Label(state)); pauseItem.Checked=policy.Paused;
        }
        private static string Label(string state) {
            switch(state) {
                case "Online": return "当前网络可上网"; case "Stabilizing": return "确认联网稳定";
                case "ManualGrace": return "等待你的网络切换"; case "Paused": return "已暂停";
                case "WifiOff": return "Wi-Fi 已关闭"; case "Authenticating": return "正在认证";
                case "WaitingForCampus": return "等待校园网出现"; case "WaitingForPortal": return "等待认证服务恢复";
                case "AccountNeedsAttention": return "账号需要处理"; case "InternetOrProxyFault": return "联网或代理故障";
                case "WifiPermissionRequired": return "无线访问权限不足"; default: return "正在恢复或等待重试";
            }
        }
        private void Notify(string title,string text) { tray.ShowBalloonTip(7000,title,text,ToolTipIcon.Info); }
        private void ShowStatus() {
            string next=plannedTime==DateTime.MaxValue ? "没有计划重试" : "约 "+Math.Max(0,(int)(plannedTime-DateTime.UtcNow).TotalSeconds)+" 秒后处理";
            MessageBox.Show("状态："+Label(policy.State)+"\r\n"+next+"\r\n本次运行检查次数："+checks+"\r\n\r\n日志："+Path.Combine(dataDirectory,"recovery.log"),"CCUT 自动恢复",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        private void OpenSettings() {
            try { Process.Start(new ProcessStartInfo(Path.Combine(directory,"Campus.Settings.exe"),"--settings") { UseShellExecute=true }); }
            catch { MessageBox.Show("未能打开设置，请重新运行 CCUT 安装包。","CCUT 自动恢复",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
        }
        protected override void OnFormClosed(FormClosedEventArgs e) {
            disposed=true; CancelWork(); due.Stop(); due.Dispose();
            NetworkChange.NetworkAddressChanged-=AddressChanged;
            Microsoft.Win32.SystemEvents.PowerModeChanged-=PowerChanged;
            foreach(EventLogWatcher w in watchers) { w.Enabled=false; w.Dispose(); }
            tray.Visible=false; tray.Dispose(); wifi.Dispose(); base.OnFormClosed(e);
            if(retryRegistration!=null) retryRegistration.Unregister(null);
            if(retryEvent!=null) retryEvent.Dispose();
            if(stopRegistration!=null) stopRegistration.Unregister(null);
            if(stopEvent!=null) stopEvent.Dispose();
        }
    }
    internal static class Entry {
        [STAThread] private static int Main(string[] args) {
            string root=Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            try {
                if(args.Length==1 && args[0]=="--settings") {
                    Process.Start(new ProcessStartInfo(Path.Combine(root,"Campus.Settings.exe"),"--settings") { UseShellExecute=true });
                    return 0;
                }
                string data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CCUT-AutoLogin");
                Configuration config=new JavaScriptSerializer().Deserialize<Configuration>(File.ReadAllText(Path.Combine(data,"config.json")));
                if(args.Length==1 && args[0]=="--diagnose") {
                    using(Wifi wifi=new Wifi(config.AdapterId)) {
                        WifiSnapshot result=wifi.Read(true,config.CampusProfiles(),CancellationToken.None);
                        File.WriteAllText(Path.Combine(root,"diagnostic.json"),new JavaScriptSerializer().Serialize(result));
                    }
                    return 0;
                }
                bool retry=args.Length==1 && args[0]=="--retry";
                if(args.Length!=0 && !retry) return 64;
                if(retry) {
                    try { using(EventWaitHandle message=EventWaitHandle.OpenExisting("Local\\CCUT-Recovery-Retry-"+WindowsIdentity.GetCurrent().User.Value)) { message.Set(); return 0; } }
                    catch(WaitHandleCannotBeOpenedException) {}
                }
                bool created;
                using(Mutex mutex=new Mutex(true,"Local\\CCUT-Recovery-"+WindowsIdentity.GetCurrent().User.Value,out created)) {
                    if(!created) return 0;
                    Application.EnableVisualStyles();
                    using(Controller controller=new Controller(root,config)) { controller.Start(); if(retry) controller.RequestRetry(); Application.Run(controller); }
                    mutex.ReleaseMutex();
                }
                return 0;
            } catch(Exception ex) {
                try { File.WriteAllText(Path.Combine(root,"controller-error.txt"),ex.GetType().Name+": "+ex.Message); } catch {}
                return 2;
            }
        }
    }
}
