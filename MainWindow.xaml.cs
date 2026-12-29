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
    readonly Scene[] scenes=[new(false),new(true)];
    readonly Torii gate=new();
    Yamada? portrait;
    readonly Stopwatch watch=Stopwatch.StartNew();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(30)};
    readonly Image image=new(){Stretch=Stretch.Fill};
    Window? overlay;
    int choice;
    double next;
    RectI last;
    readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Hearth");
    readonly bool verify=Environment.GetCommandLineArgs().Contains("--verify");
    bool targetCovered;
    public MainWindow()
    {
        InitializeComponent();
        Portrait.IsEnabled=File.Exists(Yamada.Source);
        if(!Portrait.IsEnabled)Portrait.Visibility=Visibility.Collapsed;
        try{
            var prefs=File.ReadAllLines(Path.Combine(folder,"settings.txt"));
            if(prefs.Length==3){
                choice=prefs[0]=="3"&&Portrait.IsEnabled?3:prefs[0]=="2"?2:prefs[0]=="1"?1:0;
                if(int.TryParse(prefs[1],out int opacity))Strength.Value=opacity;
                if(int.TryParse(prefs[2],out int fps))Speed.Value=fps;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);
        image.OpacityMask=new RadialGradientBrush{
            RadiusX=.58,RadiusY=.59,GradientStops={
                new GradientStop(Colors.Transparent,0),
                new GradientStop(Color.FromArgb(12,0,0,0),.53),
                new GradientStop(Colors.Black,1)}};
        SelectScene(choice==3?Portrait:choice==2?Gate:choice==1?Snow:Fire,new());
        timer.Tick+=Tick;
        timer.Start();
        if(!verify)_ = Task.Run(()=>Serve(stopping.Token));
        Closed+=(_,_)=>{
            stopping.Cancel();timer.Stop();SetRendering(false);ReleaseSurface();MarkLive(false);overlay?.Close();
            if(verify)return;
            try{
                Directory.CreateDirectory(folder);
                File.WriteAllLines(Path.Combine(folder,"settings.txt"),[choice.ToString(),Strength.Value.ToString("0"),Speed.Value.ToString("0")]);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        };
        if(verify)ContentRendered+=Verify;
        else if(Environment.GetCommandLineArgs().Contains("--yamada"))Loaded+=(_,_)=>Live(true,true);
        else if(Environment.GetCommandLineArgs().Contains("--torii"))Loaded+=(_,_)=>Live(true);
        else if(Environment.GetCommandLineArgs().Contains("--apply"))Loaded+=(_,_)=>Apply(this,new());
    }
    System.Threading.EventWaitHandle? liveMarker;
    int markedChoice=-1;
    void MarkLive(bool on){
        if(markedChoice!=choice){liveMarker?.Dispose();liveMarker=null;markedChoice=choice;}
        if(on)liveMarker??=new System.Threading.EventWaitHandle(true,System.Threading.EventResetMode.ManualReset,@"Local\Hearth.Codex."+new[]{"Hearth","Alpine","Yukimi","Yamada"}[choice]+"Active");
        else{liveMarker?.Dispose();liveMarker=null;}
    }
    public void Live(bool on,bool yamada=false){
        if(!on){Restore(this,new());return;}
        SelectScene(yamada?Portrait:Gate,new());
        if(yamada&&choice!=3)return;
        Strength.Value=yamada?23:27;Speed.Value=yamada?60:120;
        Apply(this,new());
    }
    void SelectScene(object sender,RoutedEventArgs e){
        ReleaseSurface();
        last=default;
        if(sender==Portrait){
            try{portrait??=new Yamada();}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or FormatException){
                Status.Text="Cannot open the local Yamada portrait.";return;
            }
        }
        choice=sender==Portrait?3:sender==Gate?2:sender==Snow?1:0;
        if(!verify)MarkLive(overlay!=null);
        Portrait.Background=new SolidColorBrush(choice==3?Color.FromRgb(152,59,67):Color.FromRgb(48,46,53));
        Gate.Background=new SolidColorBrush(choice==2?Color.FromRgb(146,61,41):Color.FromRgb(48,46,53));
        RenderOptions.SetBitmapScalingMode(Art,choice>=2?BitmapScalingMode.HighQuality:BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetBitmapScalingMode(image,choice>=2?BitmapScalingMode.Linear:BitmapScalingMode.NearestNeighbor);
        ((RadialGradientBrush)image.OpacityMask).RadiusX=choice==2?.41:.58;
        Art.Source=image.Source=choice==3?portrait!.Image:choice==2?gate.Image:scenes[choice].Image;
        Fire.Background=new SolidColorBrush(choice==0?Color.FromRgb(135,64,39):Color.FromRgb(48,46,53));
        Snow.Background=new SolidColorBrush(choice==1?Color.FromRgb(60,81,126):Color.FromRgb(48,46,53));
    }
    static string Palette(int index){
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
            Status.Text="Palette copied. In Codex, open Settings › Appearance › Dark theme › Import. Save your old palette first if customized.";
        }catch(COMException){Status.Text="Clipboard busy. Try copying again.";}
    }
    void Apply(object sender,RoutedEventArgs e){
        if(overlay==null){
            overlay=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,ShowInTaskbar=false,ShowActivated=false,Topmost=false,Content=image,Width=1,Height=1};
            var h=new WindowInteropHelper(overlay).EnsureHandle();
            SetWindowLong(h,-20,GetWindowLong(h,-20)|0x080000a0);
            if((GetWindowLong(h,-20)&0x08000020)!=0x08000020){
                overlay.Content=null;overlay.Close();overlay=null;Status.Text="Windows could not enable click-through. Overlay disabled.";return;
            }
        }
        if(!verify)MarkLive(true);
        Status.Text="Overlay enabled. Hearth follows the visible Codex window. Closing Hearth removes the overlay. The optional palette is separate.";
        ApplyButton.Content="Applied";
        if(!verify&&IsVisible)WindowState=WindowState.Minimized;
    }
    void Restore(object sender,RoutedEventArgs e){
        ReleaseSurface();
        if(overlay!=null){overlay.Content=null;overlay.Close();overlay=null;}
        MarkLive(false);
        ApplyButton.Content="Apply to Codex";
        Status.Text="Overlay removed. To undo an imported palette, select your previous theme in Codex settings.";
    }
    static bool Matches(nint handle){
        GetWindowThreadProcessId(handle,out uint id);
        try{
            using var p=Process.GetProcessById((int)id);
            var path=p.MainModule?.FileName;
            return path!=null&&path.Contains(@"\WindowsApps\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)
                &&path.EndsWith(@"\app\ChatGPT.exe",StringComparison.OrdinalIgnoreCase);
        }catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){return false;}
    }
    nint tracked, checkedHandle;
    double checkAt;
    static bool Available(nint hwnd){
        if(hwnd==0||!IsWindowVisible(hwnd)||IsIconic(hwnd))return false;
        if(DwmGetWindowAttribute(hwnd,14,out int cloaked,4)==0&&cloaked!=0)return false;
        return GetClientRect(hwnd,out var rect)&&rect.right>0&&rect.bottom>0;
    }
    static nint FindCodex(){
        nint candidate=0;
        foreach(var process in Process.GetProcessesByName("ChatGPT")){
            using(process){
                try{
                    var h=process.MainWindowHandle;
                    if(Available(h)&&Matches(h))candidate=h;
                }catch(InvalidOperationException){}
            }
        }
        return candidate;
    }
    void Tick(object? sender,EventArgs e){
        double now=watch.Elapsed.TotalSeconds;
        if(overlay!=null){
            nint active=GetForegroundWindow();
            if(active!=checkedHandle||now>=checkAt){
                checkedHandle=active;
                if(Available(active)&&Matches(active))tracked=active;
                else if(!Available(tracked)||!Matches(tracked))tracked=FindCodex();
                checkAt=now+.5;
                targetCovered=tracked!=0&&Available(tracked)&&IsFullyCovered(tracked,new WindowInteropHelper(overlay).Handle);
            }
            if(Available(tracked)){
                if(!targetCovered)Position(tracked);
                else if(overlay.IsVisible)overlay.Hide();
            }else{
                targetCovered=false;
                if(overlay.IsVisible)overlay.Hide();
            }
        }
        bool preview=IsVisible&&WindowState!=WindowState.Minimized;
        SetRendering(RenderGate.ShouldRenderFrame(preview,overlay?.IsVisible==true,Available(tracked),targetCovered,(int)Speed.Value));
    }
    [DllImport("HearthSurface")]static extern nint OpenSurface(nint hwnd);
    [DllImport("HearthSurface")]static extern int DrawSurface(nint surface,[In]int[] pixels,int w,int h,int alpha);
    [DllImport("HearthSurface")]static extern void CloseSurface(nint surface);
    [DllImport("kernel32",CharSet=CharSet.Unicode)]
    static extern Microsoft.Win32.SafeHandles.SafeWaitHandle CreateWaitableTimerEx(nint attributes,string? name,uint flags,uint access);
    [DllImport("kernel32")]
    static extern bool SetWaitableTimer(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,ref long due,int period,nint callback,nint state,bool resume);
    [DllImport("kernel32")]
    static extern uint WaitForSingleObject(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,uint timeout);
    nint surface;
    bool failed;
    void ReleaseSurface(){
        if(surface==0)return;
        CloseSurface(surface);surface=0;image.Visibility=Visibility.Visible;
    }
    int generation;
    async void Pump(int id){
        // A high-resolution wait keeps the frame clock independent of focus and the Windows timer tick.
        using var clock=CreateWaitableTimerEx(0,null,2,0x100002);
        while(rendering&&id==generation){
            RenderFrame(this,EventArgs.Empty);
            double delay=Math.Clamp(next-watch.Elapsed.TotalSeconds,.0005,.032);
            if(clock.IsInvalid)await Task.Delay(Math.Max(1,(int)Math.Round(delay*1000)));
            else await Task.Run(()=>{
                long due=-(long)(delay*10000000);
                if(SetWaitableTimer(clock,ref due,0,0,0,false))WaitForSingleObject(clock,50);
                else System.Threading.Thread.Sleep(Math.Max(1,(int)(delay*1000)));
            });
        }
    }
    bool rendering;
    int frames;
    double sampleStart;
    void SetRendering(bool active){
        if(active==rendering)return;
        rendering=active;
        if(active){
            next=sampleStart=watch.Elapsed.TotalSeconds;
            frames=0;
            Pump(++generation);
        }else generation++;
    }
    void RenderFrame(object? sender,EventArgs e){
        double now=watch.Elapsed.TotalSeconds;
        if(Speed.Value<=0||now<next)return;
        if(choice>=2){
            if(surface!=0&&overlay?.IsVisible==true){
                bool preview=WindowState!=WindowState.Minimized&&IsVisible;
                var pixels=choice==3?portrait!.Frame(now,preview,last.right/(double)last.bottom):gate.Frame(now,preview);
                if(Present(pixels,last.right,last.bottom)==0){
                    failed=true;ReleaseSurface();
                }
            }else if(choice==3)portrait!.Frame(now);else gate.Frame(now);
        }else scenes[choice].Frame(now);
        next+=1/Speed.Value;
        if(next<now-1/Speed.Value)next=now+1/Speed.Value;
        frames++;
        if(now-sampleStart>=3){
            var stats=$"Target {Speed.Value} fps | Rendered {frames/(now-sampleStart):F1} fps | GPU {surface!=0} | Overlay {overlay?.IsVisible==true}";
            Title="Hearth  •  "+stats;
            if(Environment.GetCommandLineArgs().Contains("--measure")){
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder,"fps.log"),stats+Environment.NewLine);
            }
            sampleStart=now;frames=0;
        }
    }
    int Present(int[] pixels,int width,int height){
        // A negative alpha selects the portrait layout in the native renderer.
        return DrawSurface(surface,pixels,width,height,(int)(Strength.Value*2.56)*(choice==3?-1:1));
    }
    const int OrderOnly=0x213; // NOSIZE | NOMOVE | NOACTIVATE | NOOWNERZORDER
    double nextOrderRepair;
    void Position(nint active){
        if(overlay==null)return;
        if(!Available(active)||!GetClientRect(active,out var r)||!ClientToScreen(active,ref r)){
            overlay.Hide();return;
        }
        image.Opacity=Strength.Value/100;
        if(choice>=2&&surface==0&&!failed){
            try{surface=OpenSurface(new WindowInteropHelper(overlay).Handle);}
            catch(DllNotFoundException){failed=true;}
            if(surface!=0){
                image.Visibility=Visibility.Hidden;
                Present(choice==3?portrait!.Frame(watch.Elapsed.TotalSeconds,false,r.right/(double)r.bottom):gate.Frame(watch.Elapsed.TotalSeconds,false),r.right,r.bottom);
            }else failed=true;
        }
        var hwnd=new WindowInteropHelper(overlay).Handle;
        bool resized=!last.Equals(r)||!overlay.IsVisible;
        if(!overlay.IsVisible)overlay.Show();
        // Place the overlay one slot above Codex, below any overlapping foreground windows.
        var above=Above(active);
        if(resized||above!=hwnd){
            last=r;
            if(above==hwnd)SetWindowPos(hwnd,0,r.left,r.top,r.right,r.bottom,0x14);
            else{
                if(above!=0&&(GetWindowLong(above,-20)&8)!=0)above=0;
                SetWindowPos(hwnd,above,r.left,r.top,r.right,r.bottom,0x10);
            }
            // Windows can accept HWND_TOP yet leave a background process below
            // the foreground window. Repair only a confirmed miss at the front.
            if(above==0&&GetForegroundWindow()==active&&watch.Elapsed.TotalSeconds>=nextOrderRepair
                &&Above(active)!=hwnd){
                nextOrderRepair=watch.Elapsed.TotalSeconds+.25;
                if(SetWindowPos(hwnd,-1,0,0,0,0,OrderOnly))
                    SetWindowPos(hwnd,-2,0,0,0,0,OrderOnly);
            }
            if(choice==2){
                double zoom=Zoom(r.right,r.bottom);
                image.RenderTransformOrigin=new Point(1,.5);
                image.RenderTransform=new ScaleTransform(zoom,1);
            }else image.RenderTransform=Transform.Identity;
        }
        // Never leave the overlay pinned over unrelated apps.
        if((GetWindowLong(hwnd,-20)&8)!=0&&!SetWindowPos(hwnd,-2,0,0,0,0,OrderOnly))
            overlay.Hide();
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
        var covers=new List<RectI>();
        for(nint h=GetWindow(target,3);h!=0;h=GetWindow(h,3)){
            if(h==overlayHandle||!Available(h))continue;
            int style=GetWindowLong(h,-20);
            if((style&0x00080020)!=0)continue;
            if(!GetWindowRect(h,out var r))continue;
            r.left=Math.Max(r.left,screenBounds.Left);r.top=Math.Max(r.top,screenBounds.Top);
            r.right=Math.Min(r.right,screenBounds.Right);r.bottom=Math.Min(r.bottom,screenBounds.Bottom);
            if(r.right>r.left&&r.bottom>r.top)covers.Add(r);
        }
        return RenderGate.IsFullyCovered(screenBounds,covers.Select(r=>new ScreenRect(r.left,r.top,r.right,r.bottom)).ToArray());
    }
    static double Zoom(int width,int height)=>Math.Clamp(Math.Max(1.65*height/width,640.0/width),1,1.72);
    [DllImport("user32")]static extern nint GetWindow(nint hwnd,uint command);
    [DllImport("user32")]static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")]static extern bool IsIconic(nint hwnd);
    [DllImport("dwmapi")]static extern int DwmGetWindowAttribute(nint hwnd,int attribute,out int value,int size);
    async void Verify(object? sender,EventArgs e){
        timer.Stop();SetRendering(false);
        for(int i=0;i<3;i++){
            SelectScene(i==2?Gate:i==0?Fire:Snow,new());if(i==2)gate.Frame(2);else scenes[i].Frame(2);
            UpdateLayout();
            var shot=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
            shot.Render(this);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(shot));
            using var stream=File.Create($"preview{i}.png");png.Save(stream);
            File.WriteAllText($"palette{i}.txt",Palette(i));
        }
        SelectScene(Gate,new());
        Apply(this,new());
        bool found=Process.GetProcessesByName("ChatGPT").Any(p=>p.MainWindowHandle!=0&&Matches(p.MainWindowHandle));
        var h=Process.GetProcessesByName("ChatGPT").Select(p=>p.MainWindowHandle).FirstOrDefault(v=>v!=0&&Matches(v));
        if(h==0)h=new WindowInteropHelper(this).Handle;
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
            File.AppendAllText("check.txt",$"\n{w}x{height} aligned={aligned} point unchanged={hit==originalHit&&hit!=layer}");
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
        File.AppendAllText("check.txt",$"\nBackground order={stacked} background visible={behind} minimized hidden={!overlay!.IsVisible}");
        cover.Close();probe.Close();
        Restore(this,new());Close();
    }
    [StructLayout(LayoutKind.Sequential)]struct RectI{public int left,top,right,bottom;}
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
