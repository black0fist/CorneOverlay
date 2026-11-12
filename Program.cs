using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CorneOverlay;

static class Program
{
    [STAThread] static void Main(string[] args) {
        Storage.Initialize(args.Any(a=>a is "--test" or "--ui-test" or "--snapshot" or "--probe" or "--export-definition"));
        if(args.Contains("--probe")) {
            File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"device-probe.json"),Keyboard.Probe().GetAwaiter().GetResult()); return;
        }
        if(args.Contains("--test")) { SelfTest.Run(); return; }
        if(args.Contains("--export-definition")) {
            Keyboard.ExportDefinition(args.First(a=>!a.StartsWith("--"))).GetAwaiter().GetResult();return;
        }
        if(args.Contains("--connection-test")) {
            ConnectionTest(args.First(a=>!a.StartsWith("--"))).GetAwaiter().GetResult();return;
        }
        using var instance=new System.Threading.Mutex(true,"Local\\CorneOverlay.Desktop"+(args.Any(a=>a is "--ui-test" or "--snapshot")?Guid.NewGuid().ToString():""),out bool firstInstance);
        if(!firstInstance){MessageBox.Show("Corne Overlay is already running. Use its keyboard icon in the system tray (check the ^ menu beside the clock).","Corne Overlay");return;}
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
        app.DispatcherUnhandledException+=(s,e)=>{
            File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"last-error.txt"),e.Exception.ToString());
            MessageBox.Show(e.Exception.Message,"Corne Overlay"); e.Handled=true;
        };
        app.Run(new Overlay(args.FirstOrDefault(a=>!a.StartsWith("--")),args.Contains("--snapshot"),args.Contains("--ui-test")));
    }
    static async Task ConnectionTest(string path) {
        var resultPath=System.IO.Path.Combine(AppContext.BaseDirectory,"connection-test-results.txt");
        try {
            using var keyboard=new Keyboard{Layout=new Layout(path)};
            var live=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            keyboard.Frame+=frame=>{if(frame.Physical)live.TrySetResult();};
            keyboard.Start();await live.Task.WaitAsync(TimeSpan.FromSeconds(12));
            await keyboard.SetPaused(true).WaitAsync(TimeSpan.FromSeconds(3));
            using(var probe=JsonDocument.Parse(await Keyboard.Probe())) {
                if(!probe.RootElement.EnumerateArray().Any(row=>row.TryGetProperty("Uid",out var uid) && uid.GetString()==keyboard.Layout.Uid.ToString()))throw new Exception("Keyboard did not respond independently after release");
            }
            live=new(TaskCreationOptions.RunContinuationsAsynchronously);
            await keyboard.SetPaused(false);await live.Task.WaitAsync(TimeSpan.FromSeconds(12));
            await keyboard.SetPaused(true).WaitAsync(TimeSpan.FromSeconds(3));
            File.WriteAllText(resultPath,"PASS: live physical polling, release, independent HID query while paused, resume, release again.");
        }catch(Exception ex){File.WriteAllText(resultPath,"FAIL: "+ex);}
    }
}

sealed class Overlay : Window
{
    readonly Keyboard keyboard=new();
    readonly LayerTracker tracker=new();
    readonly KeyHook keyHook=new();
    readonly WrapPanel layerButtons=new() { Margin=new Thickness(0,10,0,10) };
    readonly Canvas board=new();
    readonly Dictionary<string,Canvas> areaCanvases=new();
    readonly Dictionary<string,AreaWindow> areaWindows=new();
    Dictionary<string,AreaState> areaStates=new();
    HudState hudState=new();
    HudWindow? hudWindow;
    readonly TextBlock layerBadge=new(){FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    bool floatingReady,hudOnly,overlayShown=true,moveTogether,movingGroup,settingsReady,settingsWritable=true;
    Geometry? geometry;
    readonly Dictionary<(int,int),TextBlock> encoderLabels=new();
    readonly TextBlock status=new() { FontSize=11,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0) };
    readonly TextBlock fileText=new() { FontSize=11,Foreground=Brush("#9DA9BC"),TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=440 };
    readonly TextBlock title=new() { Text="CORNE / LAYER 0",FontSize=15,FontWeight=FontWeights.SemiBold };
    readonly TextBlock encoders=new() { FontSize=11,Foreground=Brush("#9DA9BC"),Margin=new Thickness(0,10,0,0) };
    readonly List<UIElement> controls=new();
    readonly Slider opacitySlider=new() {Minimum=15,Maximum=100,Value=90,Width=140,Margin=new Thickness(10,0,10,0)};
    readonly TextBlock opacityLabel=new() {Text="90%",VerticalAlignment=VerticalAlignment.Center};
    readonly Thumb resizeGrip=new() {Width=22,Height=22,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Cursor=Cursors.SizeNWSE,ToolTip="Drag to resize"};
    readonly Dictionary<(int,int),Border> cells=new();
    readonly Dictionary<(int,int),TextBlock> labels=new();
    readonly HashSet<int> downKeys=new();
    readonly DispatcherTimer reloadTimer=new() {Interval=TimeSpan.FromMilliseconds(400)};
    readonly DispatcherTimer usageTimer=new() {Interval=TimeSpan.FromSeconds(15)};
    Usage? usage;
    Wpm? wpm;
    readonly DispatcherTimer wpmTimer=new(){Interval=TimeSpan.FromMilliseconds(250)};
    readonly TextBlock wpmBadge=new(){FontSize=12,Foreground=Brushes.White,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    bool heatmap,heatmapCurrentLayer,counting=true,correctionMap,shiftLegends=true;
    readonly string settingsPath=Storage.File("overlay-settings.json");
    System.Windows.Forms.NotifyIcon? tray;
    System.Windows.Forms.ContextMenuStrip? trayMenu;
    System.Drawing.Icon? trayIcon;
    Layout? layout;
    string filePath="";
    FileSystemWatcher? watcher;
    DateTime reloadDue=DateTime.MaxValue;
    uint mask=1;
    bool clickThrough=true,physical,verified;
    IntPtr hwnd;
    string connection="Connecting…";
    public Overlay(string? initial,bool snapshot=false,bool uiTest=false) {
        Title="Corne Overlay"; Width=866; Height=470; MinWidth=320; MinHeight=190; SizeToContent=SizeToContent.Manual; ResizeMode=ResizeMode.CanResize;
        WindowStyle=WindowStyle.None; AllowsTransparency=true; Background=Brushes.Transparent; Topmost=true; ShowActivated=false;
        Foreground=Brush("#E7EDF7"); FontFamily=new FontFamily("Segoe UI");
        var root=new StackPanel();
        var shell=new Border { Background=null,BorderThickness=new Thickness(0),Padding=new Thickness(18),Child=root };
        shell.Width=866;
        var surface=new Grid();
        surface.Children.Add(new Viewbox {Child=shell,Stretch=Stretch.Uniform});
        var gripVisual=new FrameworkElementFactory(typeof(TextBlock));
        gripVisual.SetValue(TextBlock.TextProperty,"◢");
        gripVisual.SetValue(TextBlock.ForegroundProperty,Brush("#B4C6DE"));
        gripVisual.SetValue(TextBlock.FontSizeProperty,20.0);
        resizeGrip.Template=new ControlTemplate(typeof(Thumb)) {VisualTree=gripVisual};
        resizeGrip.DragDelta+=(s,e)=>{Width=Math.Max(MinWidth,ActualWidth+e.HorizontalChange);Height=Math.Max(MinHeight,ActualHeight+e.VerticalChange);};
        surface.Children.Add(resizeGrip); Content=surface;
        var sizes=new ContextMenu();
        foreach(int percent in new[]{60,80,100,125}) {
            int size=percent;
            var option=new MenuItem{Header=$"Size · {size}%"}; option.Click+=(s,e)=>{Width=866*size/100.0;Height=470*size/100.0;}; sizes.Items.Add(option);
        }
        title.ContextMenu=sizes;
        var heading=new DockPanel();
        var close=Button("×",()=>Close()); DockPanel.SetDock(close,Dock.Right); heading.Children.Add(close);
        var pin=Button("Click-through",()=>SetClickThrough(!clickThrough)); DockPanel.SetDock(pin,Dock.Right); heading.Children.Add(pin);
        heading.Children.Add(title); root.Children.Add(heading);
        controls.Add(heading);
        heading.MouseLeftButtonDown+=(s,e)=>{ if(e.OriginalSource is TextBlock) DragMove(); };
        var files=new DockPanel{Margin=new Thickness(0,8,0,0)};
        var open=Button("Open .vil",OpenFile); DockPanel.SetDock(open,Dock.Right); files.Children.Add(open); files.Children.Add(fileText); root.Children.Add(files);
        controls.Add(files);
        var appearance=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,0)};
        appearance.Children.Add(new TextBlock{Text="Key opacity",VerticalAlignment=VerticalAlignment.Center});
        appearance.Children.Add(opacitySlider); appearance.Children.Add(opacityLabel);
        opacitySlider.ValueChanged+=(s,e)=>{board.Opacity=opacitySlider.Value/100;foreach(var area in areaWindows.Values)area.SetOpacity(opacitySlider.Value/100);hudWindow?.SetOpacity(opacitySlider.Value/100);opacityLabel.Text=$"{opacitySlider.Value:0}%";SaveSettings();};
        board.Opacity=opacitySlider.Value/100;
        root.Children.Add(appearance); controls.Add(appearance);
        root.Children.Add(layerButtons); controls.Add(layerButtons);
        root.Children.Add(board); root.Children.Add(encoders); controls.Add(encoders); root.Children.Add(status); controls.Add(status);
        var help=new TextBlock {Text="Ctrl+Alt+F12 · controls / cutout     Ctrl+Alt+F11 · show / hide     Drag title to move · drag ◢ to resize",FontSize=10,Foreground=Brush("#8090A6"),Margin=new Thickness(0,8,0,0)};
        root.Children.Add(help); controls.Add(help);
        help.Text="Tray icon · show controls, move, resize, opacity, layers     Drag title to move · drag ◢ to resize";
        Left=Math.Max(0,SystemParameters.WorkArea.Right-Width-24); Top=Math.Max(0,SystemParameters.WorkArea.Bottom-420);
        Loaded+=(s,e)=>{
            Top=Math.Clamp(Top,SystemParameters.WorkArea.Top,Math.Max(SystemParameters.WorkArea.Top,SystemParameters.WorkArea.Bottom-ActualHeight-16));
            if(!uiTest && !snapshot && !floatingReady){CreateAreaWindows();Hide();}
        };
        string? previous=null;
        if(File.Exists(settingsPath)) try {
            using var doc=Storage.ReadSettings(settingsPath);
            var settings=doc.RootElement;
            previous=settings.GetProperty("file").GetString();
            if(settings.TryGetProperty("width",out var width)) Width=Math.Clamp(width.GetDouble(),320,3000);
            if(settings.TryGetProperty("height",out var height)) Height=Math.Clamp(height.GetDouble(),190,1600);
            if(settings.TryGetProperty("opacity",out var opacity)) opacitySlider.Value=Math.Clamp(opacity.GetDouble(),15,100);
            if(settings.TryGetProperty("clickThrough",out var locked)) clickThrough=locked.GetBoolean();
            if(settings.TryGetProperty("heatmap",out var heat))heatmap=heat.GetBoolean();
            if(settings.TryGetProperty("heatmapCurrentLayer",out var scope))heatmapCurrentLayer=scope.GetBoolean();
            if(settings.TryGetProperty("counting",out var recording))counting=recording.GetBoolean();
            if(settings.TryGetProperty("correctionMap",out var corrections))correctionMap=corrections.GetBoolean();
            if(settings.TryGetProperty("shiftLegends",out var legends))shiftLegends=legends.GetBoolean();
            if(settings.TryGetProperty("hudState",out var savedHud))hudState=JsonSerializer.Deserialize<HudState>(savedHud.GetRawText())??new();
            if(settings.TryGetProperty("hudOnly",out var hud))hudOnly=hud.GetBoolean();
            if(settings.TryGetProperty("moveTogether",out var together))moveTogether=together.GetBoolean();
            if(settings.TryGetProperty("areaStates",out var regions))areaStates=JsonSerializer.Deserialize<Dictionary<string,AreaState>>(regions.GetRawText())??new();
            if(settings.TryGetProperty("left",out var left)) Left=Math.Clamp(left.GetDouble(),SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth-100);
            if(settings.TryGetProperty("top",out var top)) Top=Math.Clamp(top.GetDouble(),SystemParameters.VirtualScreenTop,SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-100);
        } catch(Exception ex) {
            settingsWritable=false;
            MessageBox.Show("Your saved configuration could not be loaded. It has been preserved and will not be overwritten.\n"+settingsPath+"\n"+ex.Message,"Corne Overlay · configuration recovery");
        }
        var path=initial??previous??System.IO.Path.Combine(AppContext.BaseDirectory,"current 4x7.vil");
        if(File.Exists(path)) Load(path); else {filePath=path;status.Text="Saved layout file unavailable · choose your Vial .vil file to reconnect.";}
        settingsReady=true;
        File.WriteAllText(Storage.File("startup-state.json"),JsonSerializer.Serialize(new{startedUtc=DateTime.UtcNow,settingsPath,file=filePath,opacity=opacitySlider.Value,areas=areaStates.Count,hudItems=hudState.Items.Count,settingsWritable}));
        keyboard.Frame+=f=>Dispatcher.BeginInvoke(()=>OnFrame(f));
        keyboard.Definition+=(g,uid)=>Dispatcher.BeginInvoke(()=>{if(layout?.Uid==uid){geometry=g;BuildBoard();RefreshLabels();}});
        keyHook.Key+=(vk,down)=>{
            if(down) downKeys.Add(vk); else downKeys.Remove(vk);
            if(!physical || vk is 16 or 160 or 161) RequestPaint();
        };
        SourceInitialized+=(s,e)=>{
            hwnd=new WindowInteropHelper(this).Handle;
            SetClickThrough(clickThrough);
            HwndSource.FromHwnd(hwnd).AddHook((IntPtr h,int m,IntPtr w,IntPtr l,ref bool handled)=>{
                if(m==0x312) {
                    if(w.ToInt32()==1) SetClickThrough(!clickThrough);
                    if(w.ToInt32()==2) ShowOverlay(!overlayShown);
                    handled=true;
                }
                return IntPtr.Zero;
            });
            Native.RegisterHotKey(hwnd,1,0x4003,0x7B); Native.RegisterHotKey(hwnd,2,0x4003,0x7A);
            if(!uiTest && !snapshot) {
                CreateTray();
            }
            if(!uiTest) keyboard.Start();
            else _=RunUiTest();
            if(snapshot) {
                var capture=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
                capture.Tick+=(s,e)=>{
                    capture.Stop();
                    var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
                    bitmap.Render((Visual)Content);
                    var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using(var output=File.Create(System.IO.Path.Combine(AppContext.BaseDirectory,"preview.png"))) png.Save(output);
                    File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"connection-status.txt"),connection);
                    Close();
                }; capture.Start();
            }
        };
        reloadTimer.Tick+=(s,e)=>{
            if(DateTime.UtcNow<reloadDue) return;
            reloadDue=DateTime.MaxValue;
            try { Load(filePath); } catch(Exception ex) { status.Text="File reload failed; keeping previous layout · "+ex.Message; reloadDue=DateTime.UtcNow.AddSeconds(2); }
        }; reloadTimer.Start();
        wpmTimer.Tick+=(s,e)=>RefreshWpm();wpmTimer.Start();
        usageTimer.Tick+=(s,e)=>{SaveUsage();SaveSettings();};usageTimer.Start();
        Closed+=(s,e)=>{
            wpmTimer.Stop();usageTimer.Stop();SaveUsage();
            reloadTimer.Stop(); watcher?.Dispose(); keyboard.Dispose(); keyHook.Dispose();
            foreach(var area in areaWindows.Values)area.CloseArea();areaWindows.Clear();hudWindow?.CloseCanvas();
            if(tray!=null) {tray.Visible=false;tray.Dispose();} trayMenu?.Dispose();trayIcon?.Dispose();
            Native.UnregisterHotKey(hwnd,1); Native.UnregisterHotKey(hwnd,2);
            SaveSettings();
        };
    }
    void SaveSettings() {
        if(!settingsReady || !settingsWritable || string.IsNullOrEmpty(filePath))return;
        try {
            Storage.SaveSettings(settingsPath,JsonSerializer.Serialize(new {file=filePath,left=Left,top=Top,width=Width,height=Height,opacity=opacitySlider.Value,clickThrough,heatmap,heatmapCurrentLayer,counting,correctionMap,shiftLegends,hudOnly,areaStates,moveTogether,hudState}));
        }catch(Exception ex){status.Text="Could not save settings · "+ex.Message;}
    }
    void SaveUsage() {
        try {usage?.Save();wpm?.Save();} catch(Exception ex) {status.Text="Could not save usage counts · "+ex.Message;}
    }
    void ExportUsage() {
        if(usage==null || layout==null)return;
        var dialog=new SaveFileDialog{Filter="CSV usage report (*.csv)|*.csv",FileName="corne-usage.csv"};
        if(dialog.ShowDialog()==true)try {usage.Export(dialog.FileName,layout);}catch(Exception ex){MessageBox.Show(ex.Message,"Could not export usage");}
    }
    void CreateTray() {
        // A keyboard glyph drawn locally; no external icon files are needed.
        using var bitmap=new System.Drawing.Bitmap(32,32);
        using(var graphics=System.Drawing.Graphics.FromImage(bitmap)) {
            graphics.Clear(System.Drawing.Color.Transparent);
            using var background=new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(29,44,61));
            using var accent=new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(101,225,194));
            graphics.FillRectangle(background,1,7,30,20);
            for(int r=0;r<2;r++) for(int c=0;c<5;c++) graphics.FillRectangle(accent,4+c*5,10+r*5,3,3);
            graphics.FillRectangle(accent,9,21,14,3);
        }
        var iconHandle=bitmap.GetHicon();
        using(var temporary=System.Drawing.Icon.FromHandle(iconHandle)) trayIcon=(System.Drawing.Icon)temporary.Clone();
        Native.DestroyIcon(iconHandle);
        tray=new System.Windows.Forms.NotifyIcon {Icon=trayIcon,Text=$"Corne · Layer {Highest(mask)}",Visible=true};
        tray.DoubleClick+=(s,e)=>Dispatcher.Invoke(RevealControls);
        BuildTrayMenu();
    }
    void RevealControls() { ShowOverlay(true);if(!floatingReady && !IsVisible)Show();SetClickThrough(false); }
    void ShowOverlay(bool show) {
        overlayShown=show;
        if(floatingReady){UpdateAreaVisibility();if(!show)Hide();}else {if(show)Show();else Hide();}
    }
    void UpdateAreaVisibility() {
        foreach(var (id,window) in areaWindows) {
            bool visible=overlayShown && !hudOnly && areaStates[id].Visible;
            if(visible){window.Show();window.Lock(clickThrough);}else window.Hide();
        }
        if(hudOnly && overlayShown){EnsureHud();hudWindow!.Show();hudWindow.SetEditing(!clickThrough);}else hudWindow?.Hide();
    }
    void EnsureHud() {
        if(hudWindow!=null)return;
        hudWindow=new HudWindow(hudState,areaCanvases,SaveSettings,()=>{SetClickThrough(true);SaveSettings();});
        hudWindow.SetOpacity(opacitySlider.Value/100);
    }
    void CreateAreaWindows() {
        if(!IsLoaded)return;
        foreach(var area in areaWindows.Values)area.CloseArea();areaWindows.Clear();
        foreach(var (id,canvas) in areaCanvases) {
            if(!areaStates.TryGetValue(id,out var state)){state=new AreaState();areaStates[id]=state;}
            if(!state.Placed) {
                var rect=canvas.TransformToAncestor(this).TransformBounds(new Rect(0,0,canvas.Width,canvas.Height));
                state.X=Left+rect.Left;state.Y=Top+rect.Top;state.Width=rect.Width;state.Height=rect.Height;state.Placed=true;
            }
            board.Children.Remove(canvas);
            // Canvas coordinates position this area inside the original preview only.
            Canvas.SetLeft(canvas,0);Canvas.SetTop(canvas,0);
            var window=new AreaWindow(id,canvas,state,SaveSettings);
            window.Moved+=(source,dx,dy)=>{
                if(!moveTogether || movingGroup)return;
                movingGroup=true;
                try {foreach(var other in areaWindows.Values)if(other!=source){other.Left+=dx;other.Top+=dy;}}finally{movingGroup=false;}
                SaveSettings();
            };
            window.SetOpacity(opacitySlider.Value/100);areaWindows[id]=window;
        }
        floatingReady=true;hudWindow?.RefreshSources();UpdateAreaVisibility();BuildTrayMenu();SaveSettings();
    }
    void BuildTrayMenu() {
        if(tray==null) return;
        var menu=new System.Windows.Forms.ContextMenuStrip();
        System.Windows.Forms.ToolStripMenuItem Item(string label,Action action) {
            var item=new System.Windows.Forms.ToolStripMenuItem(label); item.Click+=(s,e)=>Dispatcher.Invoke(()=>{action();SaveSettings();}); return item;
        }
        var visibility=Item("Show / hide overlay",()=>ShowOverlay(!overlayShown)); menu.Items.Add(visibility);
        menu.Items.Add(Item("Move / resize · show controls",()=>{moveTogether=false;RevealControls();}));
        var groupMove=Item("Move all together",()=>{moveTogether=!moveTogether;RevealControls();SaveSettings();});menu.Items.Add(groupMove);
        var handles=Item("Show move / resize handles",()=>{SetClickThrough(!clickThrough);SaveSettings();});menu.Items.Add(handles);
        menu.Items.Add(Item("Hide all handles · lock overlay",()=>{ShowOverlay(true);SetClickThrough(true);if(floatingReady)Hide();SaveSettings();}));
        menu.Items.Add(Item("Settings panel…",()=>{Show();SetClickThrough(false);}));
        var hudItem=Item("HUD mode · separate canvas",()=>{hudOnly=!hudOnly;UpdateAreaVisibility();SaveSettings();});menu.Items.Add(hudItem);
        menu.Items.Add(Item("Edit HUD canvas…",()=>{hudOnly=true;ShowOverlay(true);SetClickThrough(false);hudWindow!.Activate();SaveSettings();}));
        var areasMenu=new System.Windows.Forms.ToolStripMenuItem("Show / hide areas");
        foreach(var id in areaCanvases.Keys) {
            string areaId=id;
            var item=Item(areaId,()=>{if(!areaStates.TryGetValue(areaId,out var state)){state=new AreaState();areaStates[areaId]=state;}state.Visible=!state.Visible;hudOnly=false;UpdateAreaVisibility();SaveSettings();});
            item.Tag=areaId;areasMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(areasMenu);
        var wpmToggle=Item("Show WPM counter",()=>{
            if(hudOnly) {
                EnsureHud();var items=hudState.Items.Where(i=>i.Area=="WPM counter").ToArray();
                if(items.Length>0){foreach(var item in items)hudWindow!.RemoveItem(item);}else hudWindow!.AddItem("WPM counter");
                SaveSettings();return;
            }
            if(!areaStates.TryGetValue("WPM counter",out var state)){state=new AreaState();areaStates["WPM counter"]=state;}
            state.Visible=!state.Visible;UpdateAreaVisibility();SaveSettings();
        });menu.Items.Add(wpmToggle);
        var averageWpm=new System.Windows.Forms.ToolStripMenuItem("Average WPM: —"){Enabled=false};menu.Items.Add(averageWpm);
        menu.Items.Add(Item("Center on screen",()=>{
            if(floatingReady) {
                ShowOverlay(true);Rect bounds=Rect.Empty;
                foreach(var window in areaWindows.Values.Where(w=>w.IsVisible))bounds.Union(new Rect(window.Left,window.Top,window.ActualWidth,window.ActualHeight));
                if(!bounds.IsEmpty) {
                    var work=SystemParameters.WorkArea;double dx=work.Left+(work.Width-bounds.Width)/2-bounds.Left,dy=work.Top+(work.Height-bounds.Height)/2-bounds.Top;
                    foreach(var window in areaWindows.Values.Where(w=>w.IsVisible)){window.Left+=dx;window.Top+=dy;}
                }
                return;
            }
            if(!IsVisible)Show();
            var area=SystemParameters.WorkArea;
            Width=Math.Min(Width,area.Width);Height=Math.Min(Height,area.Height);
            Left=area.Left+(area.Width-Width)/2;Top=area.Top+(area.Height-Height)/2;
        }));
        var opacity=new System.Windows.Forms.ToolStripMenuItem("Opacity");
        foreach(int percent in new[]{15,25,40,60,80,90,100}) {
            int value=percent; var item=Item($"{value}%",()=>opacitySlider.Value=value);item.Tag=value;opacity.DropDownItems.Add(item);
        }
        menu.Items.Add(opacity);
        var sizeMenu=new System.Windows.Forms.ToolStripMenuItem("Size");
        foreach(int percent in new[]{60,80,100,125}) {
            int value=percent; sizeMenu.DropDownItems.Add(Item($"{value}%",()=>{
                Width=866*value/100.0;Height=470*value/100.0;
                foreach(var (id,window) in areaWindows){window.Width=Math.Max(40,areaCanvases[id].Width*value/100.0);window.Height=Math.Max(30,areaCanvases[id].Height*value/100.0);}
            }));
        }
        menu.Items.Add(sizeMenu);
        var layers=new System.Windows.Forms.ToolStripMenuItem("Current layer · sync display");
        if(layout!=null) for(int i=0;i<layout.Layers;i++) {
            int layer=i;var item=Item($"Layer {i}",()=>{mask=1u|(1u<<layer);tracker.Reset(mask,preserveHeld:true);RefreshLabels();});item.Tag=layer;layers.DropDownItems.Add(item);
        }
        menu.Items.Add(layers);
        menu.Items.Add(Item("Reset display to base layer",()=>{mask=1;tracker.Reset(mask,preserveHeld:true);RefreshLabels();}));
        var vialMode=Item("Remap in Vial · open vial.rocks",async ()=>{
            try {
                await keyboard.SetPaused(true);
                physical=false;verified=false;matrix=null;usage?.Disconnect();wpm?.Disconnect();Paint();
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://vial.rocks/"){UseShellExecute=true});
            }catch(Exception ex){MessageBox.Show(ex.Message,"Remap in Vial");}
        });menu.Items.Add(vialMode);
        var resumeKeyboard=Item("Resume keyboard connection",async ()=>{await keyboard.SetPaused(false);});menu.Items.Add(resumeKeyboard);
        menu.Items.Add(Item("Open .vil file…",()=>{RevealControls();OpenFile();}));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        var heatmapItem=Item("Show heatmap",()=>{heatmap=!heatmap;Paint();});menu.Items.Add(heatmapItem);
        var scope=Item("Heatmap: current layer only",()=>{heatmapCurrentLayer=!heatmapCurrentLayer;Paint();});menu.Items.Add(scope);
        var corrections=Item("Heatmap: possible correction rate",()=>{correctionMap=!correctionMap;heatmap=true;Paint();});menu.Items.Add(corrections);
        var legends=Item("Show Shift symbols",()=>{shiftLegends=!shiftLegends;Paint();});menu.Items.Add(legends);
        var record=Item("Count Corne key presses",()=>{counting=!counting;if(usage!=null){usage.Enabled=counting;SaveUsage();}if(wpm!=null){wpm.Enabled=counting;if(!counting)wpm.Disconnect();RefreshWpm();}});menu.Items.Add(record);
        menu.Items.Add(Item("Export usage CSV…",ExportUsage));
        menu.Items.Add(Item("Open saved data folder…",()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Storage.Root){UseShellExecute=true})));
        var totals=new System.Windows.Forms.ToolStripMenuItem("0 recorded presses"){Enabled=false};menu.Items.Add(totals);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(Item("Exit",Close));
        menu.Opening+=(s,e)=>{
            vialMode.Checked=keyboard.Paused;resumeKeyboard.Enabled=keyboard.Paused;
            visibility.Text=overlayShown?"Hide overlay":"Show overlay";
            wpmToggle.Checked=hudOnly?hudState.Items.Any(i=>i.Area=="WPM counter"):(areaStates.TryGetValue("WPM counter",out var wpmState)?wpmState.Visible:true);averageWpm.Text=$"Average WPM: {wpm?.Average??0:0.0} · active typing";
            hudItem.Checked=hudOnly;handles.Checked=!clickThrough;
            groupMove.Checked=moveTogether;
            foreach(System.Windows.Forms.ToolStripMenuItem item in areasMenu.DropDownItems)item.Checked=areaStates.TryGetValue((string)item.Tag!,out var state)?state.Visible:true;
            heatmapItem.Checked=heatmap;scope.Checked=heatmapCurrentLayer;record.Checked=usage?.Enabled==true;
            corrections.Checked=correctionMap;legends.Checked=shiftLegends;
            totals.Text=$"{usage?.Total??0:N0} recorded Corne presses";
            foreach(System.Windows.Forms.ToolStripMenuItem item in opacity.DropDownItems) item.Checked=Math.Abs(opacitySlider.Value-(int)item.Tag!)<1;
            foreach(System.Windows.Forms.ToolStripMenuItem item in layers.DropDownItems) item.Checked=(int)item.Tag! == Highest(mask);
        };
        var old=trayMenu;trayMenu=menu;tray.ContextMenuStrip=menu;old?.Dispose();
    }
    async Task RunUiTest() {
        string temp=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"corne-overlay-ui-"+Guid.NewGuid()+".vil");
        try {
            areaStates=new();hudOnly=false;
            File.Copy(filePath,temp); Load(temp);
            heatmap=false;
            SetClickThrough(true);
            if(controls.Any(c=>c.Visibility!=Visibility.Hidden) || resizeGrip.Visibility!=Visibility.Hidden) throw new Exception("Cutout controls were not hidden");
            opacitySlider.Value=45;
            if(Math.Abs(board.Opacity-0.45)>0.001) throw new Exception("Opacity slider did not affect keys");
            Width=650; Height=360;
            await Task.Delay(100);
            if(Math.Abs(ActualWidth-650)>1 || Math.Abs(ActualHeight-360)>1) throw new Exception("Window resizing failed");
            SaveSettings();
            using(var savedSettings=JsonDocument.Parse(File.ReadAllText(settingsPath))) {
                if(savedSettings.RootElement.GetProperty("width").GetDouble()!=650 || savedSettings.RootElement.GetProperty("opacity").GetDouble()!=45)throw new Exception("Settings persistence failed");
            }
            var cutout=new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
            cutout.Render((Visual)Content);
            var pixels=new byte[(int)ActualWidth*(int)ActualHeight*4]; cutout.CopyPixels(pixels,(int)ActualWidth*4,0);
            if(pixels[3]!=0 || !Enumerable.Range(0,pixels.Length/4).Any(i=>pixels[i*4+3]>0)) throw new Exception("Cutout alpha is invalid");
            SetClickThrough(false);
            if(controls.Any(c=>c.Visibility!=Visibility.Visible) || resizeGrip.Visibility!=Visibility.Visible) throw new Exception("Settings controls did not return");
            opacitySlider.Value=90; Width=866; Height=470; SetClickThrough(true);
            downKeys.Add(160);Paint();
            if(labels[(0,1)].Text!="!")throw new Exception("Live Shift symbol failed");
            downKeys.Remove(160);Paint();
            if(!labels[(0,1)].Text.Contains("!"))throw new Exception("Secondary Shift legend failed");
            CreateTray();
            if(tray==null || !tray.Visible || trayMenu==null)throw new Exception("Tray icon did not initialize");
            await keyboard.SetPaused(true);
            if(!keyboard.Paused)throw new Exception("Vial release mode failed");
            await keyboard.SetPaused(false);
            if(keyboard.Paused)throw new Exception("Vial resume failed");
            var moveItem=trayMenu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text!.StartsWith("Move /"));
            moveItem.PerformClick();
            if(clickThrough || !IsVisible)throw new Exception("Tray move/resize action failed");
            var opacityMenu=trayMenu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text=="Opacity");
            opacityMenu.DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text=="60%").PerformClick();
            if(Math.Abs(board.Opacity-0.6)>0.001)throw new Exception("Tray opacity action failed");
            trayMenu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text!.StartsWith("Hide all handles")).PerformClick();
            if(!clickThrough)throw new Exception("Tray cutout action failed");
            opacitySlider.Value=90;
            var state=new bool[layout!.Rows,layout.Cols]; state[4,3]=true;
            OnFrame(new(state,null,"UI test",true));
            if(mask!=17 || labels[(1,1)].Text!="Num 6") throw new Exception("Physical layer switch failed");
            if(((SolidColorBrush)cells[(4,3)].Background).Color!=(Color)ColorConverter.ConvertFromString("#65E1C2")) throw new Exception("Physical key highlight failed");
            state[4,3]=false; OnFrame(new(state,null,"UI test",true));
            if(((SolidColorBrush)cells[(4,3)].Background).Color!=(Color)ColorConverter.ConvertFromString("#202C3E")) throw new Exception("Key release failed");
            state[1,1]=true;OnFrame(new(state,null,"UI test",true));state[1,1]=false;OnFrame(new(state,null,"UI test",true));
            trayMenu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text=="Show heatmap").PerformClick();
            if(!heatmap || !labels[(1,1)].Text.Contains('\n') || ((SolidColorBrush)cells[(1,1)].Background).Color==(Color)ColorConverter.ConvertFromString("#202C3E"))throw new Exception("Heatmap count/color failed");
            trayMenu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text=="Show heatmap").PerformClick();
            var node=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(temp))!;
            node["layout"]![4]![1]![1]="KC_F24";
            File.WriteAllText(temp,node.ToJsonString());
            await Task.Delay(1500);
            if(labels[(1,1)].Text!="F24") throw new Exception("Automatic file reload failed");
            File.WriteAllText(temp,"{partial save");
            await Task.Delay(1200);
            if(labels[(1,1)].Text!="F24") throw new Exception("Invalid file overwrote valid layout");
            CreateAreaWindows();await Task.Delay(100);
            if(areaWindows.Count!=8)throw new Exception("Independent areas were not created");
            var wpmItem=trayMenu!.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text=="Show WPM counter");
            areaStates["WPM counter"].Visible=true;UpdateAreaVisibility();wpmItem.PerformClick();
            if(areaWindows["WPM counter"].IsVisible)throw new Exception("WPM hide toggle failed");
            wpmItem.PerformClick();if(!areaWindows["WPM counter"].IsVisible)throw new Exception("WPM show toggle failed");
            var rightWindow=areaWindows["Right keys"];double rightX=rightWindow.Left;
            var leftWindow=areaWindows["Left keys"];leftWindow.Left+=75;
            if(rightWindow.Left!=rightX || areaStates["Left keys"].X!=leftWindow.Left)throw new Exception("Independent area movement failed");
            moveTogether=true;double separation=rightWindow.Left-leftWindow.Left;double oldRight=rightWindow.Left;leftWindow.Left+=40;
            if(rightWindow.Left!=oldRight+40 || rightWindow.Left-leftWindow.Left!=separation)throw new Exception("Group movement failed");moveTogether=false;
            trayMenu!.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text=="HUD mode · separate canvas").PerformClick();
            if(hudWindow?.IsVisible!=true || areaWindows.Values.Any(w=>w.IsVisible))throw new Exception("Separate HUD failed");
            var hudWpm=trayMenu!.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text=="Show WPM counter");
            hudState.Items.RemoveAll(i=>i.Area=="WPM counter");hudWindow.RefreshSources();hudWpm.PerformClick();
            if(!hudState.Items.Any(i=>i.Area=="WPM counter"))throw new Exception("HUD WPM add toggle failed");
            hudWpm.PerformClick();if(hudState.Items.Any(i=>i.Area=="WPM counter"))throw new Exception("HUD WPM remove toggle failed");
            SetClickThrough(false);
            int itemCount=hudWindow.ItemCount;hudWindow.AddItem("Left keys");
            if(hudWindow.ItemCount!=itemCount+1 || !hudWindow.Editing)throw new Exception("HUD add/edit failed");
            hudState.Items.Last().X=125;hudState.Items.Last().Width=280;
            hudWindow.RefreshSources();SaveSettings();
            using(var savedHud=JsonDocument.Parse(File.ReadAllText(settingsPath)))if(savedHud.RootElement.GetProperty("hudState").GetProperty("Items")[itemCount].GetProperty("X").GetDouble()!=125)throw new Exception("HUD persistence failed");
            SetClickThrough(true);hudWindow.UpdateLayout();
            var hudImage=new System.Windows.Media.Imaging.RenderTargetBitmap((int)hudWindow.ActualWidth,(int)hudWindow.ActualHeight,96,96,PixelFormats.Pbgra32);
            hudImage.Render((Visual)hudWindow.Content);
            var hudPixels=new byte[700*400*4];
            hudPixels=new byte[hudImage.PixelWidth*hudImage.PixelHeight*4];hudImage.CopyPixels(hudPixels,hudImage.PixelWidth*4,0);
            if(hudPixels[3]!=0 || Enumerable.Range(0,hudPixels.Length/4).Count(i=>hudPixels[i*4+3]>0)<3000)throw new Exception("HUD live visual rendering/cutout failed");
            var hudPng=new System.Windows.Media.Imaging.PngBitmapEncoder();hudPng.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(hudImage));
            using(var output=File.Create(System.IO.Path.Combine(AppContext.BaseDirectory,"hud-preview.png")))hudPng.Save(output);
            hudWindow.RemoveItem(hudState.Items.Last());SetClickThrough(true);
            if(hudWindow.Editing || hudWindow.ItemCount!=itemCount)throw new Exception("HUD remove/lock failed");
            var areaMenu=trayMenu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text=="Show / hide areas");
            areaMenu.DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i=>i.Text=="Left encoder").PerformClick();
            if(areaWindows["Left encoder"].IsVisible || !areaWindows["Right encoder"].IsVisible)throw new Exception("Independent area visibility failed");
            SaveSettings();
            using(var saved=JsonDocument.Parse(File.ReadAllText(settingsPath)))if(saved.RootElement.GetProperty("areaStates").GetProperty("Left keys").GetProperty("X").GetDouble()!=leftWindow.Left)throw new Exception("Area position persistence failed");
            double retainedX=leftWindow.Left;
            File.WriteAllText(temp,node.ToJsonString());await Task.Delay(1300);
            if(areaWindows.Count!=8 || areaWindows["Left keys"].Left!=retainedX || !labels[(1,1)].Text.StartsWith("F24"))throw new Exception("Floating areas reload failed");
            hudOnly=false;
            File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"ui-test-results.txt"),"PASS: Vial pause/resume, cutout, opacity, resize, tray, layer tracking, press/release, file reload, eight floating areas including WPM, independent movement and visibility, separate HUD canvas, add/remove/edit/lock and persistence, group movement, area position persistence, reload with floating areas.\n");
        } catch(Exception ex) {
            File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"ui-test-results.txt"),"FAIL: "+ex);
        } finally {
            watcher?.Dispose(); watcher=null;
            // Avoid persisting a temporary test path.
            filePath=System.IO.Path.Combine(AppContext.BaseDirectory,"current 4x7.vil");
            Close(); File.Delete(temp);
        }
    }
    static readonly Dictionary<string,SolidColorBrush> brushes=new();
    // Brushes are created once and frozen, so repeated Paint() calls reuse the same instances.
    static SolidColorBrush Brush(string color) {
        if(!brushes.TryGetValue(color,out var brush)){brush=new((Color)ColorConverter.ConvertFromString(color));brush.Freeze();brushes[color]=brush;}
        return brush;
    }
    static bool SameMatrix(bool[,]? a,bool[,]? b) {
        if(a==null || b==null)return a==b;
        if(a.GetLength(0)!=b.GetLength(0) || a.GetLength(1)!=b.GetLength(1))return false;
        for(int r=0;r<a.GetLength(0);r++)for(int c=0;c<a.GetLength(1);c++)if(a[r,c]!=b[r,c])return false;
        return true;
    }
    static Button Button(string text,Action action) {
        var b=new Button {Content=text,Background=Brush("#253247"),Foreground=Brush("#DFE8F6"),BorderThickness=new Thickness(0),Padding=new Thickness(10,5,10,5),Margin=new Thickness(3,0,0,0),Cursor=Cursors.Hand};
        b.Click+=(s,e)=>action(); return b;
    }
    void OpenFile() {
        var dialog=new OpenFileDialog {Filter="Vial layout (*.vil)|*.vil",FileName=filePath};
        if(dialog.ShowDialog()==true) try { Load(dialog.FileName); } catch(Exception ex) { MessageBox.Show(ex.Message,"Could not load layout"); }
    }
    void SetClickThrough(bool on) {
        clickThrough=on; Native.ClickThrough(hwnd,on);
        foreach(var area in areaWindows.Values)area.Lock(on);
        hudWindow?.SetEditing(!on);
        foreach(var control in controls) control.Visibility=on?Visibility.Hidden:Visibility.Visible;
        resizeGrip.Visibility=on?Visibility.Hidden:Visibility.Visible;
        title.Text=$"CORNE / LAYER {Highest(mask)}"+(on?" · LOCKED":"");SaveSettings();
        Paint();
    }
    static int Highest(uint state) { for(int i=31;i>=0;i--) if((state&(1u<<i))!=0) return i; return 0; }
    void Load(string path) {
        var loaded=new Layout(path);
        if(usage?.Uid!=loaded.Uid) {
            SaveUsage();
            try {wpm=new Wpm(loaded.Uid){Enabled=counting};}catch(Exception ex){wpm=null;status.Text="WPM statistics could not be loaded · "+ex.Message;}
            try {usage=new Usage(loaded.Uid){Enabled=counting};}catch(Exception ex){usage=null;status.Text="Usage file could not be loaded · "+ex.Message;}
        }
        filePath=System.IO.Path.GetFullPath(path); layout=loaded; keyboard.Layout=loaded;
        geometry=Geometry.Cached(loaded.Uid);
        mask&=(1u<<Math.Min(layout.Layers,31))-1; if(mask==0) mask=1;
        tracker.Reset(mask,preserveHeld:true);
        fileText.Text=System.IO.Path.GetFileName(filePath)+" · watching for saved changes"; fileText.ToolTip=filePath;
        watcher?.Dispose();
        watcher=new FileSystemWatcher(System.IO.Path.GetDirectoryName(filePath)!,System.IO.Path.GetFileName(filePath)) {NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.FileName|NotifyFilters.Size};
        FileSystemEventHandler changed=(s,e)=>Dispatcher.BeginInvoke(()=>reloadDue=DateTime.UtcNow.AddMilliseconds(350));
        watcher.Changed+=changed; watcher.Created+=changed; watcher.Renamed+=(s,e)=>Dispatcher.BeginInvoke(()=>reloadDue=DateTime.UtcNow.AddMilliseconds(350)); watcher.EnableRaisingEvents=true;
        layerButtons.Children.Clear();
        for(int i=0;i<layout.Layers;i++) {
            int layer=i;
            var button=Button($"Layer {i}",()=>{mask=1u|(1u<<layer); tracker.Reset(mask,preserveHeld:true); RefreshLabels();});
            button.ToolTip="Select the layer already active on the keyboard. This never changes the keyboard.";
            layerButtons.Children.Add(button);
        }
        BuildBoard(); RefreshLabels();
        BuildTrayMenu();
    }
    void BuildBoard() {
        if(layout==null) return;
        board.Children.Clear(); cells.Clear(); labels.Clear(); encoderLabels.Clear();
        if(geometry!=null) {
            const double unit=52;
            Rect bounds=geometry.Bounds();
            board.Width=bounds.Width*unit; board.Height=bounds.Height*unit;
            foreach(var physicalKey in geometry.Keys) {
                var text=new TextBlock{FontSize=11,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2)};
                var key=new Border{Child=text,Width=physicalKey.Width*unit-4,Height=physicalKey.Height*unit-4,CornerRadius=new CornerRadius(physicalKey.Encoder>=0?30:5),Background=Brush("#202C3E"),BorderBrush=Brush("#35445B"),BorderThickness=new Thickness(1)};
                var origin=Geometry.Rotate(physicalKey,physicalKey.X+2/unit,physicalKey.Y+2/unit);
                Canvas.SetLeft(key,(origin.X-bounds.Left)*unit);Canvas.SetTop(key,(origin.Y-bounds.Top)*unit);
                key.RenderTransform=new RotateTransform(physicalKey.Angle);
                if(physicalKey.Encoder>=0) {
                    encoderLabels[(physicalKey.Encoder,physicalKey.Direction)]=text;
                } else {
                    int row=physicalKey.Row,col=physicalKey.Col;
                    if(row<0 || col<0 || row>=layout.Rows || col>=layout.Cols || layout.Keys[0][row][col]=="-1") continue;
                    cells[(row,col)]=key; labels[(row,col)]=text;
                }
                board.Children.Add(key);
            }
            GroupBoard();return;
        }
        int half=(layout.Rows+1)/2;
        board.Width=(layout.Cols*2+1)*52; board.Height=half*48;
        // .vil files describe matrix positions, not physical geometry. Split the matrix
        // into equal halves while preserving every row/column and absent (-1) slot.
        for(int r=0;r<layout.Rows;r++) for(int c=0;c<layout.Cols;c++) {
            if(layout.Keys[0][r][c]=="-1") continue;
            var text=new TextBlock{FontSize=11,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2)};
            var key=new Border{Child=text,Width=48,Height=44,CornerRadius=new CornerRadius(7),Background=Brush("#202C3E"),BorderBrush=Brush("#35445B"),BorderThickness=new Thickness(1)};
            Canvas.SetTop(key,(r%half)*48+2); Canvas.SetLeft(key,(r<half?c:layout.Cols+1+c)*52+2);
            cells[(r,c)]=key; labels[(r,c)]=text; board.Children.Add(key);
        }
        GroupBoard();
    }
    void GroupBoard() {
        if(layout==null)return;
        areaCanvases.Clear();
        int half=(layout.Rows+1)/2;
        var positions=cells.ToDictionary(p=>p.Value,p=>p.Key);
        var encoderPositions=encoderLabels.ToDictionary(p=>(Border)p.Value.Parent,p=>p.Key);
        var groups=new Dictionary<string,List<Border>>();
        foreach(var key in board.Children.OfType<Border>().ToArray()) {
            string id;
            if(positions.TryGetValue(key,out var pos))id=(pos.Item1<half?"Left ":"Right ")+(pos.Item1%half==half-1?"thumbs":"keys");
            else if(encoderPositions.TryGetValue(key,out var encoder))id=encoder.Item1==0?"Left encoder":encoder.Item1==1?"Right encoder":$"Encoder {encoder.Item1}";
            else continue;
            if(!groups.ContainsKey(id))groups[id]=new();groups[id].Add(key);
        }
        foreach(var (id,keys) in groups) {
            Rect bounds=Rect.Empty;
            foreach(var key in keys) {
                var box=key.RenderTransform.TransformBounds(new Rect(0,0,key.Width,key.Height));box.Offset(Canvas.GetLeft(key),Canvas.GetTop(key));bounds.Union(box);
            }
            var canvas=new Canvas{Width=bounds.Width,Height=bounds.Height};
            Canvas.SetLeft(canvas,bounds.Left);Canvas.SetTop(canvas,bounds.Top);
            foreach(var key in keys) {board.Children.Remove(key);Canvas.SetLeft(key,Canvas.GetLeft(key)-bounds.Left);Canvas.SetTop(key,Canvas.GetTop(key)-bounds.Top);canvas.Children.Add(key);}
            board.Children.Add(canvas);areaCanvases[id]=canvas;
        }
        if(layerBadge.Parent is Border oldBadge)oldBadge.Child=null;
        var badge=new Border{Width=104,Height=30,CornerRadius=new CornerRadius(6),Background=Brush("#253247"),BorderBrush=Brush("#65E1C2"),BorderThickness=new Thickness(1),Child=layerBadge};
        var hud=new Canvas{Width=104,Height=30};hud.Children.Add(badge);
        Canvas.SetLeft(hud,(board.Width-104)/2);Canvas.SetTop(hud,-32);
        board.Children.Add(hud);areaCanvases["Layer badge"]=hud;
        if(wpmBadge.Parent is Border oldWpm)oldWpm.Child=null;
        var wpmCell=new Border{Width=160,Height=42,CornerRadius=new CornerRadius(6),Background=Brush("#253247"),BorderBrush=Brush("#35445B"),BorderThickness=new Thickness(1),Child=wpmBadge,ToolTip="Estimated WPM · 5 typing keys = 1 word · idle gaps of 5 seconds excluded · average saved across sessions"};
        var wpmCanvas=new Canvas{Width=160,Height=42};wpmCanvas.Children.Add(wpmCell);
        Canvas.SetLeft(wpmCanvas,(board.Width-160)/2);Canvas.SetTop(wpmCanvas,-80);
        board.Children.Add(wpmCanvas);areaCanvases["WPM counter"]=wpmCanvas;RefreshWpm();
        if(floatingReady){UpdateLayout();CreateAreaWindows();}
    }
    void RefreshLabels() {
        if(layout==null) return;
        title.Text=$"CORNE / LAYER {Highest(mask)}"+(clickThrough?" · LOCKED":"");
        if(tray!=null)tray.Text=$"Corne · Layer {Highest(mask)} · {(verified?"verified":"inferred")}";
        foreach(var (pos,text) in labels) {
            string k=layout.Resolve(mask,pos.Item1,pos.Item2);
            text.Text=layout.Label(k); cells[pos].ToolTip=$"Matrix {pos.Item1},{pos.Item2} · {k}";
        }
        int active=Math.Min(Highest(mask),layout.Layers-1);
        if(layout.Root.TryGetProperty("encoder_layout",out var all) && active<all.GetArrayLength()) {
            var parts=new List<string>(); int index=0;
            foreach(var encoder in all[active].EnumerateArray()) {
                var codes=encoder.EnumerateArray().Select(x=>x.ToString()).ToArray();
                for(int d=0;d<codes.Length;d++) if(codes[d]=="KC_TRNS") {
                    for(int l=active-1;l>=0;l--) if((mask&(1u<<l))!=0 && all[l][index][d].ToString()!="KC_TRNS") {codes[d]=all[l][index][d].ToString();break;}
                }
                for(int d=0;d<codes.Length;d++) if(encoderLabels.TryGetValue((index,d),out var encoderLabel)) encoderLabel.Text=(d==0?"↶ ":"↷ ")+Layout.Short(codes[d]);
                parts.Add($"Knob {++index}: {string.Join(" / ",codes.Select(Layout.Short))}");
            }
            encoders.Text=string.Join("     ·     ",parts);
        }
        Paint();
    }
    bool[,]? matrix;
    // State as of the last Paint(); OnFrame skips repainting when nothing it draws has changed.
    bool[,]? paintedMatrix;
    bool paintedPhysical,paintedVerified,paintQueued;
    void RequestPaint() {
        if(paintQueued)return;
        paintQueued=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(()=>{paintQueued=false;Paint();}));
    }
    void OnFrame(KeyboardFrame f) {
        if(layout==null || f.Pressed.GetLength(0)!=layout.Rows || f.Pressed.GetLength(1)!=layout.Cols) return;
        physical=f.Physical; verified=f.Layers!=null; connection=f.Status; matrix=f.Pressed;
        uint before=mask;
        if(f.Layers.HasValue) { mask=f.Layers.Value; tracker.Reset(mask); }
        else if(physical) {tracker.Update(layout,f.Pressed); mask=tracker.Mask;}
        bool shortcut=downKeys.Any(k=>k is 17 or 18 or 91 or 92 or 162 or 163 or 164 or 165);
        if(physical){usage?.Observe(f.Pressed,Highest(mask),layout,shortcut,activeMask:mask);wpm?.Observe(f.Pressed,layout,mask,shortcut);}
        else{usage?.Disconnect();wpm?.Disconnect();}
        // Only write the status text and colour when they differ from what is shown.
        var tint=Brush(verified?"#71DDC0":physical?"#EAC77C":"#ACB8CB");
        if(status.Text!=connection) status.Text=connection;
        if(status.Foreground!=tint) status.Foreground=tint;
        if(mask!=before) RefreshLabels();
        else if(physical!=paintedPhysical || verified!=paintedVerified || !SameMatrix(matrix,paintedMatrix)) Paint();
    }
    void RefreshWpm() {
        wpmBadge.Text=$"{wpm?.Current()??0:0} WPM\nAvg {wpm?.Average??0:0.0}";
    }
    void Paint() {
        if(layout==null) return;
        layerBadge.Text=$"LAYER {Highest(mask)}";
        layerBadge.ToolTip=verified?"Keyboard-verified layer":"Inferred layer · sync using the tray if needed";
        int? scope=heatmapCurrentLayer?Highest(mask):null;
        bool shifted=downKeys.Any(k=>k is 16 or 160 or 161);
        // Per-position stats are only needed for the heatmap and for the tooltips shown with the controls.
        var counts=new Dictionary<(int row,int col),long>();
        var corrections=new Dictionary<(int row,int col),long>();
        var eligible=new Dictionary<(int row,int col),long>();
        if(usage!=null && (heatmap || !clickThrough)) {
            counts=usage.Totals("counts",scope); corrections=usage.Totals("corrections",scope); eligible=usage.Totals("eligible",scope);
        }
        long maximum=heatmap && usage!=null?cells.Keys.Select(p=>counts.GetValueOrDefault(p)).DefaultIfEmpty(0).Max():0;
        foreach(var (pos,key) in cells) {
            bool pressed=physical && matrix!=null && matrix[pos.Item1,pos.Item2];
            if(!physical) {
                string code=layout.Resolve(mask,pos.Item1,pos.Item2);
                // Output events cannot identify a physical macro, layer, or duplicate key.
                int vk=Native.Vk(code); pressed=vk!=0 && downKeys.Contains(vk);
            }
            long count=counts.GetValueOrDefault(pos);
            var background=Brush("#202C3E");
            long evaluated=eligible.GetValueOrDefault(pos),corrected=corrections.GetValueOrDefault(pos);
            double rate=evaluated>0?(double)corrected/evaluated:0;
            if(heatmap && (correctionMap?corrected>0:count>0) && maximum>0) {
                // Square-root scaling keeps moderately used keys visible beside hot keys.
                double intensity=correctionMap?Math.Min(1,rate/0.20):Math.Sqrt((double)count/maximum);
                var heat=new SolidColorBrush(Color.FromRgb((byte)(42+200*intensity),(byte)(75+62*intensity),(byte)(110-42*intensity)));
                heat.Freeze(); background=heat;
            }
            key.Background=pressed?Brush("#65E1C2"):background;
            key.BorderBrush=Brush(pressed?"#BAFFEB":"#35445B");
            labels[pos].Foreground=Brush(pressed?"#0B2823":"#E7EDF7");
            string assignment=layout.Resolve(mask,pos.Item1,pos.Item2);
            string? shiftedLabel=Layout.ShiftSymbol(assignment);
            string legend=shiftedLabel!=null && shifted?shiftedLabel:layout.Label(assignment)+(shiftLegends && shiftedLabel!=null?$" / {shiftedLabel}":"");
            labels[pos].Text=legend+(heatmap?correctionMap?evaluated>0?$"\n{rate:P0}":"\n—":$"\n{count:N0}":"");
            if(!clickThrough) key.ToolTip=$"{assignment} · Matrix {pos.Item1},{pos.Item2} · {count:N0} presses · {corrected}/{evaluated} possible corrections ({rate:P1})"+(heatmapCurrentLayer?" on current layer":" across all layers");
        }
        paintedMatrix=matrix==null?null:(bool[,])matrix.Clone(); paintedPhysical=physical; paintedVerified=verified;
    }
}
