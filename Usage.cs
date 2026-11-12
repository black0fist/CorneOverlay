using System.IO;
using System.Text;
using System.Text.Json;

namespace CorneOverlay;

// Aggregate physical positions only: never store a keystroke stream or typed text.
sealed class Usage
{
    public Dictionary<string,long> Counts {get;private set;}=[];
    public Dictionary<string,long> Corrections {get;private set;}=[];
    public Dictionary<string,long> Eligible {get;private set;}=[];
    public bool Enabled=true;
    public readonly string Path;
    public readonly ulong Uid;
    bool[,]? previous;
    bool dirty;
    string? candidate;
    long candidateTime;
    public Usage(ulong uid,string? path=null) {
        Uid=uid;Path=path??Storage.File($"usage-{uid}.json");
        if(File.Exists(Path)) {
            using var document=JsonDocument.Parse(File.ReadAllText(Path));
            if(document.RootElement.GetProperty("uid").GetString()!=uid.ToString())throw new InvalidDataException("Usage UID mismatch");
            Counts=JsonSerializer.Deserialize<Dictionary<string,long>>(document.RootElement.GetProperty("counts").GetRawText())??[];
            if(document.RootElement.TryGetProperty("corrections",out var corrections))Corrections=JsonSerializer.Deserialize<Dictionary<string,long>>(corrections.GetRawText())??[];
            if(document.RootElement.TryGetProperty("eligible",out var eligible))Eligible=JsonSerializer.Deserialize<Dictionary<string,long>>(eligible.GetRawText())??[];
        }
    }
    public void Disconnect(){previous=null;candidate=null;}
    public void Observe(bool[,] current,int layer,Layout layout,bool shortcut=false,long? now=null,uint? activeMask=null) {
        long time=now??Environment.TickCount64;
        if(time-candidateTime>1000)candidate=null;
        var presses=new List<(int row,int col)>();
        if(!Enabled || shortcut)candidate=null;
        if(previous!=null && Enabled && previous.GetLength(0)==current.GetLength(0) && previous.GetLength(1)==current.GetLength(1))
            for(int r=0;r<current.GetLength(0);r++)for(int c=0;c<current.GetLength(1);c++)
                if(current[r,c] && !previous[r,c] && layout.Keys[0][r][c]!="-1") {
                    string key=$"{layer}:{r}:{c}";Counts[key]=Counts.GetValueOrDefault(key)+1;dirty=true;
                    presses.Add((r,c));
                }
        // Do not infer an ordering for keys arriving in the same matrix sample.
        if(presses.Count>1)candidate=null;
        if(presses.Count==1) {
            var pos=presses[0];string id=$"{layer}:{pos.row}:{pos.col}";
            string code=layout.Resolve(activeMask??(1u|(1u<<layer)),pos.row,pos.col);
            bool text=System.Text.RegularExpressions.Regex.IsMatch(code,@"^KC_(?:[A-Z]|[0-9]|KP_[0-9]|SPACE|SPC|MINUS|EQUAL|DOT|COMMA|SLASH|BSLASH|SCOLON|QUOTE|LBRACKET|RBRACKET|GRAVE|KP_PLUS|KP_MINUS|KP_SLASH|KP_ASTERISK|KP_DOT|KP_EQUAL)$");
            if(text && !shortcut) {Eligible[id]=Eligible.GetValueOrDefault(id)+1;candidate=id;candidateTime=time;dirty=true;}
            else if(code is "KC_BSPACE" or "KC_BSPC") {
                if(candidate!=null && time-candidateTime is >=0 and <=1000) {Corrections[candidate]=Corrections.GetValueOrDefault(candidate)+1;dirty=true;}
                candidate=null;
            } else if(code is not ("KC_LSHIFT" or "KC_RSHIFT" or "KC_LSFT" or "KC_RSFT"))candidate=null;
        }
        previous=(bool[,])current.Clone();
    }
    public long Count(int row,int col,int? layer=null) {
        if(layer.HasValue)return Counts.GetValueOrDefault($"{layer}:{row}:{col}");
        string suffix=$":{row}:{col}";return Counts.Where(p=>p.Key.EndsWith(suffix)).Sum(p=>p.Value);
    }
    public long Total=>Counts.Values.Sum();
    long Sum(Dictionary<string,long> source,int row,int col,int? layer)=>layer.HasValue?source.GetValueOrDefault($"{layer}:{row}:{col}"):source.Where(p=>p.Key.EndsWith($":{row}:{col}")).Sum(p=>p.Value);
    public long Corrected(int row,int col,int? layer=null)=>Sum(Corrections,row,col,layer);
    public long Evaluated(int row,int col,int? layer=null)=>Sum(Eligible,row,col,layer);
    // One pass per dictionary: per-position totals for "counts", "corrections" or "eligible", optionally for one layer.
    public Dictionary<(int row,int col),long> Totals(string kind,int? layer) {
        var source=kind switch{"corrections"=>Corrections,"eligible"=>Eligible,_=>Counts};
        var totals=new Dictionary<(int row,int col),long>();
        foreach(var entry in source) {
            var parts=entry.Key.Split(':');
            if(parts.Length!=3 || !int.TryParse(parts[0],out int l) || !int.TryParse(parts[1],out int r) || !int.TryParse(parts[2],out int c))continue;
            if(layer.HasValue && l!=layer.Value)continue;
            totals[(r,c)]=totals.GetValueOrDefault((r,c))+entry.Value;
        }
        return totals;
    }
    public void Save() {
        if(!dirty)return;
        File.WriteAllText(Path+".tmp",JsonSerializer.Serialize(new{version=2,uid=Uid.ToString(),counts=Counts,corrections=Corrections,eligible=Eligible},new JsonSerializerOptions{WriteIndented=true}));
        File.Move(Path+".tmp",Path,true);dirty=false;
    }
    public void Export(string path,Layout layout) {
        var result=new StringBuilder("scope,layer,matrix_row,matrix_column,current_assignment,presses,possible_corrections,evaluated_text_presses,correction_percent\r\n");
        string Metrics(int r,int c,int? layer=null) {
            long corrected=Corrected(r,c,layer),evaluated=Evaluated(r,c,layer);
            return $"{Count(r,c,layer)},{corrected},{evaluated},"+(evaluated>0?(100.0*corrected/evaluated).ToString("F2",System.Globalization.CultureInfo.InvariantCulture):"");
        }
        string Quote(string s)=>"\""+s.Replace("\"","\"\"")+"\"";
        for(int r=0;r<layout.Rows;r++)for(int c=0;c<layout.Cols;c++)if(layout.Keys[0][r][c]!="-1")
            result.AppendLine($"all_layers,,{r},{c},,{Metrics(r,c)}");
        foreach(var entry in Counts.OrderByDescending(p=>p.Value)) {
            var parts=entry.Key.Split(':').Select(int.Parse).ToArray();
            int layer=parts[0],r=parts[1],c=parts[2];
            if(layer>=layout.Layers || r>=layout.Rows || c>=layout.Cols)continue;
            result.AppendLine($"layer,{layer},{r},{c},{Quote(layout.Resolve(1u|(1u<<layer),r,c))},{Metrics(r,c,layer)}");
        }
        File.WriteAllText(path,result.ToString(),new UTF8Encoding(true));
    }
}
