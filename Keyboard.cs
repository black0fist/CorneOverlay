using System.IO;
using System.Text.RegularExpressions;
using System.Text.Json;
using SharpCompress.Compressors.Xz;

namespace CorneOverlay;

record KeyboardFrame(bool[,] Pressed,uint? Layers,string Status,bool Physical);

sealed class Keyboard : IDisposable
{
    readonly CancellationTokenSource stop=new();
    readonly object sessionLock=new();
    CancellationTokenSource? session;
    TaskCompletionSource released=new(TaskCreationOptions.RunContinuationsAsynchronously);
    volatile bool paused;
    public bool Paused=>paused;
    public async Task SetPaused(bool value) {
        Task release;
        lock(sessionLock) {
            paused=value;
            if(!value)return;
            session?.Cancel();
            release=session==null?Task.CompletedTask:released.Task;
        }
        await release;
        var layout=Layout;
        if(layout!=null)Frame?.Invoke(new(new bool[layout.Rows,layout.Cols],null,"Keyboard released for Vial · resume from tray after saving your .vil file",false));
    }
    public event Action<KeyboardFrame>? Frame;
    public event Action<Geometry,ulong>? Definition;
    public Layout? Layout;
    public void Start()=>_ = Task.Run(Run);
    public void Dispose()=>stop.Cancel();
    async Task Run() {
        while(!stop.IsCancellationRequested) {
            if(paused){try{await Task.Delay(200,stop.Token);}catch(OperationCanceledException){}continue;}
            CancellationTokenSource connection;
            lock(sessionLock) {
                if(paused)continue;
                session=connection=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                released=new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            Hid? device=null;
            try {
                var layout=Layout;
                if(layout==null) { await Task.Delay(500,connection.Token); continue; }
                foreach(var candidate in Hid.Enumerate()) {
                    bool keep=false;
                    try {
                        var identity=await candidate.Query([0xFE,0],connection.Token);
                        keep=BitConverter.ToUInt64(identity,4)==layout.Uid;
                        if(keep) { device=candidate; break; }
                    } catch { }
                    finally { if(!keep) candidate.Dispose(); }
                }
                if(device==null) {
                    Frame?.Invoke(new(new bool[layout.Rows,layout.Cols],null,"Corne not detected · output-key highlighting only · layer selected manually",false));
                    await Task.Delay(3000,connection.Token); continue;
                }
                if(Geometry.Cached(layout.Uid)==null) {
                    try {
                        var sizeBytes=await device.Query([0xFE,1],connection.Token);
                        int size=BitConverter.ToInt32(sizeBytes,0);
                        if(size<=0 || size>1048576) throw new IOException("Invalid definition size");
                        using var compressed=new MemoryStream();
                        for(int offset=0;offset<size;offset+=32) {
                            int page=offset/32;
                            var bytes=await device.Query([0xFE,2,(byte)page,(byte)(page>>8)],connection.Token);
                            compressed.Write(bytes,0,Math.Min(32,size-offset));
                        }
                        compressed.Position=0;
                        using var decoder=new XZStream(compressed);
                        using var expanded=new MemoryStream(); decoder.CopyTo(expanded);
                        using var definition=JsonDocument.Parse(expanded.ToArray());
                        var geometry=new Geometry(definition.RootElement);
                        File.WriteAllText(Geometry.CachePath(layout.Uid),definition.RootElement.GetRawText());
                        Definition?.Invoke(geometry,layout.Uid);
                    } catch(OperationCanceledException) {throw;} catch { /* Grid fallback remains usable. */ }
                }
                var unlock=await device.Query([0xFE,0x05],connection.Token);
                if(unlock[0]!=1) {
                    Frame?.Invoke(new(new bool[layout.Rows,layout.Cols],null,"Corne connected · unlock in Vial for physical-key highlighting · manual layer",false));
                    device.Dispose(); device=null;
                    await Task.Delay(2500,connection.Token); continue;
                }
                // Optional read-only bridge. Unsupported firmware returns 0xFF.
                var bridge=await device.Query([0xC7,0x4F,0x56,0x4C],connection.Token);
                bool exact=bridge[0]==0xC7 && bridge[1]==0x4F && bridge[2]==0x56 && bridge[3]==0x4C && bridge[4]==1;
                int ticks=0;
                while(!connection.IsCancellationRequested && ReferenceEquals(layout,Layout)) {
                    if(++ticks%100==0) {
                        unlock=await device.Query([0xFE,0x05],connection.Token);
                        if(unlock[0]!=1) break;
                    }
                    uint? layers=null;
                    if(exact) {
                        bridge=await device.Query([0xC7,0x4F,0x56,0x4C],connection.Token);
                        if(bridge[0]!=0xC7 || bridge[4]!=1) throw new IOException("Layer bridge disconnected");
                        layers=BitConverter.ToUInt32(bridge,5)|BitConverter.ToUInt32(bridge,9);
                    }
                    var packet=await device.Query([0x02,0x03],connection.Token);
                    if(packet[0]!=2 || packet[1]!=3) throw new IOException("Matrix query unsupported");
                    int bytes=(layout.Cols+7)/8;
                    if(layout.Rows*bytes>28) throw new IOException("Keyboard matrix is larger than VIA supports");
                    var pressed=new bool[layout.Rows,layout.Cols];
                    for(int r=0;r<layout.Rows;r++) {
                        uint bits=0;
                        for(int b=0;b<bytes;b++) bits=(bits<<8)|packet[2+r*bytes+b];
                        for(int c=0;c<layout.Cols;c++) pressed[r,c]=(bits&(1u<<c))!=0;
                    }
                    Frame?.Invoke(new(pressed,layers,exact?"Live keyboard · verified layer":"Live physical keys · layer inferred from switches (sync to current layer first)",true));
                    await Task.Delay(16,connection.Token);
                }
            } catch(OperationCanceledException) { }
            catch(Exception ex) {
                var layout=Layout;
                if(layout!=null) Frame?.Invoke(new(new bool[layout.Rows,layout.Cols],null,"Connection interrupted · "+ex.Message,false));
                try { await Task.Delay(2000,connection.Token); } catch { }
            } finally {
                device?.Dispose();
                lock(sessionLock){session=null;connection.Dispose();released.TrySetResult();}
            }
        }
    }
    public static async Task<string> Probe() {
        var rows=new List<object>();
        foreach(var device in Hid.Enumerate()) {
            using(device) {
                try {
                    var id=await device.Query([0xFE,0],CancellationToken.None);
                    var locked=await device.Query([0xFE,5],CancellationToken.None);
                    rows.Add(new { device.Vid,device.Pid,Uid=BitConverter.ToUInt64(id,4).ToString(),Protocol=BitConverter.ToUInt32(id,0),Unlocked=locked[0]==1 });
                } catch(Exception e) { rows.Add(new {device.Vid,device.Pid,Error=e.Message}); }
            }
        }
        return System.Text.Json.JsonSerializer.Serialize(rows,new System.Text.Json.JsonSerializerOptions{WriteIndented=true});
    }
    public static async Task ExportDefinition(string layoutPath) {
        var layout=new Layout(layoutPath);
        foreach(var device in Hid.Enumerate()) {
            using(device) {
                var id=await device.Query([0xFE,0],CancellationToken.None);
                if(BitConverter.ToUInt64(id,4)!=layout.Uid) continue;
                var sizeBytes=await device.Query([0xFE,1],CancellationToken.None);
                int size=BitConverter.ToInt32(sizeBytes,0);
                if(size<=0 || size>1048576) throw new IOException("Invalid definition size");
                using var output=File.Create(System.IO.Path.Combine(AppContext.BaseDirectory,"keyboard-definition.xz"));
                for(int offset=0;offset<size;offset+=32) {
                    int page=offset/32;
                    var data=await device.Query([0xFE,2,(byte)page,(byte)(page>>8)],CancellationToken.None);
                    output.Write(data,0,Math.Min(32,size-offset));
                }
                return;
            }
        }
        throw new IOException("Matching keyboard not found");
    }
}

// Physical matrix edges support ordinary layer switches without intercepting key input.
// Inferred state is deliberately labelled as such; a firmware bridge is the authoritative path.
sealed class LayerTracker
{
    public uint Mask=1;
    readonly Dictionary<(int,int),string> held=new();
    readonly Dictionary<(int,int),long> started=new();
    readonly Dictionary<(int,int),string> danceApplied=new();
    public void Reset(uint mask,bool preserveHeld=false) { Mask=mask|1;if(preserveHeld)return;held.Clear();started.Clear();danceApplied.Clear(); }
    static string HoldAction(string[] dance)=>dance[1] is "KC_NO" or "0"?dance[0]:dance[1];
    public void Update(Layout layout,bool[,] pressed,long? now=null) {
        long time=now??Environment.TickCount64;
        // Vial resolves an interrupted, unfinished single dance as a tap.
        bool newPress=false;
        for(int r=0;r<layout.Rows;r++)for(int c=0;c<layout.Cols;c++)if(pressed[r,c] && !held.ContainsKey((r,c)))newPress=true;
        if(newPress)foreach(var (pos,code) in held.ToArray()) {
            var td=Regex.Match(code,@"^TD\((\d+)\)$");
            if(!td.Success || danceApplied.ContainsKey(pos))continue;
            var d=layout.Dance(int.Parse(td.Groups[1].Value));
            if(d.Length<5 || !int.TryParse(d[4],out int term))continue;
            string action=time-started[pos]>=term && pressed[pos.Item1,pos.Item2]?HoldAction(d):d[0];
            Apply(action,true);danceApplied[pos]=action;
        }
        for(int r=0;r<layout.Rows;r++) for(int c=0;c<layout.Cols;c++) {
            var pos=(r,c);
            if(pressed[r,c] && !held.ContainsKey(pos)) {
                string k=layout.Resolve(Mask,r,c);
                held[pos]=k; started[pos]=time;
                Apply(k,true);
            }
            if(pressed[r,c] && held.TryGetValue(pos,out var holding) && !danceApplied.ContainsKey(pos)) {
                var td=Regex.Match(holding,@"^TD\((\d+)\)$");
                if(td.Success) {
                    var d=layout.Dance(int.Parse(td.Groups[1].Value));
                    if(d.Length>=5 && int.TryParse(d[4],out int term) && time-started[pos]>=term) {
                        string action=HoldAction(d);Apply(action,true);danceApplied[pos]=action;
                    }
                }
            }
            if(!pressed[r,c] && held.TryGetValue(pos,out var release)) {
                var td=Regex.Match(release,@"^TD\((\d+)\)$");
                if(td.Success) {
                    var d=layout.Dance(int.Parse(td.Groups[1].Value));
                    if(d.Length>=5 && int.TryParse(d[4],out int term)) {
                        bool applied=danceApplied.TryGetValue(pos,out var action);
                        // A release may be the first sample beyond the hold threshold.
                        action??=time-started[pos]>=term?HoldAction(d):d[0];
                        if(!applied)Apply(action,true);
                        Apply(action,false);
                    }
                }
                else Apply(release,false);
                held.Remove(pos); started.Remove(pos); danceApplied.Remove(pos);
            }
        }
        Mask|=1;
    }
    void Apply(string k,bool down) {
        var m=Regex.Match(k,@"^(MO|TG|TO|DF|TT|OSL)\((\d+)\)$");
        if(!m.Success) return;
        int l=int.Parse(m.Groups[2].Value);
        if(l>31) return;
        uint bit=1u<<l;
        switch(m.Groups[1].Value) {
            case "MO": if(down) Mask|=bit; else Mask&=~bit; break;
            case "TG": if(down) Mask^=bit; break;
            case "TO": case "DF": if(down) Mask=bit|1; break;
        }
    }
}
