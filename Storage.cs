using System.IO;
using System.Text.Json;
namespace CorneOverlay;
static class Storage
{
    public static string Root=AppContext.BaseDirectory;
    public static void Initialize(bool test) {
        if(test){Root=AppContext.BaseDirectory;return;}
        // AppData is virtualized for processes launched by the packaged Codex app.
        // A portable data directory gives Explorer and Codex the same actual files.
        Root=Path.Combine(AppContext.BaseDirectory,"Data");
        Directory.CreateDirectory(Root);
        var folders=new List<string>{AppContext.BaseDirectory,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CorneOverlay")};
        string packages=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"AppData","Local","Packages");
        if(Directory.Exists(packages))foreach(var package in Directory.EnumerateDirectories(packages,"OpenAI.Codex_*"))folders.Add(Path.Combine(package,"LocalCache","Local","CorneOverlay"));
        var files=folders.Distinct().Where(Directory.Exists).SelectMany(folder=>Directory.EnumerateFiles(folder,"*.json"))
            .Where(file=>Path.GetFileName(file)=="overlay-settings.json" || Path.GetFileName(file).StartsWith("usage-") || Path.GetFileName(file).StartsWith("wpm-"));
        foreach(var group in files.GroupBy(Path.GetFileName)) {
            string target=Path.Combine(Root,group.Key!);
            if(System.IO.File.Exists(target))continue;
            var valid=group.Select(file=>(file,score:MigrationScore(file))).Where(x=>x.score>=0)
                .OrderByDescending(x=>x.score).ThenByDescending(x=>System.IO.File.GetLastWriteTimeUtc(x.file)).ToArray();
            if(valid.Length==0)continue;
            System.IO.File.Copy(valid[0].file,target);
            System.IO.File.AppendAllText(Path.Combine(Root,"migration-log.txt"),$"{DateTime.UtcNow:O}: {valid[0].file} -> {target}{Environment.NewLine}");
        }
    }
    static double MigrationScore(string file) {
        try {
            using var doc=JsonDocument.Parse(System.IO.File.ReadAllText(file));var data=doc.RootElement;
            if(Path.GetFileName(file)=="overlay-settings.json") {
                if(!data.TryGetProperty("file",out var layout) || layout.ValueKind!=JsonValueKind.String)return -1;
                double score=0;
                if(data.TryGetProperty("areaStates",out var areas))score+=areas.EnumerateObject().Count()*100;
                if(data.TryGetProperty("hudState",out var hud) && hud.TryGetProperty("Items",out var items))score+=items.GetArrayLength()*10;
                return score;
            }
            if(data.TryGetProperty("counts",out var counts))return counts.EnumerateObject().Sum(p=>(double)p.Value.GetInt64());
            if(data.TryGetProperty("characters",out var chars))return chars.GetInt64();
        }catch{ }
        return -1;
    }
    public static JsonDocument ReadSettings(string path) {
        try{return JsonDocument.Parse(System.IO.File.ReadAllText(path));}
        catch(JsonException) {
            if(!System.IO.File.Exists(path+".bak"))throw;
            var backup=JsonDocument.Parse(System.IO.File.ReadAllText(path+".bak"));
            System.IO.File.Copy(path,path+".corrupt-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"),true);
            System.IO.File.Copy(path+".bak",path,true);return backup;
        }
    }
    public static void SaveSettings(string path,string json) {
        using var valid=JsonDocument.Parse(json);
        if(System.IO.File.Exists(path)) {
            string old=System.IO.File.ReadAllText(path);if(old==json)return;
            try{using var existing=JsonDocument.Parse(old);System.IO.File.Copy(path,path+".bak",true);}catch(JsonException){ }
        }
        System.IO.File.WriteAllText(path+".tmp",json);System.IO.File.Move(path+".tmp",path,true);
    }
    public static string File(string name)=>Path.Combine(Root,name);
}
