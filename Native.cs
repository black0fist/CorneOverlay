using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace CorneOverlay;
sealed class KeyHook : IDisposable
{
    readonly HookProc callback;
    readonly IntPtr hook;
    public event Action<int,bool>? Key;
    public KeyHook() {
        callback=(code,msg,data)=>{
            if(code>=0) {
                int m=msg.ToInt32();
                if(m is 0x100 or 0x104 or 0x101 or 0x105) Key?.Invoke(Marshal.ReadInt32(data),m is 0x100 or 0x104);
            }
            return CallNextHookEx(IntPtr.Zero,code,msg,data);
        };
        hook=SetWindowsHookEx(13,callback,GetModuleHandle(null),0);
    }
    public void Dispose() { if(hook!=IntPtr.Zero) UnhookWindowsHookEx(hook); }
    delegate IntPtr HookProc(int n,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id,HookProc proc,IntPtr module,uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h,int n,IntPtr w,IntPtr l);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
}
static class Native
{
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] static extern IntPtr GetStyle(IntPtr h,int n);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")] static extern IntPtr SetStyle(IntPtr h,int n,IntPtr value);
    public static void ClickThrough(IntPtr h,bool enabled) {
        long style=GetStyle(h,-20).ToInt64();
        style|=0x80000|0x80|0x08000000;
        style=enabled?style|0x20:style&~0x20;
        SetStyle(h,-20,new IntPtr(style));
    }
    public static int Vk(string code) {
        if(code.StartsWith("KC_KP_") && code.Length==7 && char.IsDigit(code[6])) return 0x60+code[6]-'0';
        if(code.StartsWith("KC_") && code.Length==4 && char.IsLetterOrDigit(code[3])) return code[3];
        if(code.StartsWith("KC_F") && int.TryParse(code[4..],out int f) && f is >=1 and <=24) return 0x6F+f;
        return code switch {
            "KC_ESCAPE" or "KC_ESC"=>27,"KC_TAB"=>9,"KC_BSPACE" or "KC_BSPC"=>8,"KC_DELETE"=>46,
            "KC_ENTER" or "KC_KP_ENTER"=>13,"KC_SPACE"=>32,"KC_LEFT"=>37,"KC_UP"=>38,"KC_RIGHT"=>39,"KC_DOWN"=>40,
            "KC_LSHIFT"=>160,"KC_RSHIFT"=>161,"KC_LCTRL"=>162,"KC_RCTRL"=>163,"KC_LALT"=>164,"KC_RALT"=>165,"KC_LGUI"=>91,"KC_RGUI"=>92,
            "KC_MINUS"=>189,"KC_EQUAL"=>187,"KC_DOT"=>190,"KC_COMMA"=>188,"KC_SLASH"=>191,"KC_BSLASH"=>220,"KC_SCOLON"=>186,"KC_QUOTE"=>222,"KC_LBRACKET"=>219,"KC_RBRACKET"=>221,
            "KC_KP_PLUS"=>107,"KC_KP_MINUS"=>109,"KC_KP_SLASH"=>111,"KC_KP_ASTERISK"=>106,"KC_KP_DOT"=>110,
            _=>0
        };
    }
}
