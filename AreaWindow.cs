using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace CorneOverlay;
sealed class AreaState
{
    public double X {get;set;}
    public double Y {get;set;}
    public double Width {get;set;}
    public double Height {get;set;}
    public bool Placed {get;set;}
    public bool Visible {get;set;}=true;
}
sealed class AreaWindow : Window
{
    readonly AreaState state;
    readonly Border handle;
    readonly Thumb grip;
    readonly FrameworkElement content;
    IntPtr hwnd;
    bool managedClose;
    double lastLeft,lastTop;
    public event Action<AreaWindow,double,double>? Moved;
    public AreaWindow(string name,Canvas area,AreaState saved,Action changed) {
        state=saved;content=area;
        Title="Corne · "+name;WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
        ShowInTaskbar=false;ShowActivated=false;Topmost=true;ResizeMode=ResizeMode.NoResize;MinWidth=40;MinHeight=30;
        Left=state.X;Top=state.Y;Width=Math.Max(40,state.Width);Height=Math.Max(30,state.Height);
        lastLeft=Left;lastTop=Top;
        var root=new Grid();
        root.Children.Add(new Viewbox{Child=area,Stretch=Stretch.Uniform});
        handle=new Border{Background=new SolidColorBrush(Color.FromArgb(235,24,37,54)),CornerRadius=new CornerRadius(5),Padding=new Thickness(5,2,5,2),VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,Cursor=Cursors.SizeAll,Child=new TextBlock{Text="⋮⋮ "+name,Foreground=Brushes.White,FontSize=10}};
        handle.MouseLeftButtonDown+=(s,e)=>{DragMove();e.Handled=true;};root.Children.Add(handle);
        grip=new Thumb{Width=18,Height=18,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Cursor=Cursors.SizeNWSE};
        var glyph=new FrameworkElementFactory(typeof(TextBlock));glyph.SetValue(TextBlock.TextProperty,"◢");glyph.SetValue(TextBlock.ForegroundProperty,Brushes.LightSteelBlue);
        grip.Template=new ControlTemplate(typeof(Thumb)){VisualTree=glyph};
        grip.DragDelta+=(s,e)=>{Width=Math.Max(MinWidth,ActualWidth+e.HorizontalChange);Height=Math.Max(MinHeight,ActualHeight+e.VerticalChange);};root.Children.Add(grip);
        Content=root;
        SourceInitialized+=(s,e)=>hwnd=new WindowInteropHelper(this).Handle;
        LocationChanged+=(s,e)=>{
            double dx=Left-lastLeft,dy=Top-lastTop;lastLeft=Left;lastTop=Top;
            Remember(changed);if(IsLoaded && (dx!=0 || dy!=0))Moved?.Invoke(this,dx,dy);
        };SizeChanged+=(s,e)=>Remember(changed);
        Closing+=(s,e)=>{
            if(!managedClose){e.Cancel=true;Dispatcher.BeginInvoke(()=>Application.Current.MainWindow.Close());}
        };
    }
    public void CloseArea(){managedClose=true;Close();}
    void Remember(Action changed) {
        if(!IsLoaded)return;
        state.X=Left;state.Y=Top;state.Width=Width;state.Height=Height;state.Placed=true;changed();
    }
    public void Lock(bool locked) {
        handle.Visibility=grip.Visibility=locked?Visibility.Hidden:Visibility.Visible;
        if(hwnd!=IntPtr.Zero)Native.ClickThrough(hwnd,locked);
    }
    public void SetOpacity(double opacity)=>content.Opacity=opacity;
}
