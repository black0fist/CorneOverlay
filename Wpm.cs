using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CorneOverlay;
sealed class Wpm
{
    public long Characters {get;private set;}
    public long ActiveMilliseconds {get;private set;}
    public bool Enabled=true;
    readonly string path;
    bool[,]? previous;
    readonly Queue<long> recent=new();
    readonly Dictionary<(int,int),(long time,string tap,int term)> dances=new();
    long? last;
    long burstStart;
    public Wpm(ulong uid,string? file=null) {
        path=file??Storage.File($"wpm-{uid}.json");
        if(File.Exists(path)) {
            using var doc=JsonDocument.Parse(File.ReadAllText(path));
            Characters=doc.RootElement.GetProperty("characters").GetInt64();
            ActiveMilliseconds=doc.RootElement.GetProperty("activeMilliseconds").GetInt64();
        }
    }
    public double Average=>ActiveMilliseconds>0?Characters*12000.0/ActiveMilliseconds:0;
    public double Current(long? now=null) {
        long time=now??Environment.TickCount64;
        while(recent.Count>0 && time-recent.Peek()>=10000)recent.Dequeue();
        if(last==null || time-last>=5000)return 0;
        return recent.Count*12000.0/Math.Clamp(time-burstStart+1000,1000,10000);
    }
    public void Disconnect(){previous=null;dances.Clear();recent.Clear();last=null;}
    static bool TextKey(string code) {
        var shifted=Regex.Match(code,@"^LSFT\((.+)\)$");if(shifted.Success)code=shifted.Groups[1].Value;
        return Regex.IsMatch(code,@"^KC_(?:[A-Z]|[0-9]|KP_[0-9]|SPACE|SPC|MINUS|EQUAL|DOT|COMMA|SLASH|BSLASH|SCOLON|QUOTE|LBRACKET|RBRACKET|GRAVE|KP_PLUS|KP_MINUS|KP_SLASH|KP_ASTERISK|KP_DOT|KP_EQUAL)$");
    }
    void Hit(long time) {
        if(last==null || time-last>=5000){recent.Clear();burstStart=time;ActiveMilliseconds+=1000;}
        else ActiveMilliseconds+=Math.Max(0,time-last.Value);
        Characters++;recent.Enqueue(time);last=time;
    }
    public void Observe(bool[,] keys,Layout layout,uint mask,bool shortcut=false,long? now=null) {
        long time=now??Environment.TickCount64;
        if(!Enabled){Disconnect();return;}
        if(previous!=null && previous.GetLength(0)==keys.GetLength(0) && previous.GetLength(1)==keys.GetLength(1)) {
            if(shortcut)dances.Clear();
            for(int r=0;r<keys.GetLength(0);r++)for(int c=0;c<keys.GetLength(1);c++) {
                if(keys[r,c] && !previous[r,c] && !shortcut) {
                    string code=layout.Resolve(mask,r,c);
                    if(TextKey(code))Hit(time);
                    else {
                        var td=Regex.Match(code,@"^TD\((\d+)\)$");
                        if(td.Success){var d=layout.Dance(int.Parse(td.Groups[1].Value));if(d.Length>=5 && int.TryParse(d[4],out int term))dances[(r,c)]=(time,d[0],term);}
                    }
                }
                if(!keys[r,c] && previous[r,c] && dances.Remove((r,c),out var dance) && !shortcut && time-dance.time<dance.term && TextKey(dance.tap))Hit(time);
            }
        }
        previous=(bool[,])keys.Clone();
    }
    public void Save() {
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(new{version=1,characters=Characters,activeMilliseconds=ActiveMilliseconds,averageWpm=Average},new JsonSerializerOptions{WriteIndented=true}));
        File.Move(path+".tmp",path,true);
    }
}
