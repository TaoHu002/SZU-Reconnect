using System;
using System.IO;
using System.Net;
using System.Text;
using System.Runtime.InteropServices;

// The private selector is committed together with the vault. A bare adapter
// GUID is a legacy wired profile, never a wildcard for an arbitrary Wi-Fi.
internal sealed class NetworkMismatch:IOException {}
internal sealed class NetworkProfile {
    internal readonly string Id,Ssid,Gateway;
    internal string Exit {get;private set;}
    internal bool Shared {get{return Gateway.Length>0;}}
    internal bool Wifi {get{return Ssid.Length>0;}}
    internal string Title {get{return Shared?"共享路由":Wifi?"无线直连":"有线直连";}}
    internal string Encoded {get{
        if(Shared && !ValidIP(Exit))throw new InvalidDataException();
        return Shared||Wifi?string.Join("|","N1",Id,Ssid,Gateway,Exit):Id;
    }}
    NetworkProfile(string id,string ssid,string gateway,string exit){
        Guid g;
        if(!Guid.TryParse(id,out g)||g==Guid.Empty ||id.Length>38 || id.Trim()!=id)throw new InvalidDataException();
        Id=id;Ssid=ssid;Gateway=gateway;Exit=exit;
        if(Wifi){
            byte[] data=Convert.FromBase64String(ssid);
            if(data.Length<1||data.Length>32||Convert.ToBase64String(data)!=ssid)throw new InvalidDataException();
        }
        if(Shared&&(!ValidIP(gateway)||gateway==exit))throw new InvalidDataException();
    }
    internal static NetworkProfile Parse(string text){
        if(string.IsNullOrEmpty(text)||text.Length>170)return null;
        try{
            var v=text.Split('|');
            if(v.Length==1)return new NetworkProfile(text,"","","");
            if(v.Length!=5||v[0]!="N1")return null;
            var profile=new NetworkProfile(v[1],v[2],v[3],v[4]);
            return profile.Encoded==text?profile:null;
        }catch(FormatException){return null;}catch(InvalidDataException){return null;}
    }
    internal static NetworkProfile Draft(string id,string ssid,string gateway){
        return new NetworkProfile(id,ssid,gateway,"");
    }
    internal static NetworkProfile Select(Adapter nic,bool shared){
        if(nic==null)return null;
        string ssid=nic.Wireless?WifiIdentity.Current(nic.Id):"";
        if((nic.Wireless&&string.IsNullOrEmpty(ssid))||(shared&&(!ValidIP(nic.Gateway)||nic.IsVirtual)))return null;
        return Draft(nic.Id,ssid,shared?nic.Gateway:"");
    }
    internal bool Matches(Adapter nic){
        return nic!=null && Matches(nic.Id,nic.Wireless,nic.Wireless?WifiIdentity.Current(nic.Id):"",nic.Gateway)
            && (!Shared||!nic.IsVirtual);
    }
    internal bool Matches(string id,bool wifi,string ssid,string gateway){
        return string.Equals(Id,id,StringComparison.OrdinalIgnoreCase)&&Wifi==wifi&&Ssid==ssid&&(!Shared||Gateway==gateway);
    }
    internal static bool ValidIP(string s){
        IPAddress ip;
        return IPAddress.TryParse(s,out ip)&&Adapter.UsableV4(ip)&&ip.ToString()==s&&!PortalTransport.FakeIp(ip);
    }
    // Only the verified HTTPS page may establish an exit. The local socket
    // still binds to the local address. A saved exit can never drift silently.
    internal bool Confirm(string local,string observed){
        if(!ValidIP(local)||!ValidIP(observed))return false;
        if(!Shared)return observed==local;
        if(local==observed || observed==Gateway || (Exit!=""&&Exit!=observed))return false;
        Exit=observed;return true;
    }
    internal bool ClientMatches(string local,string echo){
        return Shared?ValidIP(Exit)&&Exit==echo:echo==""||echo==local;
    }
}

internal static class WifiIdentity {
    [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint version,IntPtr reserved,out uint negotiated,out IntPtr handle);
    [DllImport("wlanapi.dll")] static extern uint WlanQueryInterface(IntPtr handle,ref Guid id,int op,IntPtr reserved,out uint size,out IntPtr data,IntPtr kind);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr data);
    [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(IntPtr handle,IntPtr reserved);
    internal static string Current(string id){
#if UI_PREVIEW
        return Convert.ToBase64String(Encoding.UTF8.GetBytes("SZU_WLAN"));
#else
        // Prefer the SSID-only WinRT API. Native Wi-Fi may be denied
        // precise-location access, especially to a background task.
        string connected=FromConnectivity(id);
        if(connected!=null)return connected;
        IntPtr h=IntPtr.Zero,data=IntPtr.Zero;
        try{
            uint v,n;Guid guid;
            if(!Guid.TryParse(id,out guid)||WlanOpenHandle(2,IntPtr.Zero,out v,out h)!=0)return null;
            // WLAN_CONNECTION_ATTRIBUTES starts with two DWORDs and a
            // WCHAR[256], followed by DOT11_SSID. No password/profile XML.
            if(WlanQueryInterface(h,ref guid,7,IntPtr.Zero,out n,out data,IntPtr.Zero)!=0 ||
               n<556 || data==IntPtr.Zero || Marshal.ReadInt32(data)!=1)return null;
            int count=Marshal.ReadInt32(data,520);
            if(count<1||count>32)return null;
            byte[] bytes=new byte[count];Marshal.Copy(IntPtr.Add(data,524),bytes,0,count);
            return Convert.ToBase64String(bytes);
        }catch{return null;}
        finally{if(data!=IntPtr.Zero)WlanFreeMemory(data);if(h!=IntPtr.Zero)WlanCloseHandle(h,IntPtr.Zero);}
#endif
    }
    static string FromConnectivity(string id){
        try{
            Guid wanted;
            if(!Guid.TryParse(id,out wanted))return null;
            const string ns="Windows.Networking.Connectivity.";
            const string suffix=", Windows.Networking.Connectivity, ContentType=WindowsRuntime";
            var info=Type.GetType(ns+"NetworkInformation"+suffix,true);
            var profile=Type.GetType(ns+"ConnectionProfile"+suffix,true);
            var card=Type.GetType(ns+"NetworkAdapter"+suffix,true);
            var details=Type.GetType(ns+"WlanConnectionProfileDetails"+suffix,true);
            var current=(System.Collections.IEnumerable)info.GetMethod("GetConnectionProfiles").Invoke(null,null);
            foreach(object entry in current){
                var adapter=profile.GetProperty("NetworkAdapter").GetValue(entry,null);
                if(adapter==null||(Guid)card.GetProperty("NetworkAdapterId").GetValue(adapter,null)!=wanted)continue;
                var wlan=profile.GetProperty("WlanConnectionProfileDetails").GetValue(entry,null);
                if(wlan==null)continue;
                string ssid=(string)details.GetMethod("GetConnectedSsid").Invoke(wlan,null);
                if(string.IsNullOrEmpty(ssid)||ssid.IndexOf('\uFFFD')>=0||ssid.IndexOf('\0')>=0)continue;
                byte[] bytes=new UTF8Encoding(false,true).GetBytes(ssid);
                if(bytes.Length>0&&bytes.Length<=32)return Convert.ToBase64String(bytes);
            }
        }catch{ /* Older Windows or a restricted account. */ }
        return null;
    }
    internal static string Label(string ssid){
        try{
            string s=new UTF8Encoding(false,true).GetString(Convert.FromBase64String(ssid));
            foreach(char c in s)if(char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)return "已绑定无线网络";
            return s;
        }catch{return "已绑定无线网络";}
    }
}
