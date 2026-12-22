using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("CCUT 校园网自动恢复")]
[assembly: AssemblyProduct("CCUT AutoRecover")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]
internal sealed class PackageFile { public string Name { get; set; } public string Sha256 { get; set; } }
internal sealed class PackageManifest { public string Version { get; set; } public PackageFile[] Files { get; set; } }
internal static class CampusPackage {
    private static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CCUT-AutoLogin");
    private static string Digest(string file) {
        using (SHA256 hash=SHA256.Create()) using(Stream input=File.OpenRead(file)) return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
    }
    private static void Extract(string destination) {
        if (Directory.Exists(destination) || File.Exists(destination)) throw new IOException("Extraction target must be new.");
        Directory.CreateDirectory(destination);
        using(Stream resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Campus.Payload.zip")) {
            if(resource==null) throw new InvalidDataException("Missing package payload.");
            using(ZipArchive zip=new ZipArchive(resource,ZipArchiveMode.Read)) {
                foreach(ZipArchiveEntry entry in zip.Entries) {
                    if(entry.FullName!=entry.Name || entry.Name.IndexOfAny(new char[]{'/','\\',':'})>=0 || entry.Length>8*1024*1024) throw new InvalidDataException("Invalid package entry.");
                    using(Stream source=entry.Open()) using(Stream target=new FileStream(Path.Combine(destination,entry.Name),FileMode.CreateNew)) source.CopyTo(target);
                }
            }
        }
        PackageManifest manifest=new JavaScriptSerializer().Deserialize<PackageManifest>(File.ReadAllText(Path.Combine(destination,"package-manifest.json"),Encoding.UTF8));
        if(manifest==null || manifest.Files==null || manifest.Files.Length<8) throw new InvalidDataException("Invalid manifest.");
        foreach(PackageFile file in manifest.Files) {
            if(file.Name!=Path.GetFileName(file.Name) || !String.Equals(Digest(Path.Combine(destination,file.Name)),file.Sha256,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Package integrity check failed.");
        }
        File.Copy(Assembly.GetExecutingAssembly().Location,Path.Combine(destination,"Campus.Settings.exe"));
    }
    [STAThread] private static int Main(string[] args) {
        string extracted=null;
        bool detached=false;
        try {
            CcutRecovery.CampusWindow.EnableDpi();
            Application.EnableVisualStyles();
            string mode=args.Length==0 ? "" : args[0];
            if(mode=="--extract-only") {
                if(args.Length!=2) return 64;
                Extract(Path.GetFullPath(args[1])); return 0;
            }
            if(args.Length>1 || (mode!="" && mode!="--settings" && mode!="--uninstall" && mode!="--validate-ui")) return 64;
            string root=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            bool installed=String.Equals(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar),Path.GetFullPath(Data).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase);
            if(installed && (mode=="" || mode=="--settings") && File.Exists(Path.Combine(root,"config.json")))
                return CcutRecovery.AccountEditor.Run(root);
            // Run uninstall from a temporary payload and exit this installed EXE first,
            // so Windows can remove the program without a delayed shell deletion.
            if(!installed || mode=="--uninstall") {
                string parent=Path.Combine(Path.GetTempPath(),"CCUT-AutoLogin-Packages");
                Directory.CreateDirectory(parent);
                extracted=Path.Combine(parent,Guid.NewGuid().ToString("N"));
                Extract(extracted); root=extracted;
            }
            string script=Path.Combine(root,"Setup.ps1");
            string powershell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
            string flags=mode=="--uninstall" ? " -Uninstall" : mode=="--validate-ui" ? " -ValidateOnly" : installed || mode=="--settings" ? " -SettingsOnly" : "";
            ProcessStartInfo start=new ProcessStartInfo(powershell,"-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File \""+script+"\""+flags) { UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=root };
            using(Process process=Process.Start(start)) {
                if(installed && mode=="--uninstall") { detached=true;return 0; }
                process.WaitForExit();
                if(process.ExitCode!=0) {
                    if(mode!="--validate-ui") MessageBox.Show("未能完成安装或配置，请确认安装文件完整，并使用当前 Windows 用户重试。","CCUT 自动恢复",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return process.ExitCode;
                }
            }
            return 0;
        } catch(Exception error) {
            if(args.Length>0 && (args[0]=="--extract-only" || args[0]=="--validate-ui")) return 2;
            MessageBox.Show("安装包未能启动（"+error.GetType().Name+"）。请把安装程序放到本地可写目录后重试。","CCUT 自动恢复",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 2;
        } finally {
            if(extracted!=null && !detached) {
                try {
                    string full=Path.GetFullPath(extracted);
                    string parent=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"CCUT-AutoLogin-Packages"))+Path.DirectorySeparatorChar;
                    if(full.StartsWith(parent,StringComparison.OrdinalIgnoreCase)) Directory.Delete(full,true);
                } catch {}
            }
        }
    }
}
