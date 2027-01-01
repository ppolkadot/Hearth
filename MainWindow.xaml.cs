using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Hearth;

public partial class MainWindow : Window
{
    // Only the selected scene stays. The others look the same when they are made again.
    readonly Scene?[] scenes=new Scene?[2];
    Torii? gate;
    Yamada? portrait;
    Noel? room;
    Autumn? garden;
    internal Artwork? Local=>choice==4?room:choice==5?garden:null;
    // In the order of Scenes.Ids.
    internal readonly Button[] SceneButtons;
    readonly Stopwatch watch=Stopwatch.StartNew();
    internal readonly DispatcherTimer timer=new();
    internal readonly WindowEvents events;
    internal readonly Image image=new(){Stretch=Stretch.Fill};
    internal readonly Pauses pauses=new(!Host.Isolated||Host.Software);
    internal NativeBackend native=new(Host.Software?null:DirectCompositionSurface.Open);
    internal Func<nint,nint,RectI,int,bool> move=(h,after,r,flags)=>SetWindowPos(h,after,r.left,r.top,r.right,r.bottom,flags);
    internal Func<nint,RectI?> where=h=>GetWindowRect(h,out var r)?r:null;
    internal Func<nint> foreground=GetForegroundWindow;
    internal Func<nint,int?> refresh=Display.Hz;
    internal Func<nint,RectI?> workArea=Display.WorkArea;
    internal Window? overlay;
    int choice;
    readonly FrameClock clock=new();
    // Saved scene that could not open, or that only another build knows. It stays in settings until the user picks another one.
    int? keptScene;
    // True until someone chooses that value. Until then each scene brings its own.
    bool opacityFollows,fpsFollows,settingValues,alwaysMove;
    readonly bool verify=Environment.GetCommandLineArgs().Contains("--verify");
    internal FrameLog? log=Environment.GetCommandLineArgs().Contains("--measure")?new(Host.Data):null;
    bool targetCovered;
    // A window that the overlay cannot go behind lies over Codex, see PutAbove.
    bool blocked;
    public MainWindow()
    {
        InitializeComponent();
        (wide,tall)=(Width,Height);
        events=new(Dispatcher,Follow,TrackSoon);
        if(log!=null){
            native.Report=text=>log.Note(watch.Elapsed.TotalSeconds,$"{text}, scene {choice}, overlay {bounds.right}x{bounds.bottom} at {bounds.left},{bounds.top}");
        }
        SceneButtons=[Fire,Snow,Gate,Portrait,Room,Garden];
        // These scenes use a picture that only this PC has.
        foreach(var (button,picture) in new[]{(Portrait,Yamada.Source),(Room,Noel.Source),(Garden,Autumn.Source)}){
            button.IsEnabled=File.Exists(picture);
            if(!button.IsEnabled)button.Visibility=Visibility.Collapsed;
        }
        var saved=Settings.Load(Host.Data);
        opacityFollows=fpsFollows=saved==null;
        alwaysMove=saved?.AlwaysMove??Settings.LoadAlwaysMove(Host.Data);
        if(saved!=null){Strength.Value=saved.Opacity;Speed.Value=saved.Fps;}
        Motion.IsChecked=!alwaysMove;
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);

        int wanted=saved?.Scene??0;
        if(saved?.Known==false||!SceneButtons[wanted].IsEnabled||!SelectScene(wanted)){keptScene=wanted;SelectScene(0);}
        if(saved!=null){opacityFollows=!saved.OpacityChosen;fpsFollows=!saved.FpsChosen;}
        // An update can bring new values. A scene that could not open keeps its own until it does.
        if(keptScene==null)UseSceneDefaults();
        tidy.Tick+=(_,_)=>{tidy.Stop();GC.Collect(GC.MaxGeneration,GCCollectionMode.Aggressive,true,true);};
        timer.Tick+=(_,_)=>Track();
        Strength.ValueChanged+=SliderMoved;
        Speed.ValueChanged+=SliderMoved;
        Motion.Checked+=(_,_)=>MotionChanged();
        Motion.Unchecked+=(_,_)=>MotionChanged();
        StateChanged+=(_,_)=>{FitDisplay(false);UpdateRendering();};
        LocationChanged+=(_,_)=>FitDisplay(false);
        SourceInitialized+=(_,_)=>{
            FitDisplay(true);
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(DisplayChanged);
        };
        IsVisibleChanged+=(_,_)=>UpdateRendering();
        pauses.Changed+=()=>Dispatcher.InvokeAsync(Refresh);
        pauses.Start();
        log?.Note(0,Started());
        if(!verify)_ = Task.Run(()=>new ControlServer(Host.Pipe,Dispatcher,ControlScene,Close).Run(stopping.Token));
        Closed+=(_,_)=>{
            stopping.Cancel();pauses.Dispose();Disable();tidy.Stop();
            SaveSettings();
            log?.Save();
        };
        if(verify)ContentRendered+=Verify;
        else if(Environment.GetCommandLineArgs().Contains("--yamada"))Loaded+=(_,_)=>Live(true,true);
        else if(Environment.GetCommandLineArgs().Contains("--torii"))Loaded+=(_,_)=>Live(true);
        else if(Environment.GetCommandLineArgs().Contains("--apply"))Loaded+=(_,_)=>Apply(this,new());
    }
    readonly double wide,tall;
    /// <summary>The width of the page next to a scroll bar in a window of full width. The names of the scenes need that much.</summary>
    const double PageWidth=505;
    // A display changed since the window was last put into view.
    bool moved;
    /// <summary>
    /// Keeps the controller as large as its display allows. What does not fit can be scrolled to.
    /// After a change of the display it also moves back into view. Otherwise its place is up to the user.
    /// </summary>
    internal void FitDisplay(bool changed){
        moved|=changed;
        // A minimized window has no place. It comes here again when it returns.
        if(WindowState==WindowState.Minimized||PresentationSource.FromVisual(this)==null)return;
        if(workArea(new WindowInteropHelper(this).Handle) is not { } work)return;
        var dpi=VisualTreeHelper.GetDpi(this);
        var (width,left)=Display.Fit(wide,Left,work.left,work.right,dpi.DpiScaleX);
        var (height,top)=Display.Fit(tall,Top,work.top,work.bottom,dpi.DpiScaleY);
        bool place=moved;
        moved=false;
        Narrow(width<wide);
        if(Math.Abs(Width-width)>.5)Width=width;
        if(Math.Abs(Height-height)>.5)Height=height;
        if(place&&Math.Abs(Left-left)>.5)Left=left;
        if(place&&Math.Abs(Top-top)>.5)Top=top;
    }
    /// <summary>On a display that is not wide enough, the page keeps its layout and can be scrolled sideways. Otherwise it follows the window.</summary>
    internal void Narrow(bool on){
        View.HorizontalScrollBarVisibility=on?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
        Page.Width=on?PageWidth:double.NaN;
    }
    protected override void OnDpiChanged(DpiScale before,DpiScale after){base.OnDpiChanged(before,after);FitDisplay(true);}
    nint DisplayChanged(nint hwnd,int message,nint what,nint more,ref bool handled){
        // WM_DISPLAYCHANGE, and WM_SETTINGCHANGE with SPI_SETWORKAREA. Windows can still be busy with it, so look afterwards.
        if(message==0x7E||message==0x1A&&what==0x2F)Dispatcher.InvokeAsync(()=>FitDisplay(true));
        return 0;
    }
    /// <summary>The first line of surface.log. It tells what is really in force, not what was asked for.</summary>
    string Started()=>"started"+(!Host.Software?"":RenderOptions.ProcessRenderMode==RenderMode.SoftwareOnly?" with --software":" with --software, but WPF can use the graphics card")
        +(pauses.Watching?"":", does not watch lock and display");
    /// <summary>
    /// Opening or closing a scene leaves up to 40 MB behind: decoded pictures, tables for the GPU, the scene before.
    /// Afterwards Hearth allocates so little that the garbage collector would not look for hours.
    /// </summary>
    internal readonly DispatcherTimer tidy=new(){Interval=TimeSpan.FromSeconds(2)};
    void TidySoon(){tidy.Stop();tidy.Start();}
    void SaveSettings(){
        if(verify)return;
        new Settings(keptScene??choice,(int)Math.Round(Strength.Value),(int)Math.Round(Speed.Value),alwaysMove,!opacityFollows,!fpsFollows).Save(Host.Data);
    }
    void SliderMoved(object sender,RoutedPropertyChangedEventArgs<double> e){
        // The caller draws once the scene and its values are complete.
        if(settingValues)return;
        if(sender==Speed)fpsFollows=false;else opacityFollows=false;
        Shade();
        UpdateRendering();
    }
    void MotionChanged(){alwaysMove=Motion.IsChecked!=true;Refresh();}
    System.Threading.EventWaitHandle? liveMarker;
    int markedChoice=-1;
    void MarkLive(bool on){
        if(markedChoice!=choice){liveMarker?.Dispose();liveMarker=null;markedChoice=choice;}
        if(on)liveMarker??=new System.Threading.EventWaitHandle(true,System.Threading.EventResetMode.ManualReset,Host.Event(new[]{"Hearth","Alpine","Yukimi","Yamada","Noel","Autumn"}[choice]+"Active"));
        else{liveMarker?.Dispose();liveMarker=null;}
    }
    public void Live(bool on,bool yamada=false){
        if(!on){Restore(this,new());return;}
        if(!SelectScene(yamada?3:2))return;
        keptScene=null;
        Apply(this,new());
    }
    void PickScene(object sender,RoutedEventArgs e){
        if(!SelectScene(Array.IndexOf(SceneButtons,sender)))return;
        keptScene=null;
        Refresh();
    }
    void UseSceneDefaults()=>SetValues(opacityFollows?Scenes.Defaults[choice].opacity:null,fpsFollows?Scenes.Defaults[choice].fps:null);
    /// <summary>Moves the sliders. The caller draws afterwards, see Refresh.</summary>
    void SetValues(int? opacity,int? fps){
        settingValues=true;
        Strength.Value=opacity??Strength.Value;
        Speed.Value=fps??Speed.Value;
        settingValues=false;
    }
    /// <summary>Gives the overlay its opacity while WPF draws. Hearth and Alpine Dusk have it in their picture.</summary>
    void Shade(){
        image.Opacity=choice<2?1:Strength.Value/100;
        if(choice<2&&image.Source!=null)scenes[choice]!.Cover((int)Math.Round(Strength.Value));
    }
    /// <summary>The edge mask while WPF draws, null for none. The shapes are the same as in Surface.cpp. Hearth and Alpine Dusk have theirs in their picture.</summary>
    internal static GradientBrush? Mask(int scene){
        if(scene is 0 or 1 or 5)return null;
        // The room of Noel keeps most of its strength in the middle.
        if(scene==4)return new RadialGradientBrush{
            RadiusX=.41,RadiusY=.59,GradientStops={
                new GradientStop(Color.FromArgb(164,0,0,0),0),
                new GradientStop(Color.FromArgb(168,0,0,0),.53),
                new GradientStop(Colors.Black,1)}};
        if(scene!=3)return new RadialGradientBrush{
            RadiusX=.41,RadiusY=.59,GradientStops={
                new GradientStop(Colors.Transparent,0),
                new GradientStop(Color.FromArgb(12,0,0,0),.53),
                new GradientStop(Colors.Black,1)}};
        var mask=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(1,0)};
        for(int i=0;i<=12;i++){
            double edge=i/12.0;
            mask.GradientStops.Add(new(Color.FromArgb((byte)(32+223*edge*edge*(3-2*edge)),0,0,0),.44+.27*edge));
        }
        return mask;
    }
    /// <summary>Where the picture goes in the window while WPF draws, like Surface::place: a scale around a point given in parts of the window.</summary>
    internal static (Point origin,double x,double y) Placement(int scene,int width,int height){
        if(scene==2)return (new(1,.5),Zoom(width,height),1);
        if(scene<4)return (default,1,1);
        // These pictures cover the window and keep their proportions. Autumn bleeds by one pixel and keeps its roof in the frame.
        int bleed=scene==5?2:0;
        double scale=Math.Max((width+bleed)/1280.0,(height+bleed)/720.0);
        return (scene==5?new(.43,.22):new(.57,.39),1280*scale/width,720*scale/height);
    }
    /// <summary>Switches scenes only after the new one is ready to draw.</summary>
    bool SelectScene(int index){
        if(index>=3){
            try{
                if(index==3)portrait??=new();
                else if(index==4)room??=new();
                else garden??=new();
            }catch(Exception ex) when(Artwork.Unreadable(ex)){
                Say(index==3?"Cannot open the local Yamada portrait.":index==4?"Cannot open the local Noel artwork.":"Cannot open the autumn courtyard.");return false;
            }
        }
        else if(index==2)gate??=new();
        else scenes[index]??=new(index==1);
        ReleaseSurface();
        last=default;previews.Reset();previewPending=previewBehind=false;
        DrawSoon();
        choice=index;
        for(int i=0;i<scenes.Length;i++)if(i!=choice)scenes[i]=null;
        if(choice!=2)gate=null;
        if(choice!=3)portrait=null;
        if(choice!=4)room=null;
        if(choice!=5)garden=null;
        TidySoon();
        UseSceneDefaults();
        if(!verify)MarkLive(overlay!=null);
        RenderOptions.SetBitmapScalingMode(Art,choice>=2?BitmapScalingMode.HighQuality:BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetBitmapScalingMode(image,choice>=2?BitmapScalingMode.Linear:BitmapScalingMode.NearestNeighbor);
        image.OpacityMask=Mask(choice);
        // The first frame that WPF has to show brings its picture along, see ShowPicture.
        Art.Source=image.Source=null;
        Shade();
        var idle=Color.FromRgb(48,46,53);
        foreach(var (button,scene,color) in new[]{(Fire,0,Color.FromRgb(135,64,39)),(Snow,1,Color.FromRgb(60,81,126)),
            (Gate,2,Color.FromRgb(146,61,41)),(Portrait,3,Color.FromRgb(152,59,67)),(Room,4,Color.FromRgb(147,85,42)),(Garden,5,Color.FromRgb(158,70,38))}){
            button.Background=new SolidColorBrush(choice==scene?color:idle);
            System.Windows.Automation.AutomationProperties.SetItemStatus(button,choice==scene?"Selected":"");
        }
        return true;
    }
    static string Palette(int index){
        if(index==5)return "codex-theme-v1:"+JsonSerializer.Serialize(new{
            variant="dark",codeThemeId="everforest",theme=new{accent="#FFA668",accentSource="custom",contrast=60,
            fonts=new{ui=(string?)null,code=(string?)null},ink="#FFF3DE",opaqueWindows=true,
            semanticColors=new{diffAdded="#BCCF91",diffRemoved="#FF8063",skill="#EAC181"},surface="#161B19"}});
        if(index==4)return "codex-theme-v1:"+JsonSerializer.Serialize(new{
            variant="dark",codeThemeId="gruvbox",theme=new{accent="#FFB96D",accentSource="custom",contrast=59,
            fonts=new{ui=(string?)null,code=(string?)null},ink="#FFF1DC",opaqueWindows=true,
            semanticColors=new{diffAdded="#A6D49E",diffRemoved="#FF8B7C",skill="#ACBFFF"},surface="#1C1317"}});
        if(index==3)return "codex-theme-v1:"+JsonSerializer.Serialize(new{
            variant="dark",codeThemeId="rose-pine",theme=new{accent="#EB7070",accentSource="custom",contrast=56,
            fonts=new{ui=(string?)null,code=(string?)null},ink="#FFF0E4",opaqueWindows=true,
            semanticColors=new{diffAdded="#AACBB0",diffRemoved="#FF928A",skill="#E1BC99"},surface="#1B1114"}});
        if(index==2)return "codex-theme-v1:"+JsonSerializer.Serialize(new{
            variant="dark",codeThemeId="tokyo-night",theme=new{accent="#FF896E",accentSource="custom",contrast=58,
            fonts=new{ui=(string?)null,code=(string?)null},ink="#EDF4F8",opaqueWindows=true,
            semanticColors=new{diffAdded="#87D5BE",diffRemoved="#F397AE",skill="#A6D5F5"},surface="#101C2B"}});
        bool warm=index==0;
        return "codex-theme-v1:"+JsonSerializer.Serialize(new{
            variant="dark",codeThemeId=warm?"gruvbox":"tokyo-night",
            theme=new{accent=warm?"#FFBA75":"#9BC5FF",accentSource="custom",contrast=53,
                fonts=new{ui=(string?)null,code=(string?)null,content=(string?)null},
                ink=warm?"#FCE8D3":"#E5EEFF",opaqueWindows=true,
                semanticColors=new{diffAdded="#7ED6A9",diffRemoved="#FF847C",skill="#D5A4FF"},
                surface=warm?"#21191D":"#131B31"}});
    }
    void Copy(object sender,RoutedEventArgs e){
        try{
            Clipboard.SetText(Palette(choice));
            Say("Palette copied. In Codex, open Settings › Appearance › Dark theme › Import. Save your old palette first if customized.");
        }catch(COMException){Say("Clipboard busy. Try copying again.");}
    }
    /// <summary>Creates the overlay window. It stays hidden until a Codex window is available.</summary>
    bool Enable(){
        native.Reset();nextShow=0;
        if(overlay==null){
            overlay=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,ShowInTaskbar=false,ShowActivated=false,Topmost=false,Content=image,Width=1,Height=1};
            var h=new WindowInteropHelper(overlay).EnsureHandle();
            SetWindowLong(h,-20,GetWindowLong(h,-20)|0x080000a0);
            if((GetWindowLong(h,-20)&0x08000020)!=0x08000020){
                overlay.Content=null;overlay.Close();overlay=null;Say("Windows could not enable click-through. Overlay disabled.");return false;
            }
        }
        if(!verify)MarkLive(true);
        ApplyButton.Content="Applied";
        Refresh();
        // Stay open when there is nothing to show yet, so the user can read why.
        if(!verify&&IsVisible&&Available(tracked))WindowState=WindowState.Minimized;
        return true;
    }
    void Disable(){
        ReleaseSurface();
        events.Dispose();
        if(overlay!=null){overlay.Content=null;overlay.Close();overlay=null;}
        MarkLive(false);
        shownState="";
        TidySoon();
        ApplyButton.Content="Apply to Codex";
        Refresh();
    }
    void Apply(object sender,RoutedEventArgs e)=>Enable();
    void Restore(object sender,RoutedEventArgs e){
        Disable();
        Say("Overlay removed. To undo an imported palette, select your previous theme in Codex settings.");
    }
    /// <summary>Shows a status line. WPF announces a live region only when told that it changed.</summary>
    void Say(string text){
        Status.Text=text;
        System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(Status)?
            .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }
    static bool Matches(nint handle){
        GetWindowThreadProcessId(handle,out uint id);
        if(Host.Isolated)return id!=0&&id==Host.TestTarget;
        var process=OpenProcess(0x1000,false,id);
        if(process==0)return false;
        try{
            var name=new System.Text.StringBuilder(1024);
            int size=name.Capacity;
            if(!QueryFullProcessImageName(process,0,name,ref size))return false;
            var path=name.ToString();
            return path.Contains(@"\WindowsApps\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)
                &&path.EndsWith(@"\app\ChatGPT.exe",StringComparison.OrdinalIgnoreCase);
        }finally{CloseHandle(process);}
    }
    nint tracked, checkedHandle;
    double checkAt, scanAt;
    static bool Available(nint hwnd){
        if(hwnd==0||!IsWindowVisible(hwnd)||IsIconic(hwnd))return false;
        if(DwmGetWindowAttribute(hwnd,14,out int cloaked,4)==0&&cloaked!=0)return false;
        return GetClientRect(hwnd,out var rect)&&rect.right>0&&rect.bottom>0;
    }
    /// <summary>The front one of the main Codex windows, which is the one used most recently.</summary>
    static nint FindCodex(){
        var windows=new List<CodexWindow>();
        for(nint h=GetTopWindow(0);h!=0;h=GetWindow(h,2))if(IsCodex(h))windows.Add(Describe(h));
        return RenderGate.MainWindow(windows);
    }
    /// <summary>Counts the size that a maximized window returns to. Otherwise a maximized window would make every other main window look like a chat.</summary>
    static CodexWindow Describe(nint h){
        var place=new Restored{Size=Marshal.SizeOf<Restored>()};
        var r=GetWindowPlacement(h,ref place)?ClientRect(place.Normal):default;
        return new(h,StaysOnTop(h),(long)r.right*r.bottom);
    }
    /// <summary>Dialogs, tool windows and helpers of Codex do not count. The overlay stays on the main window behind them.</summary>
    static bool IsCodex(nint h)=>GetWindow(h,4)==0&&(GetWindowLong(h,-20)&0x80)==0&&CanMinimize(h)&&Available(h)&&Matches(h);
    /// <summary>
    /// True for a window with a minimize or maximize box. The small helpers and see-through layers of Codex have neither,
    /// and no owner or other style that tells them from the main window, which has no title bar either.
    /// </summary>
    static bool CanMinimize(nint h)=>(GetWindowLong(h,-16)&0x30000)!=0;
    string? Pause=>pauses.Current(alwaysMove);
    string State()=>overlay==null?"off":!Available(tracked)?"waiting":targetCovered||blocked?"covered":Pause!=null?"paused":Speed.Value<=0?"frozen":"live";
    string shownState="";
    void Refresh(){
        checkAt=scanAt=0;
        if(Away){timer.Stop();UpdateRendering();return;}
        Track();
        timer.IsEnabled=overlay!=null;
    }
    // Set by Hold.
    bool held;
    /// <summary>Nobody can see the overlay, or it must not move. Reports of Windows that come late do nothing then.</summary>
    bool Away=>held||pauses.Locked||pauses.DisplayOff;
    // For this long after an event, Track looks more often. A window that returns is not usable yet when Windows reports it.
    const double SettleSeconds=1;
    double settledAt;
    bool trackQueued;
    /// <summary>For every move of the Codex window. Does only what keeps the overlay in place. Everything else is up to Track.</summary>
    void Follow(){
        if(overlay==null||Away)return;
        // Shows and hides the overlay when Codex is minimized or returns. A covered window can wait for the next look.
        if(!overlay.IsVisible||!Available(tracked)){if(!targetCovered)TrackSoon();return;}
        // Another move can already have brought the overlay to the newest place.
        if(!ClientArea(tracked,out var r)||r.Equals(last))return;
        double began=watch.Elapsed.TotalSeconds;
        bool resized=r.right!=last.right||r.bottom!=last.bottom;
        bounds=r;
        // Where it is now, it would lie over something else. Track tries again.
        if(!Place(new WindowInteropHelper(overlay).Handle,r)){blocked=true;overlay.Hide();TrackSoon();}
        else if(resized){native.Place(r.right,r.bottom,Alpha);TrackSoon();}
        double ended=watch.Elapsed.TotalSeconds;
        settledAt=ended+SettleSeconds;
        log?.Tracking(began);log?.Tracked(ended);
    }
    /// <summary>For events that need more than a new place. Several of them need only one look.</summary>
    void TrackSoon(){
        if(trackQueued||overlay==null||Away)return;
        trackQueued=true;
        Dispatcher.InvokeAsync(()=>{
            trackQueued=false;
            if(overlay==null||Away)return;
            settledAt=watch.Elapsed.TotalSeconds+SettleSeconds;
            Track();
        });
    }
    // Windows of about the same size, both used while the overlay was on. Sizes can change later,
    // and then the smaller one must not lose the overlay for good.
    readonly HashSet<nint> equals=[];
    /// <summary>Whether the overlay leaves the window that it is on and goes to the active one.</summary>
    bool TakesOver(nint active){
        CodexWindow next=Describe(active),now=Describe(tracked);
        if(RenderGate.IsSide(next,now))return targetCovered||equals.Contains(active)&&equals.Contains(tracked);
        if(!RenderGate.IsSide(now,next)){
            equals.RemoveWhere(h=>!Matches(h));
            equals.Add(active);equals.Add(tracked);
        }
        return true;
    }
    /// <summary>Follows the Codex window. Runs only while the overlay is on.</summary>
    void Track(){
        log?.Tracking(watch.Elapsed.TotalSeconds);
        if(overlay!=null){
            double now=watch.Elapsed.TotalSeconds;
            nint active=foreground();
            if(active!=checkedHandle||now>=checkAt){
                checkedHandle=active;
                bool codex=active!=tracked&&IsCodex(active);
                if(Available(tracked)&&Matches(tracked)){
                    if(codex&&TakesOver(active))tracked=active;
                }else{
                    if(codex||now>=scanAt){
                        nint found=FindCodex();
                        // Keep a minimized window so its return is noticed quickly.
                        if(found!=0||!Matches(tracked))tracked=found;
                        scanAt=now+2;
                    }
                }
                checkAt=now+.5;
                if(native.Lost(now)){image.Visibility=Visibility.Visible;DrawSoon();}
                targetCovered=Available(tracked)&&IsFullyCovered(tracked,new WindowInteropHelper(overlay).Handle);
            }
            bool available=Available(tracked);
            if(available&&!targetCovered)Position(tracked);
            else{
                if(!available)targetCovered=false;
                blocked=false;
                if(overlay.IsVisible)overlay.Hide();
            }
            events.Follow(tracked);
            var wait=TimeSpan.FromMilliseconds(RenderGate.PollMilliseconds(available&&!targetCovered,now>=settledAt,events.Working));
            if(timer.Interval!=wait)timer.Interval=wait;
            Explain();
        }
        UpdateRendering();
        log?.Tracked(watch.Elapsed.TotalSeconds);
    }
    void Explain(){
        var state=State();
        if(state=="paused")state+=Pause;
        if(state==shownState)return;
        shownState=state;
        Say(state switch{
            "waiting"=>"Overlay ready. It appears when a Codex window is open. No Codex window found yet.",
            "pausedbattery-saver"=>"Showing a still image while battery saver is on. Clear the option above to keep moving.",
            "pausedreduced-motion"=>"Showing a still image because Windows animations are off. Clear the option above to keep moving.",
            _=>"Overlay enabled. Hearth follows the visible Codex window. Closing Hearth removes the overlay. The optional palette is separate."});
    }
    bool PreviewVisible=>IsVisible&&WindowState!=WindowState.Minimized;
    /// <summary>
    /// WPF keeps a graphics device of its own, about 20 MB here and 11 MB on the graphics card. It only needs one while it draws:
    /// for the controller, for Hearth and Alpine Dusk, and when the native surface does not work. Without one, these would take far more CPU time.
    /// </summary>
    void UpdateDevice(){
        bool needed=PreviewVisible||overlay?.IsVisible==true&&image.Visibility==Visibility.Visible;
        // The process as a whole is already set to software then, see App. This says it for each window as well.
        var mode=needed&&!Host.Software?RenderMode.Default:RenderMode.SoftwareOnly;
        foreach(var window in new[]{this,overlay})
            if(window!=null&&PresentationSource.FromVisual(window) is HwndSource{CompositionTarget:{} target}&&target.RenderMode!=mode)target.RenderMode=mode;
    }
    void UpdateRendering(){
        UpdateDevice();
        bool changed=clock.Set(Wish(),watch.Elapsed.TotalSeconds);
        SetRendering(Pause==null&&RenderGate.ShouldRenderFrame(PreviewVisible,overlay?.IsVisible==true,Available(tracked),targetCovered,(int)Speed.Value));
        if(PreviewVisible&&Art.Source==null)DrawSoon();
        if(rendering&&drawn==default)RenderFrame(true);
        // The pump still waits for the old time, so a new one takes over.
        if(rendering&&changed)Pump(++generation);
        DrawStill();
        if(titled!=(Speed.Value,clock.Rate,Wish(),State()))Tell();
    }
    (double requested,double active,Pace pace,string state) titled;
    string told="";
    /// <summary>Puts into the title what is true now. Numbers that nobody has measured yet are missing.</summary>
    void Tell(){
        titled=(Speed.Value,clock.Rate,Wish(),State());
        bool over=titled.pace.Overlay;
        var parts=new List<string>{$"Requested {titled.requested} fps",$"Active {titled.active} fps"};
        if(clock.Measured(watch.Elapsed.TotalSeconds) is { } measured){
            parts.Add($"Drawn {measured.drawn:F1} fps");
            if(titled.pace.Native&&over)parts.Add($"Submitted {measured.submitted:F1} fps");
        }
        if(over)parts.Add(Drawer.ToUpperInvariant());
        parts.Add("Overlay "+titled.state);
        if(over&&refresh(new WindowInteropHelper(overlay!).Handle) is { } hz)parts.Add($"Display {hz} Hz");
        told=string.Join(" | ",parts);
        Title="Hearth  •  "+told;
    }
    /// <summary>For a picture that is missing now. At a low frame rate, the next frame can be a second away.</summary>
    void DrawSoon(){drawn=default;clock.Soon();}
    [DllImport("kernel32",CharSet=CharSet.Unicode)]
    static extern Microsoft.Win32.SafeHandles.SafeWaitHandle CreateWaitableTimerEx(nint attributes,string? name,uint flags,uint access);
    [DllImport("kernel32")]
    static extern bool SetWaitableTimer(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,ref long due,int period,nint callback,nint state,bool resume);
    [DllImport("kernel32")]
    static extern uint WaitForSingleObject(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,uint timeout);
    void ReleaseSurface(){native.Close();image.Visibility=Visibility.Visible;}
    int generation;
    async void Pump(int id){
        // A high-resolution wait keeps the frame clock independent of focus and the Windows timer tick.
        using var alarm=CreateWaitableTimerEx(0,null,2,0x100002);
        while(rendering&&id==generation){
            RenderFrame();
            double began=watch.Elapsed.TotalSeconds,woke=0,delay=clock.Wait(began);
            if(alarm.IsInvalid)await Task.Delay(Math.Max(1,(int)Math.Round(delay*1000)));
            else await Task.Run(()=>{
                long due=-(long)(delay*10000000);
                if(SetWaitableTimer(alarm,ref due,0,0,0,false))WaitForSingleObject(alarm,50);
                else System.Threading.Thread.Sleep(Math.Max(1,(int)(delay*1000)));
                woke=watch.Elapsed.TotalSeconds;
            });
            if(rendering&&id==generation&&woke>0)log?.Woke(began+delay,woke);
        }
    }
    bool rendering;
    /// <summary>From Yamada on, C# needs far more time for a frame than the graphics card.</summary>
    Pace Wish(){
        bool over=overlay?.IsVisible==true;
        return new(Pace.Limit(Speed.Value,!fpsFollows,over,choice>2&&!native.DrawsScene),over,native.IsOpen,native.DrawsScene);
    }
    void SetRendering(bool active){
        if(active==rendering)return;
        rendering=active;
        if(active){
            clock.Start(Wish(),watch.Elapsed.TotalSeconds);
            log?.Start();
            Pump(++generation);
        }else{
            clock.Stop();
            generation++;
            // No later frame will fetch a copy that is still on its way, or bring the preview to the moment of the overlay.
            if(previewPending||previewBehind)drawn=default;
        }
    }
    /// <param name="forced">Something changed, so the frame cannot wait for the clock.</param>
    void RenderFrame(bool forced=false){
        double now=watch.Elapsed.TotalSeconds;
        clock.Set(Wish(),now);
        if(!clock.Due(now))return;
        bool direct=Draw(now);
        if(forced)LogForced(now);else log?.Frame(now,watch.Elapsed.TotalSeconds,choice,native);
        // The frame itself can change who draws: the first one asks the library, and after a failed one WPF goes on.
        clock.Set(Wish(),now);
        if(clock.Drawn(now,direct)){
            Tell();
            log?.Save(told);
        }
    }
    void LogForced(double began){
        if(!rendering)log?.Start();
        log?.Frame(began,watch.Elapsed.TotalSeconds,choice,native,true);
    }
    readonly record struct DrawnFrame(int Scene,int Width,int Height,int Alpha,bool Native,bool Overlay,bool Preview);
    DrawnFrame drawn;
    internal double sceneTime;
    // Client area of the tracked window: screen origin, then size.
    // The place that Hearth asked for last, and the one that Windows made of it.
    RectI bounds,last,placed;
    int Alpha=>Packed(choice,Strength.Value);
    /// <summary>The native renderer reads the opacity and the layout from one number, see Look in Surface.cpp.</summary>
    internal static int Packed(int scene,double opacity){
        int alpha=(int)(opacity*2.56);
        return scene==5?512+alpha:scene==4?256+alpha:scene==3?-alpha:alpha;
    }
    DrawnFrame Wanted()=>new(choice+1,bounds.right,bounds.bottom,Alpha,native.IsOpen,overlay?.IsVisible==true,PreviewVisible);
    /// <summary>
    /// While nothing moves, repeats the same moment once after its size, opacity, scene or backend changed.
    /// A change made while nobody can see the screen waits until it is back.
    /// </summary>
    void DrawStill(){
        if(rendering||pauses.Locked||pauses.DisplayOff||Wanted()==drawn||overlay?.IsVisible!=true&&!PreviewVisible)return;
        double began=watch.Elapsed.TotalSeconds;
        Draw(sceneTime);
        LogForced(began);
    }
    int[]? Compose(double time,bool toImage,double aspect){
        if(toImage)ShowPicture();
        if(choice>3)return Local!.Frame(time,toImage);
        if(choice==3)return portrait!.Frame(time,toImage,aspect);
        if(choice==2)return gate!.Frame(time,toImage);
        scenes[choice]!.Frame(time);
        Shade();
        return null;
    }
    /// <summary>Connects the picture of the scene. While the native surface draws and the controller is hidden, nobody needs one.</summary>
    void ShowPicture(){
        if(choice<2){image.Source=scenes[choice]!.Layer;Art.Source=scenes[choice]!.Image;}
        else Art.Source=image.Source??=choice switch{>3=>Local!.Image,3=>portrait!.Image,_=>gate!.Image};
    }
    /// <summary>The other way round, once the controller is hidden. Each picture takes 7 MB and a texture.</summary>
    void DropPicture(){
        if(image.Source==null&&Art.Source==null)return;
        Art.Source=image.Source=null;
        gate?.DropImage();portrait?.DropImage();Local?.DropImage();
        TidySoon();
    }
    // The preview is small and only shows how a scene looks. It must not slow down the overlay.
    readonly RateLimit previews=new(30);
    const double SlowFps=10;
    bool previewPending,previewBehind;
    bool PreviewDue(double now){
        bool due=PreviewVisible&&(!rendering||previews.Allows(now));
        previewBehind=PreviewVisible&&!due;
        return due;
    }
    /// <summary>
    /// The GPU draws every scene from Yukimi on by itself. The controller preview is a copy of its picture, because C# needs far more time for one.
    /// Only Yukimi, which is cheap, is drawn again.
    /// </summary>
    bool PresentNative(double time){
        double aspect=bounds.right/(double)bounds.bottom,now=watch.Elapsed.TotalSeconds;
        if(choice==2&&native.DrawsSnow(gate!)){
            int count=gate!.Arrange(time);
            if(!native.PresentSnow(gate.Placed,count,bounds.right,bounds.bottom,Alpha,now))return false;
            if(PreviewDue(now))Compose(time,true,aspect);
            if(!PreviewVisible&&gate.Rest())TidySoon();
            return true;
        }
        bool shown;
        if(choice==3&&native.DrawsPortrait(portrait!))shown=native.PresentPortrait(portrait!.FrameData(time,aspect),bounds.right,bounds.bottom,Alpha,now);
        else if(Local is { } art&&native.DrawsArt(choice,art))shown=native.PresentArt(art.Placed,art.Arrange(time),bounds.right,bounds.bottom,Alpha,now);
        else return native.Present(Compose(time,PreviewDue(now),aspect)!,bounds.right,bounds.bottom,Alpha,now);
        if(!shown)return false;
        bool due=PreviewDue(now),pending=previewPending&&PreviewVisible,alone=!PreviewVisible;
        if(due||pending){
            ShowPicture();
            // A still scene has no next frame that could fetch the copy. At a low rate, that frame would come late.
            bool wait=!rendering||Speed.Value<=SlowFps;
            int done=CopyPicture(wait);
            // That was the copy of the frame before. The one of this frame can start now.
            if(done>0&&pending&&due&&!wait)done=CopyPicture(false);
            previewPending=done==0;
            if(done<0)Compose(time,true,aspect);
            alone=done>0;
        }
        // The overlay and the preview both come from the GPU.
        if(alone&&(Local?.Rest()==true||portrait?.Rest()==true))TidySoon();
        return true;
    }
    /// <summary>Lets the GPU fill the picture of the scene. The parameter and the answer are those of IFrameSurface.Preview.</summary>
    int CopyPicture(bool wait){
        var picture=(WriteableBitmap)image.Source;
        picture.Lock();
        try{
            int done=native.Preview(picture.BackBuffer,picture.BackBufferStride,wait);
            if(done>0)picture.AddDirtyRect(new(0,0,picture.PixelWidth,picture.PixelHeight));
            return done;
        }finally{picture.Unlock();}
    }
    /// <returns>True when the native surface took the frame.</returns>
    bool Draw(double time){
        sceneTime=time;
        bool direct=choice>=2&&native.IsOpen&&overlay?.IsVisible==true&&bounds.bottom>0;
        if(direct){
            direct=PresentNative(time);
            if(!direct){image.Visibility=Visibility.Visible;UpdateDevice();}
            else if(!PreviewVisible)DropPicture();
        }
        // The overlay stretches the picture to the Codex window, so the scene needs its shape here as well.
        if(!direct)Compose(time,true,overlay?.IsVisible==true&&bounds.bottom>0?bounds.right/(double)bounds.bottom:16.0/9);
        drawn=Wanted();
        return direct;
    }
    /// <summary>Opens the native surface. The WPF image stays visible until the first native frame succeeds.</summary>
    void PrepareNative(nint window){
        double now=watch.Elapsed.TotalSeconds;
        if(choice<2||native.IsOpen||!native.TryOpen(window,now,choice>3))return;
        if(rendering)sceneTime=now;
        if(!PresentNative(sceneTime))return;
        image.Visibility=Visibility.Hidden;
        drawn=Wanted() with{Overlay=true};
        // This picture is new, so the clock goes on from here.
        if(rendering)clock.Drawn(now,true);
        LogForced(now);
    }
    const int OrderOnly=0x213; // NOSIZE | NOMOVE | NOACTIVATE | NOOWNERZORDER
    double nextOrderRepair,nextShow;
    void Position(nint active){
        if(overlay==null)return;
        if(!Available(active)||!ClientArea(active,out var r)){
            overlay.Hide();return;
        }
        bounds=r;
        Shade();
        var hwnd=new WindowInteropHelper(overlay).Handle;
        PrepareNative(hwnd);
        // Above a pinned Codex window, the overlay has to be pinned as well. Never leave it like that over unrelated apps.
        bool pinned=StaysOnTop(active),free=pinned||!StaysOnTop(hwnd);
        if(!free){
            overlay.Hide();
            free=move(hwnd,-2,default,OrderOnly)&&!StaysOnTop(hwnd);
        }
        // A hidden overlay finds its place and its order first, so that it never flashes over another app.
        // One that had to go right after it appeared waits a moment. Otherwise it could blink.
        blocked=!free||!overlay.IsVisible&&(watch.Elapsed.TotalSeconds<nextShow||!Order());
        if(!blocked){
            Fit();
            if(last.Equals(r)&&!overlay.IsVisible){
                overlay.Show();
                // WPF can bring back a place that it remembers.
                Fit();
                // Windows puts a window that appears at the front of its process again, and that is below an active Codex window. PutAbove has to repair that at once.
                nextOrderRepair=0;
            }
            // Where Windows did not move it, the overlay would lie over something else.
            blocked=!last.Equals(r)||!Order();
        }
        if(blocked){
            if(overlay.IsVisible)nextShow=watch.Elapsed.TotalSeconds+.25;
            overlay.Hide();
        }
        // Another window can move at the same moment, so the second look counts.
        bool Order()=>PutAbove(active,hwnd,r,pinned)||PutAbove(active,hwnd,r,pinned);
        void Fit(){
            if(last.Equals(r)&&where(hwnd) is { } now&&now.Equals(placed))return;
            Place(hwnd,r);
            // The event for this move is missing or late, so look again soon.
            settledAt=watch.Elapsed.TotalSeconds+SettleSeconds;
        }
    }
    static bool StaysOnTop(nint window)=>(GetWindowLong(window,-20)&8)!=0;
    /// <summary>A rectangle in the form of bounds. The overlay has no border.</summary>
    static RectI ClientRect(RectI w)=>new(){left=w.left,top=w.top,right=w.right-w.left,bottom=w.bottom-w.top};
    /// <summary>The client area in the form of bounds.</summary>
    static bool ClientArea(nint window,out RectI r)=>GetClientRect(window,out r)&&ClientToScreen(window,ref r)&&r.right>0&&r.bottom>0;
    /// <summary>How far Windows may round the place or the size.</summary>
    const int Rounding=2;
    static bool Near(RectI a,RectI b)=>Math.Abs(a.left-b.left)<=Rounding&&Math.Abs(a.top-b.top)<=Rounding&&Math.Abs(a.right-b.right)<=Rounding&&Math.Abs(a.bottom-b.bottom)<=Rounding;
    /// <returns>False when the overlay is somewhere else afterwards, or nobody knows where. It must not stay visible then.</returns>
    bool Place(nint hwnd,RectI r){
        bool resized=r.right!=last.right||r.bottom!=last.bottom;
        // Remember the position only after Windows accepted it. The next tick retries otherwise.
        // While WPF draws, it needs every message: it gives Windows the place again with each picture, and an old one would throw the overlay back.
        uint quick=resized||image.Visibility==Visibility.Visible?0u:0x2408; // NOREDRAW | NOSENDCHANGING | DEFERERASE
        // Between displays with different scaling, Windows can round the place. Asking for it again would not change that.
        // Anything more than that gets a second try at once.
        bool Set()=>move(hwnd,0,r,(int)(0x14|quick))&&where(hwnd) is { } now&&Near(ClientRect(placed=now),r); // NOZORDER | NOACTIVATE
        bool there=Set()||Set();
        last=there?r:default;
        if(!resized)return there;
        var (origin,scaleX,scaleY)=Placement(choice,r.right,r.bottom);
        image.RenderTransformOrigin=origin;
        image.RenderTransform=new ScaleTransform(scaleX,scaleY);
        return there;
    }
    /// <summary>
    /// Places the overlay one slot above Codex, below any other window over it.
    /// Windows refuses a place behind an app that runs as administrator, such as Task Manager. The next slot is as good while that app is not over Codex.
    /// </summary>
    /// <returns>False when the overlay would lie over such an app, or when it is not in its place afterwards.</returns>
    bool PutAbove(nint target,nint hwnd,RectI area,bool pinned){
        nint below=target;
        for(nint above;(above=Above(below))!=hwnd;below=above){
            // A window that closed meanwhile has nothing above it, which looks like the front.
            if(above==0&&!GetWindowRect(below,out _))return false;
            bool front=above==0||!pinned&&StaysOnTop(above);
            if(move(hwnd,front?pinned?-1:0:above,default,OrderOnly)){
                // Windows can accept HWND_TOP yet leave a background process below
                // the foreground window. Repair only a confirmed miss at the front:
                // here, nothing but windows that stay on top may be above Codex.
                if(front&&!pinned&&watch.Elapsed.TotalSeconds>=nextOrderRepair&&Next(below)!=hwnd){
                    nextOrderRepair=watch.Elapsed.TotalSeconds+.25;
                    if(move(hwnd,-1,default,OrderOnly))
                        move(hwnd,-2,default,OrderOnly);
                }
                return InPlace();
            }
            if(front)return InPlace();
            // It closed before Windows could use it. Look again at what is above Codex now.
            if(!GetWindowRect(above,out var r)){above=below;continue;}
            if(r.left<area.left+area.right&&r.right>area.left&&r.top<area.top+area.bottom&&r.bottom>area.top)return false;
        }
        return StaysOnTop(hwnd)==pinned;
        // What Windows answered does not count, only what it did.
        bool InPlace()=>Next(below)==hwnd&&StaysOnTop(hwnd)==pinned;
        // The overlay itself can still be hidden here.
        nint Next(nint h){do h=GetWindow(h,3);while(h!=0&&h!=hwnd&&!Available(h));return h;}
    }
    static nint Above(nint hwnd){
        for(nint h=GetWindow(hwnd,3);h!=0;h=GetWindow(h,3))
            if(Available(h))return h;
        return 0;
    }
    static bool IsFullyCovered(nint target,nint overlayHandle){
        if(!GetClientRect(target,out var bounds)||!ClientToScreen(target,ref bounds)||bounds.right<=0||bounds.bottom<=0)return false;
        // ClientToScreen translates left/top only. right/bottom still hold the client size.
        var screenBounds=RenderGate.ClientRectToScreen(bounds.left,bounds.top,bounds.right,bounds.bottom);
        GetWindowThreadProcessId(target,out uint codex);
        var covers=new List<RectI>();
        for(nint h=GetWindow(target,3);h!=0;h=GetWindow(h,3)){
            if(h==overlayHandle||!Available(h))continue;
            // Codex has see-through layers that Windows reports like any other window.
            if(!CanMinimize(h)&&GetWindowThreadProcessId(h,out uint id)!=0&&id==codex)continue;
            if(!HidesContent(h))continue;
            if(!GetWindowRect(h,out var r))continue;
            r.left=Math.Max(r.left,screenBounds.Left);r.top=Math.Max(r.top,screenBounds.Top);
            r.right=Math.Min(r.right,screenBounds.Right);r.bottom=Math.Min(r.bottom,screenBounds.Bottom);
            if(r.right>r.left&&r.bottom>r.top)covers.Add(r);
        }
        return RenderGate.IsFullyCovered(screenBounds,covers.Select(r=>new ScreenRect(r.left,r.top,r.right,r.bottom)).ToArray());
    }
    /// <summary>False for click-through windows and for layered ones that may be see-through.</summary>
    static bool HidesContent(nint h){
        int style=GetWindowLong(h,-20);
        if((style&0x20)!=0)return false;
        return (style&0x80000)==0||GetLayeredWindowAttributes(h,out _,out byte alpha,out int flags)&&flags==2&&alpha==255;
    }
    static double Zoom(int width,int height)=>Math.Clamp(Math.Max(1.65*height/width,640.0/width),1,1.72);
    [DllImport("user32")]static extern nint GetWindow(nint hwnd,uint command);
    [DllImport("user32")]static extern nint GetTopWindow(nint hwnd);
    [DllImport("user32")]static extern bool GetLayeredWindowAttributes(nint hwnd,out int key,out byte alpha,out int flags);
    [DllImport("kernel32")]static extern nint OpenProcess(uint access,bool inherit,uint id);
    [DllImport("kernel32")]static extern bool CloseHandle(nint handle);
    [DllImport("kernel32",CharSet=CharSet.Unicode)]static extern bool QueryFullProcessImageName(nint process,uint flags,System.Text.StringBuilder name,ref int size);
    [DllImport("user32")]static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")]static extern bool IsIconic(nint hwnd);
    [DllImport("dwmapi")]static extern int DwmGetWindowAttribute(nint hwnd,int attribute,out int value,int size);
    /// <summary>From here on, nothing else may move the overlay.</summary>
    internal void Hold(){held=true;timer.Stop();events.Dispose();}
    async void Verify(object? sender,EventArgs e){
        timer.Stop();SetRendering(false);
        for(int i=0;i<3;i++){
            SelectScene(i);Compose(2,true,16.0/9);
            UpdateLayout();
            var shot=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
            shot.Render(this);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(shot));
            using var stream=File.Create($"preview{i}.png");png.Save(stream);
            File.WriteAllText($"palette{i}.txt",Palette(i));
        }
        SelectScene(2);
        if(!Enable()){File.WriteAllText("check.txt",Status.Text);Application.Current.Shutdown(1);return;}
        Hold();
        var h=FindCodex();
        bool found=h!=0;
        if(!found)h=new WindowInteropHelper(this).Handle;
        Hide(); await Task.Delay(300);
        GetClientRect(h,out var start);ClientToScreen(h,ref start);
        long testPoint=((long)(start.top+70)<<32)|(uint)(start.left+100);
        var before=WindowFromPoint(testPoint);
        Position(h);
        await Task.Delay(350);
        UpdateLayout();
        long point=((long)(last.top+70)<<32)|(uint)(last.left+100);
        var after=WindowFromPoint(point);
        if(Environment.GetCommandLineArgs().Contains("--benchmark")){
            Speed.Value=120;
            SetRendering(true);
            await Task.Delay(6900);
            SetRendering(false);
        }
        GetWindowThreadProcessId(before,out var pid);
        var who=pid>0?Process.GetProcessById((int)pid).ProcessName:"none";
        GetClientRect(new WindowInteropHelper(overlay!).Handle,out var actual);
        bool pass= actual.right==last.right && actual.bottom==last.bottom && before!=0 && before==after && after!=new WindowInteropHelper(overlay!).Handle;
        File.WriteAllText("check.txt",$"Codex detected={found}, overlay visible={overlay?.IsVisible}, point unchanged={pass} Codex under point={Matches(before)}, size={actual.right}x{actual.bottom} target={last.right}x{last.bottom} under={who} expected={h} before={before} after={WindowFromPoint(point)} overlay={new WindowInteropHelper(overlay!).Handle} flags={GetWindowLong(new WindowInteropHelper(overlay!).Handle,-20):X}");
        // Every check must hold, including the one that needs an open Codex window.
        bool passed=found&&pass;
        SetRendering(false);
        var probe=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Width=240,Height=170,
            ShowActivated=false,ShowInTaskbar=false,Background=Brushes.MidnightBlue};
        probe.Show();
        var probeH=new WindowInteropHelper(probe).Handle;
        var layer=new WindowInteropHelper(overlay).Handle;
        foreach(var (w,height) in new[]{(240,170),(180,320),(420,210),(800,600)}){
            SetWindowPos(probeH,0,40,40,w,height,0x10);
            overlay!.Hide();
            await Task.Delay(60);
            long probePoint=((long)90<<32)|90;
            var originalHit=WindowFromPoint(probePoint);
            Position(probeH);
            await Task.Delay(110);
            GetClientRect(layer,out var bounds);
            var hit=WindowFromPoint(probePoint);
            bool aligned=overlay!.IsVisible&&bounds.right==w&&bounds.bottom==height&&Above(probeH)==layer;
            bool untouched=hit==originalHit&&hit!=layer;
            passed&=aligned&&untouched;
            File.AppendAllText("check.txt",$"\n{w}x{height} aligned={aligned} point unchanged={untouched}");
        }
        var cover=new Window{WindowStyle=WindowStyle.None,Width=100,Height=100,ShowActivated=false,ShowInTaskbar=false};
        cover.Show();
        var coverH=new WindowInteropHelper(cover).Handle;
        SetWindowPos(coverH,0,50,50,100,100,0x10);
        Position(probeH);
        await Task.Delay(150);
        bool stacked=Above(probeH)==layer&&Above(layer)==coverH;
        bool behind=overlay!.IsVisible;
        probe.WindowState=WindowState.Minimized;
        await Task.Delay(180);
        Position(probeH);
        bool hidden=!overlay!.IsVisible;
        passed&=stacked&&behind&&hidden;
        File.AppendAllText("check.txt",$"\nBackground order={stacked} background visible={behind} minimized hidden={hidden}\nResult={(passed?"passed":"failed")}");
        cover.Close();probe.Close();
        Disable();
        Application.Current.Shutdown(passed?0:1);
    }
    [StructLayout(LayoutKind.Sequential)]struct Restored{public int Size,Flags,Show,MinX,MinY,MaxX,MaxY;public RectI Normal;}
    [DllImport("user32")]static extern bool GetWindowPlacement(nint h,ref Restored placement);
    [DllImport("user32")]static extern nint WindowFromPoint(long point);
    [DllImport("user32")]static extern nint GetForegroundWindow();
    [DllImport("user32")]static extern uint GetWindowThreadProcessId(nint h,out uint id);
    [DllImport("user32")]static extern bool GetClientRect(nint h,out RectI r);
    [DllImport("user32")]static extern bool GetWindowRect(nint h,out RectI r);
    [DllImport("user32")]static extern bool ClientToScreen(nint h,ref RectI r);
    [DllImport("user32")]static extern int GetWindowLong(nint h,int i);
    [DllImport("user32")]static extern int SetWindowLong(nint h,int i,int value);
    [DllImport("user32")]static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,int flags);
}
