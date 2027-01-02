using System;
using System.IO;
using System.Text;

internal partial class SelfTest {
    static void NetworkTests(){
        const string id="{00000000-0000-0000-0000-000000000099}",gw="192.168.1.1";
        string name=Convert.ToBase64String(Encoding.UTF8.GetBytes("深大 | Wi-Fi"));
        string router="N1|"+id+"|"+name+"|"+gw+"|10.8.0.15";
        var p=NetworkProfile.Parse(router);
        Assert(p!=null&&p.Shared&&p.Wifi&&p.Encoded==router&&p.Title=="共享路由","router round trip");
        Assert(p.Matches(id,true,name,gw)&&!p.Matches(id,true,null,gw)&&!p.Matches(id,true,"QQ==",gw),"wifi identity");
        Assert(!p.Matches(id,true,name,"192.168.1.2")&&!p.Matches(id,false,name,gw)&&!p.Matches("other",true,name,gw),"binding strict");
        Assert(p.Confirm("192.168.1.5","10.8.0.15")&&p.Confirm("192.168.1.6","10.8.0.15"),"local DHCP");
        Assert(!p.Confirm("192.168.1.5","10.8.0.16")&&p.Exit=="10.8.0.15","no silent exit migration");
        Assert(p.ClientMatches("192.168.1.5","10.8.0.15")&&!p.ClientMatches("192.168.1.5","")&&
               !p.ClientMatches("192.168.1.5","192.168.1.5"),"portal challenge must independently agree");
        Assert(!NetworkProfile.Parse(id).Matches(id,true,name,gw),"legacy only wired");
        Assert(NetworkProfile.Parse("N1|"+id+"|"+name+"||").Matches(id,true,name,""),"wireless direct");
        Assert(NetworkProfile.Parse("N1|"+id+"||"+gw+"|10.8.0.1").Matches(id,false,"",gw),"wired router");
        foreach(string invalid in new[]{null,"","bad",router+"|","N1|"+id+"|||","N1|"+id+"|!!||",
              "N1|"+id+"||"+gw+"|","N1|"+id+"||"+gw+"|"+gw,"N1|"+id+"|||10.8.0.1",
              "N1|"+id+"|"+Convert.ToBase64String(new byte[33])+"||",router.Replace(gw,"198.18.0.1")})
            Assert(NetworkProfile.Parse(invalid)==null,"reject damaged or partial bindings");
        foreach(int reason in new[]{15,16,17}){
            var h=new Health();h.Note(p.Title);
            string row=Journal.Line(h,reason,Journal.Now(),12);
            Assert(RetryState.Known(reason)&&Journal.Valid(row.Split('\t'))&&!row.Contains(gw)&&!row.Contains(p.Exit)&&
                !row.Contains(name)&&!row.Contains(id),"binding metadata stays private");
        }
        string file=File.Exists("tests/network.csv")?"tests/network.csv":"../tests/network.csv";
        int cases=0;
        foreach(string line in File.ReadLines(file)){
            if(line.StartsWith("#"))continue;
            string[] v=line.Split(',');
            var draft=NetworkProfile.Draft(id,"",v[0]=="1"?gw:"");
            Assert(draft.Confirm(v[1],v[2])==(v[3]=="1"),"same network fixtures as macOS "+line);cases++;
        }
        Assert(cases==25,"all shared binding cases");
        var recovered=new SyntheticLogin{Shared=true,After=0};
        Assert(recovered.Run()==0&&recovered.Probes==2&&recovered.Reads==1&&recovered.Sends==0&&recovered.Writes==0,
            "another device restored the session while acquiring challenge");
        var exitChanged=new SyntheticLogin{Shared=true,After=17};
        Assert(exitChanged.Run()==17&&exitChanged.Sends==0&&exitChanged.Writes==0,"gateway changed after preparation");
        var uncertain=new SyntheticLogin{Shared=true,After=12};
        Assert(uncertain.Run()==45&&uncertain.Sends==0&&uncertain.Writes==0,"ambiguous last check");
        var shared=new SyntheticLogin{Shared=true,After=11,Late=0};
        Assert(shared.Run()==1&&shared.Probes==3&&shared.Sends==1&&shared.Writes==1,"common session rechecked before commit");
        var health=new Health();int calls=0;
        Assert(Cycle.Run(health,()=>17,()=>calls++,()=>calls++,()=>++calls)==17&&calls==0,"stop before recovery when exit changed");
    }
}
