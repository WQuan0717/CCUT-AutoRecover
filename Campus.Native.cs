using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CcutRecovery {
    public sealed class WifiSnapshot {
        public bool RadioOn;
        public bool Connecting;
        public bool Connected;
        public string Profile = "";
        public string Ssid = "";
        public bool CampusVisible;
        public string[] VisibleProfiles = new string[0];
        public bool Restricted;
    }
    public sealed class Wifi : IDisposable {
        [StructLayout(LayoutKind.Sequential)] private struct Notification {
            public uint Source, Code; public Guid Interface; public uint Size; public IntPtr Data;
        }
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] private struct Connection {
            public int Mode;
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Ssid, BssidList; public int BssType; public uint Flags;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Ssid {
            public uint Length;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst=32)] public byte[] Bytes;
            public string Text { get { return Encoding.UTF8.GetString(Bytes, 0, (int)Math.Min(Length, 32)); } }
        }
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] private struct Available {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Profile;
            public Ssid Ssid; public int Bss; public uint BssCount; public int Connectable; public uint Reason, PhyCount;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst=8)] public int[] Phys;
            public int MorePhys; public uint Signal; public int Security, Auth, Cipher; public uint Flags, Reserved;
        }
        private delegate void Callback(ref Notification notice, IntPtr context);
        [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] private static extern uint WlanRegisterNotification(IntPtr handle, uint sources, bool ignoreDuplicate, Callback callback, IntPtr context, IntPtr reserved, out uint previous);
        [DllImport("wlanapi.dll")] private static extern uint WlanQueryInterface(IntPtr handle, ref Guid id, int opcode, IntPtr reserved, out uint size, out IntPtr data, out int type);
        [DllImport("wlanapi.dll")] private static extern uint WlanGetAvailableNetworkList(IntPtr handle, ref Guid id, uint flags, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] private static extern uint WlanScan(IntPtr handle, ref Guid id, IntPtr ssid, IntPtr ie, IntPtr reserved);
        [DllImport("wlanapi.dll", CharSet=CharSet.Unicode)] private static extern uint WlanConnect(IntPtr handle, ref Guid id, ref Connection connection, IntPtr reserved);
        [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);
        private IntPtr handle;
        private Guid id;
        private Callback callback;
        private AutoResetEvent scanCompleted = new AutoResetEvent(false);
        private volatile bool scanning;
        public event Action<string> Changed;
        public Wifi(string adapter) {
            id = Guid.Parse(adapter); uint version;
            Check(WlanOpenHandle(2, IntPtr.Zero, out version, out handle),"WlanOpenHandle");
            callback = OnNotification; uint previous;
            Check(WlanRegisterNotification(handle, 8, true, callback, IntPtr.Zero, IntPtr.Zero, out previous),"WlanRegisterNotification");
        }
        private void OnNotification(ref Notification notice, IntPtr context) {
            if (notice.Interface != id) return;
            if (notice.Code == 7 || notice.Code == 8) {
                scanCompleted.Set();
                if (scanning) return;
            }
            Action<string> changed = Changed;
            if (changed != null && (notice.Code == 19 || notice.Code == 13 || notice.Code == 27 || notice.Code == 6)) changed("WifiAvailable");
        }
        private IntPtr Query(int opcode) {
            uint size; IntPtr data; int type;
            Check(WlanQueryInterface(handle, ref id, opcode, IntPtr.Zero, out size, out data, out type),"WlanQueryInterface("+opcode+")"); return data;
        }
        public WifiSnapshot Read(bool scan, string[] campusProfiles, CancellationToken cancel) {
            WifiSnapshot result = new WifiSnapshot();
            IntPtr data = Query(4);
            try {
                int count = Math.Min(Marshal.ReadInt32(data), 64);
                for (int i = 0; i < count; i++) {
                    if (Marshal.ReadInt32(data, 4 + i * 12 + 4) == 1 && Marshal.ReadInt32(data, 4 + i * 12 + 8) == 1) result.RadioOn = true;
                }
            } finally { WlanFreeMemory(data); }
            if (!result.RadioOn) return result;
            data = Query(6); int state;
            try { state = Marshal.ReadInt32(data); } finally { WlanFreeMemory(data); }
            result.Connecting = state == 5 || state == 6 || state == 7;
            if (state == 1) {
                result.Connected = true;
                try {
                    data = Query(7);
                    try {
                        result.Profile = Marshal.PtrToStringUni(IntPtr.Add(data, 8));
                        Ssid ssid = (Ssid)Marshal.PtrToStructure(IntPtr.Add(data, 520), typeof(Ssid));
                        result.Ssid = ssid.Text;
                    } finally { WlanFreeMemory(data); }
                } catch (System.ComponentModel.Win32Exception ex) { if(ex.NativeErrorCode==5) result.Restricted=true; else throw; }
            }
            if (scan) {
                scanning = true; scanCompleted.Reset();
                try {
                    uint scanResult=WlanScan(handle, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if(scanResult==5) { result.Restricted=true; return result; }
                    Check(scanResult);
                    WaitHandle.WaitAny(new WaitHandle[] { scanCompleted, cancel.WaitHandle }, 6000);
                    cancel.ThrowIfCancellationRequested();
                } finally { scanning = false; }
            }
            if (scan) {
                try { result.VisibleProfiles = Visible(campusProfiles); result.CampusVisible = result.VisibleProfiles.Length > 0; }
                catch(System.ComponentModel.Win32Exception ex) { if(ex.NativeErrorCode==5) result.Restricted=true; else throw; }
            }
            return result;
        }
        public string[] Visible(string[] profiles) {
            IntPtr list; Check(WlanGetAvailableNetworkList(handle, ref id, 0, IntPtr.Zero, out list));
            try {
                Dictionary<string,uint> strengths = new Dictionary<string,uint>(StringComparer.Ordinal);
                int count = Math.Min(Marshal.ReadInt32(list), 1024); int stride = Marshal.SizeOf(typeof(Available));
                for (int i = 0; i < count; i++) {
                    Available item = (Available)Marshal.PtrToStructure(IntPtr.Add(list, 8 + i * stride), typeof(Available));
                    if (Array.IndexOf(profiles,item.Profile)>=0 && item.Connectable != 0) {
                        uint previous;
                        if(!strengths.TryGetValue(item.Profile,out previous) || item.Signal>previous) strengths[item.Profile]=item.Signal;
                    }
                }
                List<string> visible = new List<string>(strengths.Keys);
                visible.Sort(delegate(string a,string b) { int signal=strengths[b].CompareTo(strengths[a]); return signal!=0 ? signal : Array.IndexOf(profiles,a).CompareTo(Array.IndexOf(profiles,b)); });
                return visible.ToArray();
            } finally { WlanFreeMemory(list); }
        }
        public void Connect(string profile) {
            Connection connection = new Connection { Mode=0, Profile=profile, BssType=1 };
            Check(WlanConnect(handle, ref id, ref connection, IntPtr.Zero));
        }
        private static void Check(uint error) { Check(error,"WLAN"); }
        private static void Check(uint error,string operation) { if (error != 0) throw new System.ComponentModel.Win32Exception((int)error,operation+": "+error); }
        public void Dispose() {
            if (handle != IntPtr.Zero) { uint old; WlanRegisterNotification(handle, 0, true, null, IntPtr.Zero, IntPtr.Zero, out old); WlanCloseHandle(handle, IntPtr.Zero); handle=IntPtr.Zero; }
            scanCompleted.Dispose();
        }
    }
}
