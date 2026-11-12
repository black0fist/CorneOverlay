using System.IO;
using System.Text.Json;

namespace CorneOverlay;
static class SelfTest
{
    public static void Run() {
        int checks=0;
        void Check(bool condition,string message) {checks++; if(!condition) throw new Exception(message);}
        var layout=new Layout(Path.Combine(AppContext.BaseDirectory,"current 4x7.vil"));
        Check(layout.Layers==6 && layout.Rows==10 && layout.Cols==7,"Input shape");
        Check(layout.Uid==5010774632021243529UL,"UID precision");
        Check(layout.Resolve(17,6,1)=="KC_Y","Transparent right half inherits base");
        Check(layout.Resolve(49,1,2)=="LSFT(KC_9)","Symbol layer resolution");
        Check(layout.Label("M13")=="M13 · FP","Macro text label");
        Check(layout.Label("TD(14)").Contains("−"),"Tap dance label");
        var geometry=Geometry.Cached(layout.Uid);
        if(geometry!=null) {
            Check(geometry.Keys.Count==64,"Physical definition has 60 keys and four encoder directions");
            var physical=geometry.Keys.Where(k=>k.Encoder<0).ToArray();
            Check(physical.Length==layout.Keys[0].Sum(row=>row.Count(k=>k!="-1")),"Physical keys cover complete matrix");
            Check(physical.Select(k=>(k.Row,k.Col)).Distinct().Count()==physical.Length,"Unique physical matrix addresses");
            Check(Math.Abs(physical.Single(k=>k.Row==0 && k.Col==3).Y-0.2)<0.00001,"Column stagger");
            var thumb=physical.Single(k=>k.Row==4 && k.Col==5);
            Check(thumb.Angle==30 && thumb.Height==1.5,"Angled extended thumb key");
            Check(physical.Single(k=>k.Row==9 && k.Col==1).Angle==-30,"Mirrored thumb angle");
            Check(geometry.Keys.Count(k=>k.Encoder==0)==2 && geometry.Keys.Count(k=>k.Encoder==1)==2,"Encoder placement");
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"geometry-positions.json"),JsonSerializer.Serialize(geometry.Keys));
        }
        Check(Native.Vk("KC_KP_6")==102,"Numpad virtual key");
        var tracker=new LayerTracker();
        var matrix=new bool[10,7]; matrix[4,3]=true; tracker.Update(layout,matrix);
        Check(tracker.Mask==17,"TG(4) turns on");
        tracker.Update(layout,matrix); Check(tracker.Mask==17,"Held toggle does not repeat");
        matrix[4,3]=false; tracker.Update(layout,matrix); matrix[4,4]=true; tracker.Update(layout,matrix);
        Check(tracker.Mask==1,"TO(0) returns to base");
        string mock="""{"version":1,"uid":1,"layout":[[["KC_A","TG(1)"]],[["KC_TRNS","MO(2)"]],[["KC_C","KC_TRNS"]]]}""";
        string temp=Path.Combine(Path.GetTempPath(),"corne-overlay-test-"+Guid.NewGuid()+".vil");
        try {
            File.WriteAllText(temp,mock); var small=new Layout(temp);
            Check(small.Resolve(3,0,0)=="KC_A","Generic transparency");
            tracker.Reset(3); var p=new bool[1,2]; p[0,1]=true; tracker.Update(small,p);
            Check(tracker.Mask==7,"MO press"); p[0,1]=false; tracker.Update(small,p); Check(tracker.Mask==3,"MO release");
            const string dances="""{"uid":1,"layout":[[["TD(0)","KC_A"]],[["TD(0)","KC_A"]],[["TD(0)","KC_A"]],[["TD(0)","KC_A"]]],"tap_dance":[["KC_SPACE","TO(0)","KC_NO","KC_NO",200]]}""";
            File.WriteAllText(temp,dances);var danceLayout=new Layout(temp);
            tracker.Reset(9);p=new bool[1,2];p[0,0]=true;tracker.Update(danceLayout,p,1000);
            tracker.Update(danceLayout,p,1190);p[0,0]=false;tracker.Update(danceLayout,p,1210);
            Check(tracker.Mask==1,"Tap-dance hold crossing threshold on release leaves layer 3");
            tracker.Reset(9);p[0,0]=true;tracker.Update(danceLayout,p,2000);p[0,1]=true;tracker.Update(danceLayout,p,2050);
            tracker.Update(danceLayout,p,2300);p[0,0]=false;tracker.Update(danceLayout,p,2400);
            Check(tracker.Mask==9,"Interrupted single tap does not incorrectly become a hold");
            tracker.Reset(1);p=new bool[1,2];p[0,1]=true;tracker.Update(small,p);
            tracker.Reset(tracker.Mask,preserveHeld:true);tracker.Update(small,p);
            Check(tracker.Mask==3,"Reload/sync does not toggle an already-held key twice");
            File.WriteAllText(temp,"{broken"); bool invalid=false; try { _=new Layout(temp); } catch(JsonException){invalid=true;} Check(invalid,"Partial saves fail safely");
        } finally { File.Delete(temp); }
        string configPath=Path.Combine(Path.GetTempPath(),"corne-config-"+Guid.NewGuid()+".json");
        try {
            Storage.SaveSettings(configPath,"{\"file\":\"keyboard.vil\",\"opacity\":40,\"hudOnly\":true}");
            Storage.SaveSettings(configPath,"{\"file\":\"keyboard.vil\",\"opacity\":80,\"hudOnly\":false}");
            using(var loaded=Storage.ReadSettings(configPath))Check(loaded.RootElement.GetProperty("opacity").GetInt32()==80,"Settings round-trip");
            using(var backup=JsonDocument.Parse(File.ReadAllText(configPath+".bak")))Check(backup.RootElement.GetProperty("opacity").GetInt32()==40,"Previous settings retained as backup");
            File.WriteAllText(configPath,"{partial write");
            using(var recovered=Storage.ReadSettings(configPath))Check(recovered.RootElement.GetProperty("opacity").GetInt32()==40,"Corrupt settings recover from backup");
        }finally{foreach(var file in Directory.EnumerateFiles(Path.GetDirectoryName(configPath)!,Path.GetFileName(configPath)+"*"))File.Delete(file);}
        string wpmPath=Path.Combine(Path.GetTempPath(),"corne-wpm-"+Guid.NewGuid()+".json");
        try {
            var speed=new Wpm(layout.Uid,wpmPath);var keys=new bool[layout.Rows,layout.Cols];
            speed.Observe(keys,layout,1,now:0);
            keys[1,1]=true;speed.Observe(keys,layout,1,now:1000);speed.Observe(keys,layout,1,now:1500);
            Check(speed.Characters==1,"WPM counts rising edges only");
            keys[1,1]=false;speed.Observe(keys,layout,1,now:1800);keys[1,1]=true;speed.Observe(keys,layout,1,now:2000);
            Check(speed.Characters==2 && Math.Abs(speed.Average-12)<0.001,"WPM five characters per word and active timing");
            Check(speed.Current(8000)==0,"WPM decays to zero while idle");
            keys[1,1]=false;speed.Observe(keys,layout,1,now:19000);keys[1,1]=true;speed.Observe(keys,layout,1,now:20000);
            Check(speed.ActiveMilliseconds==3000,"WPM excludes idle gaps");
            keys[1,1]=false;speed.Observe(keys,layout,1,now:20500);keys[1,1]=true;speed.Observe(keys,layout,1,shortcut:true,now:21000);
            Check(speed.Characters==3,"WPM excludes shortcut chords");
            speed.Save();var restored=new Wpm(layout.Uid,wpmPath);Check(restored.Characters==3 && restored.Average==speed.Average,"WPM totals and average persist");
            speed.Disconnect();speed.Observe(keys,layout,1,now:22000);Check(speed.Characters==3,"WPM ignores keys held at reconnect");
            keys[1,1]=false;speed.Observe(keys,layout,1,now:22500);keys[4,5]=true;speed.Observe(keys,layout,1,now:23000);keys[4,5]=false;speed.Observe(keys,layout,1,now:23050);
            Check(speed.Characters==4,"WPM includes short tap-dance space taps");
        }finally{File.Delete(wpmPath);}
        string statsPath=Path.Combine(Path.GetTempPath(),"corne-usage-"+Guid.NewGuid()+".json");
        try {
            var usage=new Usage(layout.Uid,statsPath);
            var pressed=new bool[layout.Rows,layout.Cols];
            usage.Observe(pressed,0,layout);pressed[1,1]=true;usage.Observe(pressed,0,layout);usage.Observe(pressed,0,layout);
            Check(usage.Count(1,1)==1,"Held keys count once");
            pressed[1,1]=false;usage.Observe(pressed,0,layout);pressed[1,1]=true;usage.Observe(pressed,4,layout);
            Check(usage.Count(1,1)==2 && usage.Count(1,1,4)==1,"Layer totals");
            usage.Enabled=false;pressed[1,1]=false;usage.Observe(pressed,4,layout);pressed[1,1]=true;usage.Observe(pressed,4,layout);
            Check(usage.Total==2,"Paused counting");usage.Save();
            var reloaded=new Usage(layout.Uid,statsPath);Check(reloaded.Total==2,"Usage persistence");
            reloaded.Observe(pressed,0,layout);Check(reloaded.Total==2,"Startup held keys ignored");
            usage.Export(statsPath+".csv",layout);Check(File.ReadAllText(statsPath+".csv").Contains("KC_Q"),"Usage CSV assignments");
            usage.Enabled=true;usage.Disconnect();pressed=new bool[layout.Rows,layout.Cols];usage.Observe(pressed,0,layout,now:1000);
            pressed[1,1]=true;usage.Observe(pressed,0,layout,now:1100);pressed[1,1]=false;usage.Observe(pressed,0,layout,now:1200);
            pressed[2,0]=true;usage.Observe(pressed,0,layout,now:1500);
            Check(usage.Corrected(1,1,0)==1,"Fast Backspace flags candidate");
            pressed[2,0]=false;usage.Observe(pressed,0,layout,now:1600);pressed[2,0]=true;usage.Observe(pressed,0,layout,now:1700);
            Check(usage.Corrected(1,1,0)==1,"Repeated Backspace not double attributed");
            pressed[2,0]=false;pressed[1,1]=true;usage.Observe(pressed,0,layout,now:2000);pressed[1,1]=false;usage.Observe(pressed,0,layout,now:2100);pressed[2,0]=true;usage.Observe(pressed,0,layout,now:3500);
            Check(usage.Corrected(1,1,0)==1,"Slow Backspace ignored");
            usage.Save();var correctionReload=new Usage(layout.Uid,statsPath);
            Check(correctionReload.Corrected(1,1,0)==1 && correctionReload.Evaluated(1,1,0)>0,"Correction metrics survive restart");
            Check(Layout.ShiftSymbol("KC_1")=="!" && Layout.ShiftSymbol("KC_9")=="(" && Layout.ShiftSymbol("KC_KP_1")==null,"Shift legends preserve numpad labels");
        } finally {File.Delete(statsPath);File.Delete(statsPath+".csv");}
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"test-results.txt"),$"PASS: {checks} checks\nLayout, geometry, layer tracking, usage edges, paused counting, persistence and CSV export.\n");
    }
}
