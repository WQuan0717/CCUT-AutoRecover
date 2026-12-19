using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Management.Automation;
using System.Net.NetworkInformation;
using System.Security;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml;

namespace CcutRecovery {
    // Editing runs in Campus.Settings.exe, independent of the controller restarted on save.
    internal static class AccountEditor {
        internal sealed class Adapter {
            public Guid Id;
            public string Label {get;set;}
        }
        internal static List<Adapter> Adapters() {
            var physical=new HashSet<Guid>();
            using(var query=new ManagementObjectSearcher(@"root\StandardCimv2",
                    "SELECT InterfaceGuid FROM MSFT_NetAdapter WHERE HardwareInterface = TRUE"))
            using(var rows=query.Get()) {
                foreach(ManagementObject row in rows)using(row) {
                    Guid id;
                    if(Guid.TryParse(Convert.ToString(row["InterfaceGuid"]),out id))physical.Add(id);
                }
            }
            var list=new List<Adapter>();
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
                Guid id;
                if(nic.NetworkInterfaceType==NetworkInterfaceType.Wireless80211&&Guid.TryParse(nic.Id,out id)&&physical.Contains(id))
                    list.Add(new Adapter{Id=id,Label=nic.Name+"  ·  "+nic.Description});
            }
            return list;
        }
        // Read only the display name. PowerShell validates any existing credential at save time.
        internal static string ReadUser(string root) {
            string file=Path.Combine(root,"credential.xml");
            if(!File.Exists(file))return "";
            using(var reader=XmlReader.Create(file,new XmlReaderSettings{
                DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1024*1024})){
                while(reader.Read()){
                    if(reader.NodeType==XmlNodeType.Element&&reader.LocalName=="S"&&reader.GetAttribute("N")=="UserName")
                        return XmlConvert.DecodeName(reader.ReadElementContentAsString());
                }
            }
            return "";
        }
        internal static SettingsWindow Open(string root,Func<List<Adapter>> enumerate) {
            var config=new JavaScriptSerializer().Deserialize<Configuration>(File.ReadAllText(Path.Combine(root,"config.json")));
            Guid previous=Guid.Parse(config.AdapterId);
            string current=ReadUser(root);
            var form=new SettingsWindow(true,current.Length>0);
            form.UserBox.Text=current;
            form.ProfilesBox.Lines=config.CampusProfiles();
            form.AdapterBox.Enabled=form.SaveAction.Enabled=false;
            string help=form.Feedback.Text;
            form.Feedback.Text="正在读取无线网卡…";
            bool saving=false;
            form.Shown+=async delegate {
                try {
                    var adapters=await Task.Run(enumerate);
                    if(form.IsDisposed||form.Disposing)return;
                    int selected=-1;
                    foreach(var adapter in adapters){
                        int index=form.AdapterBox.Items.Add(adapter);
                        if(adapter.Id==previous)selected=index;
                    }
                    form.AdapterBox.SelectedIndex=selected;
                    form.AdapterBox.Enabled=form.SaveAction.Enabled=adapters.Count>0;
                    form.Feedback.Text=adapters.Count==0?"未找到可用无线网卡，请启用后重新打开。":
                        selected<0?"原网卡不可用，请重新选择无线网卡。":help;
                }catch(Exception){
                    if(!form.IsDisposed)form.Feedback.Text="无法读取网卡，请检查无线设备后重新打开。";
                }
            };
            form.FormClosing+=delegate(object sender,FormClosingEventArgs e){if(saving)e.Cancel=true;};
            form.SaveAction.Click+=async delegate {
                if(saving)return;
                string user=form.UserBox.Text.Trim();
                var adapter=form.AdapterBox.SelectedItem as Adapter;
                string[] profiles=form.ProfilesBox.Lines;
                if(user.Length==0){form.Feedback.Text="请填写学号或校园网账号。";form.UserBox.Focus();return;}
                if(adapter==null){form.Feedback.Text="请选择无线网卡。";form.AdapterBox.Focus();return;}
                if(String.IsNullOrWhiteSpace(form.ProfilesBox.Text)){form.Feedback.Text="至少填写一个校园网 Wi-Fi 名称。";form.ProfilesBox.Focus();return;}
                if(form.PasswordBox.TextLength==0&&user!=current){
                    form.Feedback.Text="更换账号时请填写新密码。";form.PasswordBox.Focus();return;
                }
                bool desktop=form.DesktopBox.Checked;
                bool ok=false;
                using(var secret=new SecureString()){
                    foreach(char c in form.PasswordBox.Text)secret.AppendChar(c);
                    secret.MakeReadOnly();form.PasswordBox.Clear();form.MaskPassword();
                    saving=true;
                    form.Feedback.Text="正在保存并重新启动自动恢复，请稍候…";
                    form.Controls[0].Enabled=false;
                    try {
                        var result=await Task.Run(()=>Save(root,adapter.Id,user,secret,profiles,desktop));
                        MessageBox.Show(form,result,"CCUT 自动恢复",MessageBoxButtons.OK,MessageBoxIcon.Information);
                        ok=true;
                    }catch(Exception){
                        form.Feedback.Text="保存未完成。请检查网络名称、密码及任务计划权限后重试。";
                    }finally{saving=false;form.Controls[0].Enabled=true;}
                }
                if(ok)form.Close();
            };
            return form;
        }

        // Keep the existing PowerShell install transaction and pass a typed SecureString.
        // Load the PowerShell engine only after Save is pressed.
        internal static string Save(string root,Guid adapter,string username,SecureString password,string[] profiles,bool desktop) {
            using(var ps=PowerShell.Create()){
                ps.AddCommand("Import-Module").AddParameter("Name",Path.Combine(root,"Campus.Install.psm1"))
                    .AddParameter("ErrorAction","Stop");
                ps.Invoke();ps.Commands.Clear();
                ps.AddCommand("Update-CampusAccount").AddParameter("Directory",root)
                    .AddParameter("AdapterId",adapter.ToString("B")).AddParameter("UserName",username)
                    .AddParameter("Profiles",profiles).AddParameter("Desktop",desktop).AddParameter("ErrorAction","Stop");
                if(password.Length>0)ps.AddParameter("Password",password);
                var result=ps.Invoke();
                if(ps.HadErrors||result.Count!=1)throw new InvalidOperationException();
                return result[0].ToString();
            }
        }
        internal static int Run(string root) {
            using(var editor=Open(root,Adapters)) Application.Run(editor);
            return 0;
        }
    }
}
