using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CorneOverlay;
sealed class HudItemState
{
    public string Area {get;set;}="Layer badge";
    public double X {get;set;}=30;
    public double Y {get;set;}=60;
    public double Width {get;set;}=130;
    public double Height {get;set;}=38;
}
sealed class HudState
{
    public double X {get;set;}=100;
    public double Y {get;set;}=100;
    public double Width {get;set;}=700;
    public double Height {get;set;}=400;
    public List<HudItemState> Items {get;set;}=new(){new()};
}
sealed class HudWindow : Window
{
    readonly HudState state;
    readonly Action changed;
    readonly Canvas canvas=new(){ClipToBounds=true};
    readonly Grid root=new();
    readonly StackPanel toolbar=new(){Orientation=Orientation.Horizontal};
    readonly Dictionary<string,Canvas> sources;
    bool editing,managedClose;
    double contentOpacity=1;
    IntPtr hwnd;
    public int ItemCount=>state.Items.Count;
    public bool Editing=>editing;
    public HudWindow(HudState saved,Dictionary<string,Canvas> areas,Action save,Action finish) {
        state=saved;changed=save;sources=areas;
        Title="Corne · HUD canvas";WindowStyle=WindowStyle.None;AllowsTransparency=true;
        Background=Brushes.Transparent;ShowInTaskbar=false;ShowActivated=false;Topmost=true;
        MinWidth=200;MinHeight=120;Left=state.X;Top=state.Y;Width=Math.Max(200,state.Width);Height=Math.Max(120,state.Height);
        var move=new TextBlock{Text="⋮⋮ HUD canvas",Foreground=Brushes.White,Padding=new Thickness(10),Cursor=Cursors.SizeAll};
        move.MouseLeftButtonDown+=(s,e)=>{DragMove();e.Handled=true;};toolbar.Children.Add(move);
        var add=new Button{Content="+ Add item",Margin=new Thickness(4)};
        add.Click+=(s,e)=>{
            var menu=new ContextMenu();
            foreach(var id in sources.Keys){string area=id;var item=new MenuItem{Header=area};item.Click+=(sender,args)=>AddItem(area);menu.Items.Add(item);}
            add.ContextMenu=menu;menu.PlacementTarget=add;menu.IsOpen=true;
        };toolbar.Children.Add(add);
        var done=new Button{Content="Done · hide handles",Margin=new Thickness(4)};done.Click+=(s,e)=>finish();toolbar.Children.Add(done);
        root.Children.Add(canvas);toolbar.VerticalAlignment=VerticalAlignment.Top;toolbar.Background=new SolidColorBrush(Color.FromRgb(30,44,62));root.Children.Add(toolbar);Content=root;
        SourceInitialized+=(s,e)=>{hwnd=new WindowInteropHelper(this).Handle;SetEditing(editing);};
        LocationChanged+=(s,e)=>Remember();SizeChanged+=(s,e)=>Remember();
        Closing+=(s,e)=>{if(!managedClose){e.Cancel=true;Hide();}};
        Rebuild();
    }
    public void CloseCanvas(){managedClose=true;Close();}
    void Remember(){if(!IsLoaded)return;state.X=Left;state.Y=Top;state.Width=Width;state.Height=Height;changed();}
    public void AddItem(string area) {
        if(!sources.TryGetValue(area,out var source))return;
        state.Items.Add(new(){Area=area,X=30+state.Items.Count*15,Y=30+state.Items.Count*15,Width=source.Width,Height=source.Height});Rebuild();changed();
    }
    public void RemoveItem(HudItemState item){state.Items.Remove(item);Rebuild();changed();}
    public void SetOpacity(double value){contentOpacity=value;Rebuild();}
    public void SetEditing(bool value) {
        editing=value;toolbar.Visibility=value?Visibility.Visible:Visibility.Collapsed;
        root.Background=value?new SolidColorBrush(Color.FromArgb(220,20,28,40)):null;
        ResizeMode=value?ResizeMode.CanResizeWithGrip:ResizeMode.NoResize;
        if(hwnd!=IntPtr.Zero)Native.ClickThrough(hwnd,!value);
        Rebuild();
    }
    public void RefreshSources()=>Rebuild();
    void Rebuild() {
        canvas.Children.Clear();
        foreach(var item in state.Items) {
            if(!sources.TryGetValue(item.Area,out var source))continue;
            var widget=new Grid{Width=Math.Max(30,item.Width),Height=Math.Max(25,item.Height)};
            widget.Children.Add(new Rectangle{Fill=new VisualBrush(source){Stretch=Stretch.Uniform},Opacity=contentOpacity,IsHitTestVisible=false});
            Canvas.SetLeft(widget,item.X);Canvas.SetTop(widget,item.Y);canvas.Children.Add(widget);
            if(!editing)continue;
            var frame=new Border{BorderBrush=Brushes.SlateGray,BorderThickness=new Thickness(1),Background=Brushes.Transparent,Cursor=Cursors.SizeAll};widget.Children.Add(frame);
            Point start=default;double x=0,y=0;
            frame.MouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(canvas);x=item.X;y=item.Y;frame.CaptureMouse();e.Handled=true;};
            frame.MouseMove+=(s,e)=>{if(!frame.IsMouseCaptured)return;var point=e.GetPosition(canvas);item.X=Math.Clamp(x+point.X-start.X,0,Math.Max(0,canvas.ActualWidth-widget.Width));item.Y=Math.Clamp(y+point.Y-start.Y,0,Math.Max(0,canvas.ActualHeight-widget.Height));Canvas.SetLeft(widget,item.X);Canvas.SetTop(widget,item.Y);};
            frame.MouseLeftButtonUp+=(s,e)=>{frame.ReleaseMouseCapture();changed();};
            var remove=new Button{Content="×",ToolTip="Remove "+item.Area,Width=20,Height=20,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top};
            remove.Click+=(s,e)=>RemoveItem(item);widget.Children.Add(remove);
            var grip=new Thumb{Width=14,Height=14,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Cursor=Cursors.SizeNWSE};
            grip.DragDelta+=(s,e)=>{item.Width=widget.Width=Math.Max(30,widget.Width+e.HorizontalChange);item.Height=widget.Height=Math.Max(25,widget.Height+e.VerticalChange);changed();};widget.Children.Add(grip);
        }
    }
}
