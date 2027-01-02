using System;
using System.IO;
using System.Threading;

// The scheduled task stays enabled. Only an open handle blocks a tick.
// Neither a failed installer nor a reboot can strand a persisted "paused" flag.
internal static class Maintenance {
    internal static string Gate(string root){return Path.Combine(root,".worker.lock");}
    internal static IDisposable Worker(string root){
        string path=Gate(root);
        if(!Installation.Present(path))throw new FileNotFoundException();
        return File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None);
    }
    internal static IDisposable Exclusive(string root,int retries=250){
        string path=Gate(root);
        Installation.Present(path);
        for(int i=0;;i++){
            try{return File.Open(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException e){
                if((e.HResult&0xffff)!=32 || i>=retries)throw;
                Thread.Sleep(250);
            }
        }
    }

    // New credentials and the adapter must take effect together. Slot 0 uses
    // the original filenames, so an upgrade need not read or move credentials.
    // The selector is one byte, never a path supplied by a configuration file.
    internal static string Selector(string vault){return Path.Combine(vault,"active.slot");}
    internal static string Key(string vault,bool slot){return Path.Combine(vault,slot?"campus.alt.dat":"campus.dat");}
    internal static string Adapter(string vault,bool slot){return Path.Combine(vault,slot?"adapter.alt.txt":"adapter.txt");}
    internal static bool Active(string vault){
        string selector=Selector(vault);
        if(!Installation.Present(selector))return false;
        using(var f=File.Open(selector,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
            int slot=f.ReadByte();
            if(slot<0 || slot>1 || f.Length!=1)throw new InvalidDataException("配置索引损坏");
            return slot==1;
        }
    }
    internal static void ClearSlot(string vault,bool slot){
        foreach(string path in new[]{Key(vault,slot),Adapter(vault,slot)})
            if(Installation.Present(path))File.Delete(path);
    }
    internal static void StagePair(Installation.Changes changes,string vault,string adapter,byte[] encrypted){
        bool slot=!Active(vault);
        ClearSlot(vault,slot);
        changes.Inactive(Adapter(vault,slot),System.Text.Encoding.UTF8.GetBytes(adapter));
        changes.Inactive(Key(vault,slot),encrypted);
        changes.Replace(Selector(vault),t=>File.WriteAllBytes(t,new byte[]{(byte)(slot?1:0)}));
    }
}
