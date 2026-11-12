using System.Text.Json;
using System.IO;
using System.Windows;

namespace CorneOverlay;
record PhysicalKey(int Row,int Col,int Encoder,int Direction,double X,double Y,double Width,double Height,double Angle,double RotationX,double RotationY);
sealed class Geometry
{
    public List<PhysicalKey> Keys {get;}=[];
    public Geometry(JsonElement definition) {
        var rows=definition.GetProperty("layouts").GetProperty("keymap");
        double x=0,y=0,w=1,h=1,r=0,rx=0,ry=0;
        foreach(var row in rows.EnumerateArray()) {
            if(row.ValueKind!=JsonValueKind.Array) continue;
            foreach(var item in row.EnumerateArray()) {
                if(item.ValueKind==JsonValueKind.Object) {
                    double Value(string name,double fallback)=>item.TryGetProperty(name,out var p)?p.GetDouble():fallback;
                    r=Value("r",r);
                    if(item.TryGetProperty("rx",out _)) {rx=Value("rx",rx); x=rx; y=ry;}
                    if(item.TryGetProperty("ry",out _)) {ry=Value("ry",ry); x=rx; y=ry;}
                    x+=Value("x",0); y+=Value("y",0); w=Value("w",w);h=Value("h",h);
                } else if(item.ValueKind==JsonValueKind.String) {
                    var lines=item.GetString()!.Split('\n');
                    var address=lines[0].Split(',');
                    if(address.Length==2 && int.TryParse(address[0],out int a) && int.TryParse(address[1],out int b)) {
                        bool encoder=lines.Length>9 && lines[9]=="e";
                        Keys.Add(new(encoder?-1:a,encoder?-1:b,encoder?a:-1,encoder?b:-1,x,y,w,h,r,rx,ry));
                    }
                    x+=w; w=h=1;
                }
            }
            y++; x=rx;
        }
        if(Keys.Count==0) throw new InvalidDataException("Definition has no physical keys");
    }
    public static Point Rotate(PhysicalKey key,double x,double y) {
        double a=key.Angle*Math.PI/180,dx=x-key.RotationX,dy=y-key.RotationY;
        return new(key.RotationX+dx*Math.Cos(a)-dy*Math.Sin(a),key.RotationY+dx*Math.Sin(a)+dy*Math.Cos(a));
    }
    public Rect Bounds() {
        var points=Keys.SelectMany(k=>new[]{Rotate(k,k.X,k.Y),Rotate(k,k.X+k.Width,k.Y),Rotate(k,k.X,k.Y+k.Height),Rotate(k,k.X+k.Width,k.Y+k.Height)}).ToArray();
        double left=points.Min(p=>p.X),top=points.Min(p=>p.Y);
        return new Rect(left,top,points.Max(p=>p.X)-left,points.Max(p=>p.Y)-top);
    }
    public static string CachePath(ulong uid)=>Path.Combine(AppContext.BaseDirectory,$"definition-{uid}.json");
    public static Geometry? Cached(ulong uid) {
        try {using var doc=JsonDocument.Parse(File.ReadAllText(CachePath(uid))); return new Geometry(doc.RootElement);} catch{return null;}
    }
}
