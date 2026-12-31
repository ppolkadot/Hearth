using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static Hearth.Tests;

namespace Hearth;

sealed class FakeSurface:IFrameSurface
{
    /// <summary>Stands for an old driver or an old library: finished pixels work, the GPU versions of the scenes do not.</summary>
    public bool PixelsOnly;
    public bool Fails;
    /// <summary>Lost while nothing is drawn, as after a driver restart.</summary>
    public bool Dead;
    public bool Alive()=>!Dead;
    /// <summary>False stands for a library from before Noel and Autumn.</summary>
    public bool Layouts{get;set;}=true;
    public Failure? Why;
    public Failure? Failure()=>Why;
    /// <summary>Like the real one: a request, then the picture with the next call. The picture is the number of the frame.</summary>
    public int Previews,Waits;
    public bool NoPreview;
    bool requested;
    public int Preview(nint target,int stride,bool wait){
        if(NoPreview||Fails)return -1;
        if(!wait&&(requested=!requested))return 0;
        if(wait)Waits++;
        Previews++;
        System.Runtime.InteropServices.Marshal.WriteInt32(target,unchecked((int)0xff000000)|PortraitFrames+ArtFrames);
        return 1;
    }
    /// <summary>Frames counts all of them, PortraitFrames, SnowFrames and ArtFrames only those that the GPU draws itself.</summary>
    public int Frames,PortraitFrames,Loads,Width,Height,Alpha,Closed;
    public float[] Data=[];
    public bool Present(int[] pixels,int width,int height,int alpha){
        if(Fails)return false;
        Frames++;Width=width;Height=height;Alpha=alpha;
        return true;
    }
    public bool LoadPortrait(int[] cutout,int[] back,float[] waves){Loads++;return !PixelsOnly&&!Fails;}
    public bool PresentPortrait(float[] frame,int width,int height,int alpha){
        if(!Present([],width,height,alpha))return false;
        PortraitFrames++;Data=(float[])frame.Clone();
        return true;
    }
    public int SnowLoads,SnowFrames;
    public bool LoadSnow(int[] back,int[] glyphs,int count){SnowLoads++;return !PixelsOnly&&!Fails;}
    public bool PresentSnow(int[] cells,int count,int width,int height,int alpha){
        if(!Present([],width,height,alpha))return false;
        SnowFrames++;
        return true;
    }
    public (int width,int height) Placed;
    public bool Place(int width,int height,int alpha){Placed=(width,height);return !Fails;}
    public int ArtLoads,ArtFrames;
    public bool LoadArt(int scene,int[] back,int[] table){ArtLoads++;return !PixelsOnly&&!Fails;}
    public bool PresentArt(int[] placed,int count,int width,int height,int alpha){
        if(!Present([],width,height,alpha))return false;
        ArtFrames++;
        return true;
    }
    public void Dispose()=>Closed++;
}

static class UnitTests
{
    public static void Run(string root){
        // test_control.py checks the same value, so both sides agree on the private names.
        Check(Host.Suffix(@"C:\Hearth Test")==".ab4f9f29cdde",@"suffix for C:\Hearth Test",Host.Suffix(@"C:\Hearth Test"));
        RenderGate.Verify();
        Displays();
        Limits();
        Clock();
        SavedSettings(Path.Combine(root,"settings-test"));
        Backend();
        Portrait();
        Art();
        PauseReasons();
        Flattening();
        Masks();
        Placements();
        FrameTimes(Path.Combine(root,"frames-test"));
        LockedLog(Path.Combine(root,"frames-locked"));
        LogSessions(Path.Combine(root,"frames-sessions"));
        Notes(Path.Combine(root,"frames-notes"));
        PreviewRate();
        ClearArtwork();
    }

    /// <summary>Of 255, for every pixel. A difference that nobody sees while the fallback takes over.</summary>
    internal const int MaskLimit=3;
    /// <summary>The fallback must fade out where the native renderer does. The formulas are those of Surface::init.</summary>
    static void Masks(){
        const int w=1280,h=720;
        double Yukimi(double x,double y){double r=Math.Sqrt(Math.Pow((x-.5)/.41,2)+Math.Pow((y-.5)/.59,2));return 255*Math.Clamp(r<.53?r*.089:.047+(r-.53)*2.028,0,1);}
        foreach(var (scene,native) in new (int,Func<double,double,double>)[]{
            (2,Yukimi),
            (3,(x,_)=>{double edge=Math.Clamp((x-.44)/.27,0,1);return 32+223*edge*edge*(3-2*edge);}),
            (4,(x,y)=>164+Yukimi(x,y)*91/255),
            (5,(_,_)=>255)}){
            var strength=Strength(MainWindow.Mask(scene));
            double most=0;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)most=Math.Max(most,Math.Abs(strength[y*w+x]-native(x/(double)w,y/(double)h)));
            Check(most<=MaskLimit,$"scene {scene}: the WPF mask is within {MaskLimit} of 255 of the native one",most);
            Console.WriteLine($"      largest difference {most:F2}");
        }
    }
    /// <summary>What a mask leaves of a full picture, 0 to 255 for each pixel.</summary>
    internal static int[] Strength(Brush? mask){
        const int w=1280,h=720;
        var picture=new DrawingVisual{OpacityMask=mask};
        using(var dc=picture.RenderOpen())dc.DrawRectangle(Brushes.White,null,new(0,0,w,h));
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(picture);
        var pixels=new int[w*h];
        bitmap.CopyPixels(pixels,w*4,0);
        return pixels.Select(p=>p>>24&255).ToArray();
    }

    /// <summary>Where the WPF fallback puts the picture. The formulas are those of Surface::place.</summary>
    static void Placements(){
        foreach(var (w,h) in new[]{(1280,720),(2560,1080),(900,1000),(1100,900),(600,300)})for(int scene=0;scene<6;scene++){
            var (origin,x,y)=MainWindow.Placement(scene,w,h);
            // Left, top, width and height of the picture in the window.
            double[] actual=[origin.X*w*(1-x),origin.Y*h*(1-y),w*x,h*y];
            double s=scene==4?Math.Max(w/1280.0,h/720.0):Math.Max((w+2)/1280.0,(h+2)/720.0);
            double zoom=Math.Clamp(Math.Max(1.65*h/w,640.0/w),1,1.72);
            double[] native=scene switch{
                2=>[w*(1-zoom),0,w*zoom,h],
                4=>[(w-1280*s)*.57,(h-720*s)*.39,1280*s,720*s],
                5=>[(w-1280*s)*.43,(h-720*s)*.22,1280*s,720*s],
                _=>[0,0,w,h]};
            if(actual.Zip(native).Any(p=>Math.Abs(p.First-p.Second)>.01))Check(false,$"scene {scene} at {w}x{h}: the WPF picture is where the native one is",string.Join(" ",actual)+" / "+string.Join(" ",native));
        }
        Check(true,"the WPF fallback places every scene like the native renderer");
    }

    static void FrameTimes(string folder){
        var log=new FrameLog(folder);
        log.Start();
        log.Frame(1,1.002,3,new(_=>null));
        log.Woke(1.016,1.0165);log.Tracking(1.01);log.Tracked(1.0105);
        log.Frame(1.017,1.018,3,new(_=>null));
        // The timer is due at 1.034 and wakes up at 1.035. Before it can draw, the user picks another scene at 1.045.
        log.Woke(1.034,1.035);
        log.Frame(1.045,1.046,2,new(_=>null),true);
        log.Woke(1.051,1.052);
        log.Frame(1.053,1.054,2,new(_=>null));
        // Following the window took 1 ms. It also opened the native surface and drew, which took 30 ms.
        log.Tracking(1.0595);
        log.Frame(1.060,1.090,2,new(_=>null),true);
        log.Tracked(1.0905);
        log.Frame(1.091,1.092,2,new(_=>null),true);
        // Below 32 FPS the timer also wakes up in between. One of these came 9 ms late, which held up nobody.
        log.Woke(1.123,1.132);log.Woke(1.155,1.1555);
        log.Frame(1.156,1.157,2,new(_=>null));
        log.Save();
        var lines=File.ReadAllLines(Path.Combine(folder,"frames.csv"));
        Check(lines[^1]=="1.1560,0.50,0.50,0.00,1.00,0.00,65.00,2,0,0,0,0","only the wait that a frame came from counts as its delay",lines[^1]);
        lines=lines[..^1];
        Check(lines is [_,"1.0000,0.00,0.00,0.00,2.00,0.00,0.00,3,0,0,0,0","1.0170,0.50,0.50,0.50,1.00,0.00,17.00,3,0,0,0,0",..],"frame times split the wait, the queue and the drawing",string.Join(" | ",lines));
        Check(lines is [_,_,_,"1.0450,0.00,0.00,0.00,1.00,0.00,28.00,2,0,0,0,1","1.0530,1.00,1.00,0.00,1.00,0.00,8.00,2,0,0,0,0","1.0600,0.00,0.00,0.00,30.00,0.00,7.00,2,0,0,0,1","1.0910,0.00,0.00,1.00,1.00,0.00,31.00,2,0,0,0,1"],
            "a frame outside the clock is marked and counts neither as queue nor as tracking",string.Join(" | ",lines));
    }

    static void LockedLog(string folder){
        Directory.CreateDirectory(folder);
        var file=Path.Combine(folder,"frames.csv");
        File.WriteAllText(file,"rows of an earlier session\n");
        FrameLog log;
        using(new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            log=new FrameLog(folder);
            log.Frame(1,1.002,3,new(_=>null));
            log.Save("60 fps");
            for(int i=0;i<100&&!File.Exists(Path.Combine(folder,"fps.log"));i++)Thread.Sleep(20);
            Check(File.Exists(Path.Combine(folder,"fps.log")),"--measure works while another program holds the file");
        }
        log.Frame(2,2.002,3,new(_=>null));
        log.Save();
        var lines=File.ReadAllLines(file);
        var average=Path.Combine(folder,"fps.log");
        log=new FrameLog(folder);
        log.Save("60 fps");
        while(!File.Exists(average)||new FileInfo(average).Length==0)Thread.Sleep(5);
        using(new FileStream(average,FileMode.Open,FileAccess.Read,FileShare.None)){log.Save("59 fps");Thread.Sleep(200);}
        log.Save();
        Check(File.ReadAllText(average).Trim()=="59 fps","the last average is written once its file is free",File.ReadAllText(average));
        Check(lines.Length==3&&lines[0].StartsWith("at,")&&lines[1].StartsWith("1.0000,")&&lines[2].StartsWith("2.0000,"),"once the file is free, it holds this session only, and all of it",string.Join(" | ",lines));
    }
    /// <summary>Hearth can close at any moment, also while an earlier part is still on its way to the disk.</summary>
    static void LogSessions(string folder){
        int wrong=0;
        for(int run=0;run<20;run++){
            var log=new FrameLog(folder);
            for(int i=1;i<=400;i++){
                log.Frame(i,i+.001,3,new(_=>null));
                if(i%20==0)log.Save($"part {i/20}");
            }
            log.Save();
            var at=File.ReadAllLines(Path.Combine(folder,"frames.csv")).Skip(1).Select(l=>(int)double.Parse(l.Split(',')[0],System.Globalization.CultureInfo.InvariantCulture));
            if(!at.SequenceEqual(Enumerable.Range(1,400))||File.ReadAllText(Path.Combine(folder,"fps.log")).Trim()!="part 20")wrong++;
        }
        Check(wrong==0,"closing keeps every line, in order, and the last average",$"{wrong} of 20 runs wrong");
        new FrameLog(folder).Save();
        Check(!File.Exists(Path.Combine(folder,"fps.log"))&&File.ReadAllLines(Path.Combine(folder,"frames.csv")).Length==1,"a short session does not keep the numbers of the one before");
    }
    /// <summary>The preview must not run faster than it says, and not lose frames at a rate just at the limit.</summary>
    static void Notes(string folder){
        Directory.CreateDirectory(folder);
        var file=Path.Combine(folder,"surface.log");
        File.WriteAllText(file,"of an earlier session");
        var log=new FrameLog(folder);
        log.Note(0,"started");log.Note(1.5,"opened");
        log.Save();
        Check(File.ReadAllLines(file) is ["0.0000 started","1.5000 opened"],"surface.log holds this session only",File.ReadAllText(file));
    }
    static void PreviewRate(){
        var random=new Random(3);
        var wrong=new List<string>();
        for(int fps=5;fps<=120;fps++){
            // Frames come up to 1.5 ms late, and now and then 25 ms.
            var limit=new RateLimit(30);
            var shown=new List<double>();
            for(int i=0;i<fps*20;i++){
                double now=100+i/(double)fps+random.NextDouble()*(random.Next(20)==0?.025:.0015);
                if(limit.Allows(now))shown.Add(now);
            }
            double rate=shown.Count/20.0;
            int busiest=shown.Max(from=>shown.Count(at=>at>=from&&at<from+1));
            if(fps<=30?shown.Count!=fps*20:rate is >30.2 or <28.5||busiest>32)wrong.Add($"{fps}: {rate:F1}, {busiest} in the busiest second");
        }
        Check(wrong.Count==0,"at any frame rate, the preview gets 30 frames a second or all there are",string.Join(", ",wrong));
    }
    /// <summary>Both renderers expect colors that already contain their alpha. A straight color would come out too bright on the native surface.</summary>
    static void ClearArtwork(){
        PixelTests.WriteArtwork();
        var solid=new Noel().Frame(1,false);
        Check(solid.All(p=>(p>>24&255)==255),"Noel: solid artwork stays solid");
        PixelTests.WriteArtwork(clear:true);
        var room=new Noel();
        var frame=room.Frame(1);
        Check(frame[0]==unchecked((int)0x80808080)&&frame[1279]==0,"Noel: clear parts of the artwork stay clear",$"{frame[0]:x8} {frame[1279]:x8}");
        int lit=frame[201*1280+234]>>24&255;
        Check(lit is >128 and <200,"Noel: the light of a lamp does not make clear artwork solid",lit);
        Check(frame.All(p=>{uint c=(uint)p,a=c>>24;return (c&255)<=a&&(c>>8&255)<=a&&(c>>16&255)<=a;}),"Noel: no color is stronger than its alpha");
        var shown=new int[frame.Length];
        room.Image.CopyPixels(shown,1280*4,0);
        Check(room.Image.Format==PixelFormats.Pbgra32&&shown.SequenceEqual(frame),"Noel: WPF and the native surface get the same picture",room.Image.Format);
        foreach(var file in new[]{Noel.Source,Autumn.Source})Directory.Delete(Path.GetDirectoryName(file)!,true);
    }

    [System.Runtime.InteropServices.DllImport("user32")]static extern nint GetDesktopWindow();
    static void Displays(){
        Check(Display.Known(0x400000,144)==144&&Display.Known(0x400000,0)==null&&Display.Known(0x400000,1)==null&&Display.Known(0,144)==null,"a refresh rate counts only when Windows gives a real one");
        MainWindow.RectI At(int left,int top,int right,int bottom)=>new(){left=left,top=top,right=right,bottom=bottom};
        var display=At(1920,0,3840,1080);
        Check(Display.Mostly(At(2000,50,3000,900),display)&&Display.Mostly(At(1912,-8,3848,1088),display),"a window on one display, also a maximized one");
        Check(!Display.Mostly(At(1400,50,2400,900),display)&&!Display.Mostly(At(0,0,900,900),display)&&!Display.Mostly(At(2000,50,2000,900),display),"a window on two displays, on another one or without a size");
        Check(Display.Hz(0)==null&&Display.WorkArea(0)==null,"no window, no refresh rate and no room",Display.Hz(0));
        // 662 units on displays of 1080 and 768 pixels with a taskbar of 48 units, also above and below the first display.
        foreach(var (pixels,scale,above,height) in new[]{(1080,1.0,0,662.0),(1080,1.25,0,662),(1080,1.5,0,662),(1080,1.75,0,569.1),(1080,2.0,0,492),(768,1.25,0,566.4),(768,1.5,0,464),(1080,1.75,-1080,569.1),(1080,1.75,1080,569.1)}){
            var area=At(0,above,1920,above+pixels-(int)(48*scale));
            double from=above/scale,to=(above+pixels)/scale-48;
            foreach(double top in new[]{from-300,from,from+40,to}){
                var fit=Display.Fit(662,top,area,scale);
                Check(Math.Abs(fit.height-height)<.1&&fit.top>=from-.001&&fit.top+fit.height<=to+.001&&(top<from||top+height>to||fit.top==top),
                    $"{pixels} pixels at {scale*100}%, display at {above}, window at {top:F0}: all of it is in view",fit);
            }
        }
        Check(Display.Hz(GetDesktopWindow()) is null or >1,"the first display has a real refresh rate or none",Display.Hz(GetDesktopWindow()));
        Console.WriteLine($"      first display: {Display.Hz(GetDesktopWindow())?.ToString()??"unknown"} Hz");
    }

    static void Limits(){
        foreach(var (requested,chosen,overlay,expensive,rate,name) in new[]{
            (120.0,false,true,false,120.0,"the overlay has the rate of the slider"),(120,true,true,true,120,"a chosen 120 counts although C# draws"),
            (120,false,true,true,60,"a start value of 120 becomes 60 while C# draws an expensive scene"),(45,false,true,true,45,"a lower one stays"),(60,true,true,true,60,"60 is 60"),
            (120,true,false,false,30,"the preview alone has 30"),(120,false,false,true,30,"also for an expensive scene"),(20,true,false,false,20,"or less"),
            (0,false,true,true,0,"0 stays 0 with an overlay"),(0,true,false,false,0,"and without one")})
            Check(Pace.Limit(requested,chosen,overlay,expensive)==rate,"rate: "+name,Pace.Limit(requested,chosen,overlay,expensive));
    }

    /// <summary>The frame clock with a made-up time, so that every change happens at an exact moment.</summary>
    static void Clock(){
        Pace At(double rate,bool overlay=true,bool gpu=true)=>new(rate,overlay,gpu,gpu);
        // Looks every tenth of a millisecond, as a pump that never comes late. Returns the times of the frames.
        List<double> Run(FrameClock clock,double from,double to,Func<double,Pace>? pace=null,Func<double,bool>? awake=null,bool native=true){
            var at=new List<double>();
            for(double now=from;now<to;now+=.0001){
                if(awake?.Invoke(now)==false)continue;
                if(pace!=null)clock.Set(pace(now),now);
                if(clock.Due(now)){at.Add(now);clock.Drawn(now,native);}
            }
            return at;
        }
        static double Longest(List<double> at)=>at.Zip(at.Skip(1),(a,b)=>b-a).Max();
        static double Shortest(List<double> at)=>at.Zip(at.Skip(1),(a,b)=>b-a).Min();

        foreach(double rate in new[]{1.0,5,30,60,120}){
            var steady=new FrameClock();
            steady.Start(At(rate),10);
            var at=Run(steady,10,20);
            Check(Math.Abs(at.Count-rate*10)<=1&&Math.Abs(steady.Measured(20)!.Value.drawn-rate)<rate*.01,$"clock: {rate} frames a second, drawn and measured",$"{at.Count}, {steady.Measured(20)}");
        }
        foreach(var (before,after) in new[]{(30.0,120.0),(120,30),(60,120),(120,60),(1,120),(5,30)}){
            // At any moment between two frames.
            var wrong=new List<string>();
            for(int part=0;part<10;part++){
                var clock=new FrameClock();
                double change=5+part/10.0/before;
                clock.Start(At(before),0);
                var at=Run(clock,0,8,now=>now<change?At(before):At(after));
                double last=at.Last(t=>t<change);
                var later=at.Where(t=>t>=change).ToList();
                // The first frame may keep the old time when that is nearer. From there on, the new interval counts.
                if(later[0]-change>1/after+.0002||later[0]-last<Math.Min(1/before,1/after)-.0002||Longest(later)>1/after+.0002||Shortest(later)<1/after-.0002)
                    wrong.Add($"{part}: first after {later[0]-change:F4}, then {Shortest(later):F4} to {Longest(later):F4}");
                if(Math.Abs(clock.Measured(8)!.Value.drawn-after)>after*.02)wrong.Add($"{part}: measured {clock.Measured(8)}");
            }
            Check(wrong.Count==0,$"clock: from {before} to {after} without a rush, a gap or an old number",string.Join("; ",wrong));
        }
        var late=new FrameClock();
        late.Start(At(120),0);
        var frames=Run(late,0,4,null,now=>now is <2 or >2.1);
        Check(Shortest(frames)>1/120.0-.0002&&frames.Count(t=>t is >2.09 and <2.2) is >=11 and <=13,"clock: after a break of a tenth of a second it goes on and makes up for nothing",$"{Shortest(frames):F4}, {frames.Count(t=>t is >2.09 and <2.2)}");
        late.Start(At(120),0);
        frames=Run(late,0,4,null,now=>now%.02 is >.003);
        Check(Math.Abs(frames.Count-4*120)<8,"clock: short delays cost no frames",frames.Count);
        var slow=new FrameClock();
        slow.Start(At(1),0);Run(slow,0,.5);
        slow.Soon();
        Check(slow.Due(.5),"clock: a missing picture does not wait for a slow rate");
        slow.Set(At(120),.5);
        Check(slow.Due(.5),"clock: also when the rate changes at the same moment");
        slow.Drawn(.5,true);
        Check(!slow.Due(.5083)&&slow.Due(.5085),"clock: and the next frame has its normal distance");

        var measured=new FrameClock();
        measured.Start(At(120),0);
        Run(measured,0,.4);
        Check(measured.Measured(.4)==null,"clock: no number before half a second");
        Run(measured,.4,4);
        Check(measured.Measured(4) is {} all&&Math.Abs(all.drawn-all.submitted)<.01,"clock: every frame reached the native surface",measured.Measured(4));
        foreach(var (now,what) in new[]{(At(120,overlay:false),"the overlay disappears"),(At(120),"it returns"),(At(120,gpu:false),"C# takes over")}){
            Check(measured.Set(now,4)&&measured.Measured(4)==null,"clock: a new measurement starts when "+what,measured.Measured(4));
            Run(measured,4,5);
        }
        Check(!measured.Set(At(120,gpu:false),5),"clock: and only then");
        measured.Start(At(60,gpu:false),0);
        Run(measured,0,4,native:false);
        Check(measured.Measured(4) is {submitted:0,drawn:>59 and <61},"clock: frames of WPF do not count as taken by the native surface",measured.Measured(4));
        Check(measured.Rate==60&&measured.Measured(9) is {drawn:>59},"clock: a finished number stays until the next one");
        measured.Stop();
        Check(measured.Rate==0&&measured.Measured(9)==null&&!measured.Due(99)&&!measured.Set(At(120),9),"clock: stopped, it has no rate, no number and no frame");
        measured.Start(At(120),20);
        Run(measured,20,21,null,now=>now<20.1);
        Check(measured.Measured(22) is {drawn:<8},"clock: frames that do not come show in the number",measured.Measured(22));
    }

    static void SavedSettings(string folder){
        Check(Settings.Load(folder)==null,"no settings file means defaults");
        foreach(bool opacity in new[]{true,false})foreach(bool fps in new[]{true,false}){
            var saved=new Settings(2,33,90,true,opacity,fps);
            saved.Save(folder);
            Check(Settings.Load(folder)==saved,$"settings survive a restart, opacity {(opacity?"chosen":"automatic")}, FPS {(fps?"chosen":"automatic")}",Settings.Load(folder));
            // Builds between 0.2.0 and 0.2.1 know one mark for both. Without it they may replace the values.
            Check(File.ReadAllLines(Path.Combine(folder,"options.txt")).Contains("values adjusted")==(opacity||fps),"a build from before that keeps what was chosen");
        }
        Check(File.ReadAllLines(Path.Combine(folder,"settings.txt")) is ["2","33","90"],"settings.txt keeps the three lines of 0.2.0");
        Check(Directory.GetFiles(folder,"*.tmp").Length==0,"no temporary settings files remain");
        new Settings(2,33,90,false,true,true).Save(folder);
        Check(Settings.Load(folder) is {AlwaysMove:false,OpacityChosen:true,FpsChosen:true},"motion override can be removed");
        File.WriteAllText(Path.Combine(folder,"settings.txt"),"1\n99\n500\n");
        Check(Settings.Load(folder)==new Settings(1,40,120,false,true,true),"saved values are limited to the slider range");
        foreach(var (line,known,chosen) in new[]{("4\n24\n30\n",true,false),("4\n30\n30\n",true,true),("5\n22\n30\n",true,false),("6\n22\n30\n",false,false)}){
            File.WriteAllText(Path.Combine(folder,"settings.txt"),line);
            File.Delete(Path.Combine(folder,"options.txt"));
            var loaded=Settings.Load(folder)!;
            Check((loaded.Known,loaded.OpacityChosen,loaded.FpsChosen,loaded.Fps)==(known,chosen,true,30)&&loaded.Scene==line[0]-'0',"settings of the Autumn and Noel build load as they are: "+line.Replace('\n',' '),loaded);
        }
        File.WriteAllText(Path.Combine(folder,"settings.txt"),"-1\n20\n30\n");
        Check(Settings.Load(folder) is {Scene:0},"a damaged scene number means Hearth");
        File.WriteAllText(Path.Combine(folder,"settings.txt"),"1\n");
        Check(Settings.Load(folder)==null,"damaged settings are ignored");
    }

    static void Backend(){
        var surface=new FakeSurface();
        int opened=0;
        var backend=new NativeBackend(_=>{opened++;return surface;});
        Check(backend.TryOpen(1,0)&&backend.Present([],1,1,1,0),"native surface opens and draws");
        surface.Fails=true;
        Check(!backend.Present([],1,1,1,10)&&!backend.IsOpen&&surface.Closed==1,"failed native frame closes the surface");
        Check(!backend.TryOpen(1,39)&&opened==1,"no retry before 30 seconds");
        Check(backend.TryOpen(1,40)&&opened==2,"one retry after 30 seconds");
        backend.Present([],1,1,1,40);backend.TryOpen(1,70);backend.Present([],1,1,1,70);
        Check(!backend.TryOpen(1,1000)&&opened==3,"retries end after three failures");
        backend.Reset();surface.Fails=false;
        Check(backend.TryOpen(1,1000)&&backend.Present([],1,1,1,1000),"a new request tries again");
        int missing=0;
        var none=new NativeBackend(_=>{missing++;throw new DllNotFoundException();});
        none.TryOpen(1,0);none.Reset();none.TryOpen(1,100);
        Check(missing==1&&!none.IsOpen,"a missing library is not searched again");
        var off=new NativeBackend(null);
        off.TryOpen(1,0);off.Reset();
        Check(!off.TryOpen(1,100)&&!off.IsOpen,"with --software, no native surface opens");

        // What the status says while C# draws. Yamada stands for every scene that the GPU can draw.
        PixelTests.WritePortrait(Yamada.Source,false);
        var yamada=new Yamada();
        Directory.Delete(Yamada.Folder,true);
        surface=new FakeSurface();
        backend=new(_=>surface);
        Check(!backend.DrawsScene&&backend.Fallback==null,"without a surface nothing is known yet",backend.Fallback);
        backend.TryOpen(1,0);
        Check(!backend.DrawsScene,"an open surface alone does not mean that the GPU draws");
        Check(backend.DrawsPortrait(yamada)&&backend.DrawsScene&&backend.Fallback==null,"the library took the scene, so the GPU draws",backend.Fallback);
        surface.Fails=true;surface.Why=new("swap->Present",5,null);
        backend.PresentPortrait([],1,1,1,1);
        Check(!backend.DrawsScene&&backend.Fallback=="failed: swap->Present gave 00000005, no device","a failed frame is the reason",backend.Fallback);
        backend.Close();
        Check(backend.Fallback?.StartsWith("failed")==true&&!backend.TryOpen(1,2),"it stays the reason for the next scene, until the next try",backend.Fallback);
        surface.Fails=false;surface.Why=null;
        backend.TryOpen(1,40);backend.DrawsPortrait(yamada);backend.PresentPortrait([],1,1,1,40);
        Check(backend.DrawsScene&&backend.Fallback==null,"and is gone when the GPU draws again",backend.Fallback);
        surface.PixelsOnly=true;surface.Why=new("only a software device",0,null);
        backend.Close();backend.TryOpen(1,41);
        Check(!backend.DrawsPortrait(yamada)&&backend.Present([],1,1,1,41)&&!backend.DrawsScene&&backend.Fallback=="does not draw this scene by itself: only a software device, no device",
            "finished pictures on an open surface come from C#",backend.Fallback);
        backend.Close();
        Check(backend.Fallback==null,"what a scene could not do says nothing about the next one",backend.Fallback);
        surface.PixelsOnly=false;surface.Why=null;
        for(int i=0;i<NativeBackend.Tries;i++){surface.Fails=false;backend.TryOpen(1,100+i*31);backend.DrawsPortrait(yamada);surface.Fails=true;backend.PresentPortrait([],1,1,1,100+i*31);}
        surface.Fails=false;
        backend.Reset();
        Check(backend.Fallback==null&&backend.TryOpen(1,300)&&backend.DrawsPortrait(yamada),"asking for the overlay again forgets old reasons",backend.Fallback);
        for(int i=0;i<NativeBackend.Tries;i++){
            surface.Fails=false;backend.TryOpen(1,400+i*31);backend.DrawsPortrait(yamada);surface.Fails=true;backend.PresentPortrait([],1,1,1,400+i*31);
            surface.Fails=false;backend.TryOpen(1,431+i*31);backend.Present([],1,1,1,431+i*31);backend.Close();
        }
        backend.TryOpen(1,600);
        Check(!backend.DrawsPortrait(yamada)&&backend.Present([],1,1,1,600)&&backend.Fallback=="failed 3 times with this scene","a scene that keeps failing says so",backend.Fallback);
        surface=new FakeSurface{Layouts=false};
        backend=new(_=>surface);
        Check(!backend.TryOpen(1,0,true)&&backend.Fallback=="library too old for this scene","an old library is a reason",backend.Fallback);
        backend.Close();
        Check(backend.TryOpen(1,0)&&backend.DrawsPortrait(yamada)&&backend.Fallback==null,"but not for the scenes it knows",backend.Fallback);
        backend.Close();backend.TryOpen(1,0,true);
        Check(backend.Fallback=="library too old for this scene","and again for the others",backend.Fallback);
        backend=new(_=>null);
        backend.TryOpen(1,0);
        Check(backend.Fallback?.StartsWith("did not open: ")==true,"a surface that does not open is a reason",backend.Fallback);
        none.Close();off.Close();
        Check(none.Fallback=="no usable library"&&off.Fallback=="software mode","a missing library and software mode stay reasons",$"{none.Fallback}, {off.Fallback}");

        // What "--measure" writes down when a display or a driver causes trouble.
        var told=new List<string>();
        backend=new(_=>surface){Report=told.Add};
        const int Lost=unchecked((int)0x887A0005),Hung=unchecked((int)0x887A0006),Memory=unchecked((int)0x8007000E);
        surface.Why=new("swap->Present",Lost,Hung);
        backend.TryOpen(1,0);surface.Fails=true;backend.Present([],1,1,1,1);surface.Fails=false;
        backend.TryOpen(1,31);backend.Close();backend.Close();
        Check(told is ["opened","failed: swap->Present gave 887A0005, device 887A0006","closed","opened","closed"],"a failure is reported with its step and the error codes of Windows",string.Join(" | ",told));
        // Failures that nobody sees, because something else takes over.
        var snow=new Torii();
        foreach(var (why,text) in new (Failure?,string)[]{
            (new("device->CreateTexture2D",Memory,0),"device->CreateTexture2D gave 8007000E, device 00000000"),
            (new("a picture with clear places",0,0),"a picture with clear places, device 00000000"),
            (new(null,0,Hung),"no failed call known, device 887A0006"),
            (new("D3D11CreateDevice",Lost,null),"D3D11CreateDevice gave 887A0005, no device"),
            (null,"reason unknown, this library does not tell")}){
            told.Clear();surface.Why=why;
            backend.TryOpen(1,100);surface.Fails=true;
            bool taken=backend.DrawsSnow(snow)||backend.DrawsSnow(snow);
            backend.Place(2,2,1);backend.Place(3,3,1);
            backend.Preview(0,0,true);backend.Preview(0,0,true);
            surface.Dead=true;bool lost=backend.Lost(100);
            surface.Dead=surface.Fails=false;backend.Reset();
            Check(!taken&&lost&&told.SequenceEqual(["opened","does not draw this scene by itself: "+text,"the picture did not take the new size: "+text,"no copy for the preview: "+text,"failed: "+text,"closed"]),
                "every kind of failure says what is known, once: "+text,string.Join(" | ",told));
        }
        // Codex can be on another display by the second time, and the line has the place.
        told.Clear();
        backend=new(_=>null){Report=told.Add};
        backend.TryOpen(1,0);backend.TryOpen(1,1);backend.TryOpen(1,30);backend.Reset();backend.TryOpen(1,31);
        Check(told.Count==3&&told.All(t=>t.StartsWith("did not open: ")),"every try that does not open a surface is reported",string.Join(" | ",told));
        backend=new(_=>surface){Report=told.Add};
        told.Clear();surface.Layouts=false;
        backend.TryOpen(1,200,true);
        Check(told is ["opened","library too old for this scene","closed"],"a library that is too old is reported",string.Join(" | ",told));
        surface.Layouts=true;
    }

    static void Portrait(){
        // The GPU adds up waves instead of calling Motion. Both must give the same movement.
        var waves=Yamada.Waves();
        double most=0;
        for(double t=.05;t<Math.Tau;t+=.31)for(int v=0;v<Yamada.Nodes;v++)for(int u=0;u<Yamada.Nodes;u++){
            double x=0,y=0;
            for(int slice=0;slice<Yamada.WaveSlices;slice++){
                int k=(slice+1)/2,at=((slice*Yamada.Nodes+v)*Yamada.Nodes+u)*2;
                double weight=slice==0?1:slice%2==1?Math.Cos(k*t):Math.Sin(k*t);
                x+=waves[at]*weight;y+=waves[at+1]*weight;
            }
            var (dx,dy)=Yamada.Motion(u*Yamada.Block,v*Yamada.Block,t);
            most=Math.Max(most,Math.Max(Math.Abs(dx-x),Math.Abs(dy-y)));
        }
        Check(most<1e-5,"the waves for the GPU repeat Motion",most);

        PixelTests.WritePortrait(Yamada.Source,false);
        var scene=new Yamada();
        Directory.Delete(Yamada.Folder,true);
        var surface=new FakeSurface();
        var backend=new NativeBackend(_=>surface);
        Check(!backend.DrawsPortrait(scene)&&surface.Loads==0,"no surface, no portrait on the GPU");
        backend.TryOpen(1,0);
        Check(backend.DrawsPortrait(scene)&&backend.DrawsPortrait(scene)&&surface.Loads==1,"the portrait is uploaded once",surface.Loads);
        surface.Fails=true;
        Check(!backend.PresentPortrait([],1,1,-1,5)&&!backend.IsOpen&&surface.Closed==1&&!backend.TryOpen(1,34),"a failed portrait frame closes the surface and waits");
        surface.Fails=false;
        Check(backend.TryOpen(1,35)&&backend.DrawsPortrait(scene)&&surface.Loads==2,"a new surface gets the portrait again",surface.Loads);
        surface.PixelsOnly=true;backend.Close();backend.TryOpen(1,40);
        Check(!backend.DrawsPortrait(scene)&&!backend.DrawsPortrait(scene)&&surface.Loads==3&&backend.IsOpen&&backend.Present([],1,1,-1,41),
            "a surface without portrait support still shows finished pixels",surface.Loads);
        surface.PixelsOnly=false;backend.Reset();
        Check(backend.DrawsPortrait(scene)&&surface.Loads==4,"a new request tries the portrait again",surface.Loads);
        // A driver that draws for a while and then fails, every time.
        for(int i=0;i<NativeBackend.Tries;i++){
            double now=100+i*100;
            backend.TryOpen(1,now);
            Check(backend.DrawsPortrait(scene)&&backend.PresentPortrait([],1,1,-1,now),$"GPU attempt {i+1} draws");
            surface.Fails=true;backend.PresentPortrait([],1,1,-1,now+1);surface.Fails=false;
        }
        Check(backend.TryOpen(1,900)&&!backend.DrawsPortrait(scene)&&backend.Present([],1,1,-1,900),"after three failures the CPU draws on the native surface");
        backend.Reset();
        Check(backend.DrawsPortrait(scene),"a new request ends that");
        for(int i=1;i<=2*NativeBackend.Tries;i++){
            double now=1000+i*(NativeBackend.SceneSeconds+1);
            surface.Fails=true;backend.PresentPortrait([],1,1,-1,now);surface.Fails=false;
            backend.TryOpen(1,now+NativeBackend.RetrySeconds);
            backend.PresentPortrait([],1,1,-1,now+NativeBackend.RetrySeconds);
        }
        Check(backend.DrawsPortrait(scene),"rare failures do not add up");

        // A driver that shows one frame, then dies while nothing is drawn, every time.
        backend=new(_=>surface);
        int drawn=0,shown=0;
        for(int i=0;i<10;i++){
            double now=i*NativeBackend.RetrySeconds*1.1;
            surface.Dead=false;
            if(backend.TryOpen(1,now)){
                if(backend.DrawsPortrait(scene)){drawn++;backend.PresentPortrait([],1,1,-1,now);}
                else if(backend.Present([],1,1,-1,now)){shown++;continue;}
            }
            surface.Dead=true;
            Check(backend.Lost(now+1),"a lost device is noticed");
        }
        surface.Dead=false;
        Check(drawn==NativeBackend.Tries&&shown>0,"a scene that kills the device every time ends on the CPU",$"{drawn} GPU frames, {shown} CPU frames");
        var snow=new Torii();
        backend.Close();backend.TryOpen(1,5000);
        Check(backend.DrawsSnow(snow),"failures of one scene do not count for another");
    }

    /// <summary>Noel and Autumn on the GPU: one upload, failures counted apart, and pictures that come back from the file.</summary>
    static void Art(){
        PixelTests.WriteArtwork();
        Artwork room=new Noel(),garden=new Autumn();
        foreach(var (number,art,other) in new[]{(4,room,garden),(5,garden,room)}){
            string name=MainWindow.SceneIds[number];
            var before=(int[])art.Frame(3,false).Clone();
            var surface=new FakeSurface{PixelsOnly=true};
            var backend=new NativeBackend(_=>surface);
            Check(!backend.DrawsArt(number,art)&&surface.ArtLoads==0,$"{name}: no surface, nothing on the GPU");
            backend.TryOpen(1,0);
            Check(!backend.DrawsArt(number,art)&&!backend.DrawsArt(number,art)&&surface.ArtLoads==1,$"{name}: a surface without GPU support is asked once",surface.ArtLoads);
            surface.PixelsOnly=false;backend.Reset();
            Check(backend.DrawsArt(number,art)&&backend.DrawsArt(number,art)&&surface.ArtLoads==2,$"{name}: the picture is uploaded once",surface.ArtLoads);
            art.Rest();
            int count=art.Arrange(3);
            Check(count>60&&art.Rests&&backend.PresentArt(art.Placed,count,1,1,1,1),$"{name}: the GPU frames need no picture in C#",count);
            Check(art.Frame(3,false).SequenceEqual(before)&&!art.Rests,$"{name}: C# can still draw the same frame");
            // A driver that fails with this scene every time.
            for(int i=0;i<NativeBackend.Tries;i++){
                double now=100+i*100;
                backend.TryOpen(1,now);
                Check(backend.DrawsArt(number,art)&&backend.PresentArt([],1,1,1,1,now),$"{name}: GPU attempt {i+1} draws");
                surface.Fails=true;backend.PresentArt([],1,1,1,1,now+1);surface.Fails=false;
            }
            Check(backend.TryOpen(1,900)&&!backend.DrawsArt(number,art)&&backend.Present([],1,1,1,900),$"{name}: after three failures C# draws on the native surface");
            backend.Close();backend.TryOpen(1,901);
            Check(backend.DrawsArt(9-number,other),$"{name}: its failures do not count for the other scene");
        }
        foreach(var file in new[]{Noel.Source,Autumn.Source})Directory.Delete(Path.GetDirectoryName(file)!,true);
        foreach(var art in new[]{room,garden}){
            art.Rest();
            var frame=art.Frame(3,false);
            Check(frame.All(p=>(p>>24&255)==255)&&frame.Distinct().Count()>100,"without its file, the scene goes on over black",art.GetType().Name);
        }
    }

    static void PauseReasons(){
        Check(Pauses.Reason(false,false,false,false,false)==null,"nothing pauses by default");
        Check(Pauses.Reason(false,false,true,false,false)=="battery-saver"&&Pauses.Reason(false,false,true,true,true)==null,"battery saver can be overridden");
        Check(Pauses.Reason(false,false,false,true,false)=="reduced-motion","reduced motion pauses");
        Check(Pauses.Reason(true,true,false,false,true)=="locked"&&Pauses.Reason(false,true,false,false,true)=="display-off","lock and dark display always pause");
        using(var real=new Pauses(true))Check(real.Start(),"Windows accepts both power notifications");
        using var pauses=new Pauses(false);
        int changes=0;
        pauses.Changed+=()=>changes++;
        pauses.OnSession(SessionSwitchReason.SessionLock);
        bool locked=pauses.Locked;
        pauses.OnSession(SessionSwitchReason.SessionUnlock);
        Check(locked&&!pauses.Locked&&changes==2,"session lock and unlock are reported",changes);
    }

    static void Flattening(){
        // Empty, half-transparent white, opaque red.
        var pixels=new[]{0,unchecked((int)0x80808080),unchecked((int)0xffff0000)};
        var flat=MainWindow.Flatten(BitmapSource.Create(3,1,96,96,PixelFormats.Pbgra32,null,pixels,12),0x101C2B);
        var result=new int[3];
        flat.CopyPixels(result,12,0);
        Check(flat.Format==PixelFormats.Bgr32&&(result[0]&0xffffff)==0x101C2B&&(result[1]&0xffffff)==0x888E95&&(result[2]&0xffffff)==0xff0000,
            "transparent preview is placed on the Yukimi color",string.Join(" ",result.Select(v=>v.ToString("X8"))));
    }
}
