using System;
using CcutRecovery;
public static class Scenarios {
    private static int tests;
    private static DateTime now=new DateTime(2026,10,5,12,0,0,DateTimeKind.Utc);
    private static void Expect(bool value,string name) { if(!value) throw new Exception("FAIL: "+name); Console.WriteLine("PASS: "+name); tests++; }
    private static Observation OfflineVisible() { return new Observation { CampusVisible=true }; }
    public static int Main() {
        try {
            Policy p=new Policy();
            p.SetPause(15,now);
            Expect(!p.Expired(now.AddMinutes(14),true)&&p.Expired(now.AddMinutes(15),false),"Timed pause survives restart until expiry");
            p.SetPause(-1,now);
            Expect(!p.Expired(now.AddDays(1),false)&&p.Expired(now,true),"Resume on next launch");
            p.SetPause(-2,now);
            Expect(!p.Expired(now.AddYears(1),true),"Permanent pause");
            p.RetryNow();Expect(!p.Paused&&!p.ResumeOnLaunch&&p.PauseEndTicks==0,"Manual retry clears deadline");
            Outage alert=new Outage();
            Expect(!alert.Alert(now,true)&&!alert.Alert(now.AddMinutes(4),true)&&alert.Alert(now.AddMinutes(5),true)&&!alert.Alert(now.AddHours(1),true),"Outage only alerts once");
            Expect(!alert.Alert(now.AddHours(2),false)&&!alert.Alert(now.AddHours(3),true),"New outage starts fresh");
            p=new Policy();
            Expect(p.Choose(OfflineVisible(),now).Action=="Connect","1: Offline + campus visible connects");
            Observation portal=new Observation { CampusConnected=true, PortalReady=true, Address="10.243.26.195" };
            Expect(p.Choose(portal,now).Action=="Authenticate","1: Connected campus automatically authenticates");

            p=new Policy(); p.ManualChoice(false,now);
            Expect(p.Choose(OfflineVisible(),now.AddSeconds(30)).State=="ManualGrace","2: Manual disconnect is respected");
            Observation alternate=new Observation { Online=true, CampusVisible=true };
            Expect(p.Choose(alternate,now.AddSeconds(40)).Action=="Wait","2: Working phone network is preserved");
            Expect(p.Choose(alternate,now.AddMinutes(10)).Delay==0,"2: No background timer after stable alternative internet");
            Expect(p.Choose(alternate,now.AddDays(1)).Action=="Wait","2: Campus return cannot steal working alternative");

            p=new Policy(); p.ManualChoice(false,now);
            Expect(p.Choose(OfflineVisible(),now.AddSeconds(299)).Action=="Wait","3: Manual protection remains until five minutes");
            Expect(p.Choose(OfflineVisible(),now.AddSeconds(300)).Action=="Connect","3: Persistent offline resumes campus recovery");
            p.ManualChoice(false,now.AddSeconds(301));
            Expect(p.Choose(OfflineVisible(),now.AddSeconds(400)).State=="ManualGrace","3: New real manual choice restarts protection");

            p=new Policy(); Observation absent=new Observation();
            int[] delays={30,60,120,300,300}; DateTime clock=now;
            for(int i=0;i<delays.Length;i++) { Decision d=p.Choose(absent,clock); Expect(d.State=="WaitingForCampus" && d.Delay==delays[i],"4: Missing campus backs off to "+delays[i]+" seconds"); clock=clock.AddSeconds(d.Delay); }
            p.Progress(); Expect(p.Choose(OfflineVisible(),clock).Action=="Connect","4: Campus reappearance advances recovery");

            p=new Policy(); Observation unavailable=new Observation { CampusConnected=true };
            Expect(p.Choose(unavailable,now).State=="WaitingForPortal","5: Portal outage waits without disconnecting Wi-Fi");
            for(int i=0;i<12;i++) p.AuthResult("TemporaryFailure",now.AddMinutes(i*5));
            Expect(!p.AccountBlocked,"5: Repeated server/transport failures never permanently block authentication");
            p.Progress(); Expect(p.Choose(portal,now.AddHours(2)).Action=="Authenticate","5: Recovered portal authenticates after prolonged outage");
            p.LastPost=now; Expect(p.Choose(portal,now.AddSeconds(10)).State=="AuthenticationCooldown","5: Credential submissions cannot flood server");
            p.AuthResult("AccountError",now);
            Expect(p.Choose(portal,now.AddHours(3)).Delay==0 && p.AccountBlocked,"5: Explicit account error stops automated submissions");
            p.RetryNow(); Expect(p.Choose(portal,now.AddHours(3)).Action=="Authenticate","5: Explicit retry can resume after corrected credentials");

            p=new Policy(); Expect(p.Choose(absent,now).State=="WaitingForCampus","6: Startup outage enters recovery");
            Expect(p.Choose(alternate,now.AddSeconds(20)).State=="Stabilizing","6: Alternative internet cancels outage recovery");
            Expect(p.Choose(alternate,now.AddSeconds(51)).State=="Online" && p.Choose(alternate,now.AddSeconds(51)).Delay==0,"6: Stable internet has no polling timer");

            p=new Policy(); p.Paused=true;
            Expect(p.Choose(OfflineVisible(),now).Delay==0,"Pause overrides all automatic recovery");
            p.Paused=false; Observation radioOff=OfflineVisible(); radioOff.RadioOn=false;
            Expect(p.Choose(radioOff,now.AddDays(1)).State=="WifiOff" && p.Choose(radioOff,now).Delay==0,"Wi-Fi off never re-enables radio or schedules retry");
            p=new Policy(); p.AmbiguousDisconnect(now);
            Expect(p.Choose(OfflineVisible(),now.AddSeconds(30)).State=="ManualGrace","Unknown disconnect gives sixty-second grace");
            Expect(p.Choose(OfflineVisible(),now.AddSeconds(61)).Action=="Connect","Unknown disconnect does not disable recovery forever");

            p=new Policy(); Observation restricted=new Observation { VisibilityUnknown=true };
            Expect(p.Choose(restricted,now).Action=="Connect","Location restriction can fall back to saved campus profile");
            p=new Policy(); p.ManualChoice(false,now);
            Expect(p.Choose(restricted,now.AddSeconds(20)).State=="ManualGrace","Permission fallback still respects user protection");
            p=new Policy(); p.ExplicitCampus=true;
            Observation explicitCampus=new Observation { Online=true,CampusConnected=true,PortalReady=true };
            Expect(p.Choose(explicitCampus,now).Action=="Authenticate","Explicitly chosen campus authenticates even with phone internet");
            p=new Policy(); p.RetryNow();
            Expect(p.Choose(alternate,now).Action=="Connect","Explicit tray request can connect campus while another network works");
            p=new Policy(); Observation proxyFault=new Observation { CampusConnected=true,CampusOnline=true };
            Expect(p.Choose(proxyFault,now).State=="InternetOrProxyFault","Working campus + broken effective route does not repeat authentication");
            p=new Policy(); Observation connecting=new Observation { WifiConnecting=true,CampusVisible=true };
            Expect(p.Choose(connecting,now).Action=="Wait","An existing Wi-Fi connection attempt is not interrupted");
            p=new Policy(); p.Choose(alternate,now); p.Choose(absent,now.AddSeconds(10));
            Expect(p.SuccessSince==DateTime.MinValue,"Brief success does not reset recovery backoff");
            Configuration config=new Configuration { Profiles=new string[] { "CCUT-5G", "CCUT-STU5G" } };
            Expect(config.IsCampusProfile("CCUT-5G") && config.IsCampusProfile("CCUT-STU5G"),"Both approved campus names are recognized");
            Expect(!config.IsCampusProfile("CCUT-5G-Guest") && !config.IsCampusProfile("Other-WiFi"),"Unlisted Wi-Fi names are not treated as campus");
            Expect(config.SelectProfile("CCUT-5G",new string[] { "CCUT-STU5G" },0)=="CCUT-5G","Keep connected CCUT-5G instead of switching to old campus name");
            Expect(config.SelectProfile("CCUT-STU5G",new string[] { "CCUT-5G" },0)=="CCUT-STU5G","Keep connected old campus name instead of switching to new name");
            Expect(config.SelectProfile("",new string[] { "CCUT-STU5G" },0)=="CCUT-STU5G","Use whichever approved campus is visible");
            Expect(config.SelectProfile("",new string[0],0)=="CCUT-5G" && config.SelectProfile("",new string[0],1)=="CCUT-STU5G" && config.SelectProfile("",new string[0],2)=="CCUT-5G","Restricted scan retries alternate saved campus profiles");
            Expect(config.IsCampusAddress("10.73.22.254","10.73.127.254"),"New campus subnet is recognized");
            Expect(config.IsCampusAddress("10.243.26.195","10.243.255.254"),"Existing campus subnet remains recognized");
            Expect(!config.IsCampusAddress("192.168.137.1","10.73.127.254") && !config.IsCampusAddress("10.73.22.254","192.168.1.1"),"Phone or mismatched gateway cannot be used for campus authentication");
            Configuration legacy=new Configuration { Profile="CCUT-STU5G" };
            Expect(legacy.IsCampusProfile("CCUT-STU5G"),"Legacy single-profile configuration remains readable");
            config.Profiles=new string[] { "CCUT-5G", "CCUT-STU5G", "CCUT-FUTURE" };
            Expect(config.IsCampusProfile("CCUT-FUTURE"),"Future campus names can be added through configuration");
            Console.WriteLine(tests+" state-transition checks passed; no real network changes made."); return 0;
        } catch(Exception ex) { Console.WriteLine(ex.Message); return 1; }
    }
}
