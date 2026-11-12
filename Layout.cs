using System.Text.Json;
using System.Text.RegularExpressions;
using System.IO;

namespace CorneOverlay;

sealed class Layout
{
    public readonly JsonElement Root;
    public readonly string[][][] Keys;
    public int Layers=>Keys.Length;
    public int Rows=>Keys[0].Length;
    public int Cols=>Keys[0].Max(r=>r.Length);
    public ulong Uid=>Root.GetProperty("uid").GetUInt64();
    public Layout(string path) {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        using var document=JsonDocument.Parse(file);
        Root=document.RootElement.Clone();
        Keys=Root.GetProperty("layout").EnumerateArray().Select(l=>l.EnumerateArray().Select(r=>r.EnumerateArray().Select(c=>c.ToString()).ToArray()).ToArray()).ToArray();
        if(Keys.Length==0 || Rows==0 || Cols==0 || Keys.Length>32 || Rows>32 || Cols>32) throw new InvalidDataException("Invalid matrix dimensions");
        if(Keys.Any(l=>l.Length!=Rows || l.Any(r=>r.Length!=Cols))) throw new InvalidDataException("Layer matrix dimensions differ");
    }
    public string Resolve(uint mask,int row,int col) {
        for(int l=Layers-1;l>=0;l--) {
            if((mask&(1u<<l))==0) continue;
            var k=Keys[l][row][col];
            if(k!="KC_TRNS" && k!="KC_TRANSPARENT") return k;
        }
        return Keys[0][row][col];
    }
    public string[] Dance(int id) {
        if(!Root.TryGetProperty("tap_dance",out var all) || id<0 || id>=all.GetArrayLength()) return [];
        return all[id].EnumerateArray().Select(x=>x.ToString()).ToArray();
    }
    public string Macro(int id) {
        if(!Root.TryGetProperty("macro",out var all) || id<0 || id>=all.GetArrayLength()) return "";
        return string.Join(" ",all[id].EnumerateArray().Where(x=>x.GetArrayLength()>1 && x[0].GetString()=="text").Select(x=>x[1].GetString()));
    }
    public string Label(string code) {
        if(code=="-1") return "";
        if(code=="KC_TRNS" || code=="KC_TRANSPARENT") return "▽";
        var macro=Regex.Match(code,@"^(?:M|MACRO\()(\d+)\)?$");
        if(macro.Success) { int id=int.Parse(macro.Groups[1].Value); string text=Macro(id); return text.Length>0?$"M{id} · {text}":$"M{id}"; }
        var td=Regex.Match(code,@"^TD\((\d+)\)$");
        if(td.Success) { var d=Dance(int.Parse(td.Groups[1].Value)); return d.Length>=2?$"{Short(d[0])}\n{Short(d[1])}":code; }
        return Short(code);
    }
    public static string Short(string k) {
        var symbols=new Dictionary<string,string> {
            ["KC_ESCAPE"]="Esc",["KC_ESC"]="Esc",["KC_BSPACE"]="Bksp",["KC_BSPC"]="Bksp",["KC_ENTER"]="Enter",["KC_ENT"]="Enter",["KC_SPACE"]="Space",["KC_SPC"]="Space",
            ["KC_LSHIFT"]="Shift",["KC_RSHIFT"]="RShift",["KC_LCTRL"]="Ctrl",["KC_RCTRL"]="RCtrl",["KC_LALT"]="Alt",["KC_RALT"]="RAlt",["KC_LGUI"]="Win",["KC_RGUI"]="RWin",
            ["KC_UP"]="↑",["KC_DOWN"]="↓",["KC_LEFT"]="←",["KC_RIGHT"]="→",["KC_DOT"]=".",["KC_COMMA"]=",",["KC_MINUS"]="−",["KC_EQUAL"]="=",["KC_SLASH"]="/",["KC_BSLASH"]="\\",["KC_SCOLON"]=";",["KC_QUOTE"]="'",["KC_LBRACKET"]="[",["KC_RBRACKET"]="]",
            ["LSFT(KC_9)"]="(",["LSFT(KC_0)"]=")",["LSFT(KC_2)"]="@",["LSFT(KC_5)"]="%",["LSFT(KC_7)"]="&",["LSFT(KC_MINUS)"]="_",["KC_KP_MINUS"]="−",["KC_KP_PLUS"]="+",["KC_KP_SLASH"]="/",["KC_KP_ASTERISK"]="*",["KC_KP_EQUAL"]="=",["KC_KP_DOT"]=".",
            ["KC_TRNS"]="▽",["KC_NO"]="—",["KC_DELETE"]="Del",["KC_PSCREEN"]="PrtSc",["KC_CAPSLOCK"]="Caps",["KC_WH_U"]="Scroll ↑",["KC_WH_D"]="Scroll ↓",["KC_VOLU"]="Vol +",["KC_VOLD"]="Vol −"
        };
        if(symbols.TryGetValue(k,out var label)) return label;
        if(k.StartsWith("LCTL(") && k.EndsWith(')')) return "Ctrl+"+Short(k[5..^1]);
        if(k.StartsWith("LSFT(") && k.EndsWith(')')) return "Shift+"+Short(k[5..^1]);
        if(k.StartsWith("RGUI(") && k.EndsWith(')')) return "Win+"+Short(k[5..^1]);
        if(k.StartsWith("LALT(") && k.EndsWith(')')) return "Alt+"+Short(k[5..^1]);
        if(k.StartsWith("KC_KP_")) return "Num "+k[6..];
        if(k.StartsWith("KC_")) return k[3..];
        return k;
    }
    public static string? ShiftSymbol(string k)=>k switch {
        "KC_1"=>"!","KC_2"=>"@","KC_3"=>"#","KC_4"=>"$","KC_5"=>"%","KC_6"=>"^","KC_7"=>"&","KC_8"=>"*","KC_9"=>"(","KC_0"=>")",
        "KC_MINUS"=>"_","KC_EQUAL"=>"+","KC_LBRACKET"=>"{","KC_RBRACKET"=>"}","KC_BSLASH"=>"|","KC_SCOLON"=>":","KC_QUOTE"=>"\"","KC_COMMA"=>"<","KC_DOT"=>">","KC_SLASH"=>"?","KC_GRAVE"=>"~",_=>null
    };
}
