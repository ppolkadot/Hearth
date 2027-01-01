using System.Runtime.InteropServices;
using static Hearth.Program;

namespace Hearth;

static class Checks
{
    public static void Run(string root){
        // test_control.py checks the same value, so both sides agree on the private names.
        Check(Host.Suffix(@"C:\Hearth Test")==".ab4f9f29cdde",@"suffix for C:\Hearth Test",Host.Suffix(@"C:\Hearth Test"));
        RenderGate.Verify();
        Displays();
        Limits();
        Clock();
        SavedSettings(Path.Combine(root,"settings-test"));
        PreviewRate();
    }

    [DllImport("user32")]static extern nint GetDesktopWindow();
    static void Displays(){
        Check(Display.Known(0x400000,144)==144&&Display.Known(0x400000,0)==null&&Display.Known(0x400000,1)==null&&Display.Known(0,144)==null,"a refresh rate counts only when Windows gives a real one");
        RectI At(int left,int top,int right,int bottom)=>new(){left=left,top=top,right=right,bottom=bottom};
        var display=At(1920,0,3840,1080);
        Check(Display.Mostly(At(2000,50,3000,900),display)&&Display.Mostly(At(1912,-8,3848,1088),display),"a window on one display, also a maximized one");
        Check(!Display.Mostly(At(1400,50,2400,900),display)&&!Display.Mostly(At(0,0,900,900),display)&&!Display.Mostly(At(2000,50,2000,900),display),"a window on two displays, on another one or without a size");
        Check(Display.Hz(0)==null&&Display.WorkArea(0)==null,"no window, no refresh rate and no room",Display.Hz(0));
        // The controller wants 590 x 662 units. Displays of 1080 and 768 pixels with a taskbar of 48 units, also above and below the first display.
        foreach(var (pixels,scale,above,height) in new[]{(1080,1.0,0,662.0),(1080,1.25,0,662),(1080,1.5,0,662),(1080,1.75,0,569.1),(1080,2.0,0,492),(768,1.25,0,566.4),(768,1.5,0,464),(1080,1.75,-1080,569.1),(1080,1.75,1080,569.1)})
            InView($"{pixels} pixels high at {scale*100}%, display at {above}",662,above,above+pixels-(int)(48*scale),scale,height);
        // Displays that stand upright, small ones, and a large scale. Also left and right of the first display.
        foreach(var (pixels,scale,beside,width) in new[]{(1920,1.0,0,590.0),(1080,1.0,0,590),(1080,1.75,0,590),(1080,2.0,0,540),(1024,1.75,0,585.1),(1080,2.25,0,480),(800,1.5,0,533.3),(1080,2.0,-1080,540),(1080,2.0,1920,540),(1080,2.25,-3000,480)})
            InView($"{pixels} pixels wide at {scale*100}%, display at {beside}",590,beside,beside+pixels,scale,width);
        static void InView(string name,double wanted,int first,int last,double scale,double size){
            double from=first/scale,to=last/scale;
            foreach(double start in new[]{from-300,from,from+40,to}){
                var fit=Display.Fit(wanted,start,first,last,scale);
                Check(Math.Abs(fit.size-size)<.1&&fit.start>=from-.001&&fit.start+fit.size<=to+.001&&(start<from||start+size>to||fit.start==start),$"{name}, window at {start:F0}: all of it is in view",fit);
            }
        }
        // Pixels divided by a scale are rarely exact. That must not matter when the window takes all the room there is.
        var failed=new List<string>();
        foreach(double scale in new[]{1.0,1.1,1.25,1.5,1.75,2,2.25,2.5,3,3.5})for(int first=-4000;first<=4000;first+=37)foreach(int room in new[]{0,1,480,720,768,1032,1080})
            try{
                var fit=Display.Fit(3000,0,first,first+room,scale);
                if(Math.Abs(fit.start-first/scale)>.001||Math.Abs(fit.size-room/scale)>.001)failed.Add($"{first} + {room} at {scale}: {fit}");
            }catch(ArgumentException){failed.Add($"{first} + {room} at {scale}: no answer");}
        Check(failed.Count==0,"a display that is too small gets a window of its own size, at any place and scale",$"{failed.Count} wrong, such as {string.Join("; ",failed.Take(3))}");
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

        // The window thread was busy: several frames are overdue when the rate becomes lower. They must not come as one extra frame.
        var busy=new List<string>();
        foreach(var (before,after) in new[]{(120.0,30.0),(120,60),(60,30),(30,120),(120,1)})foreach(double delay in new[]{.02,.05,.2,1.5}){
            var clock=new FrameClock();
            clock.Start(At(before),0);
            clock.Drawn(0,true);
            clock.Set(At(after),delay);
            if(!clock.Due(delay)&&delay>=1/before)busy.Add($"{before} to {after} after {delay}: nothing due");
            var at=Run(clock,delay,delay+3);
            if(Shortest(at)<1/after-.0002||Longest(at)>1/after+.0002)busy.Add($"{before} to {after} after {delay}: {Shortest(at):F4} to {Longest(at):F4}");
        }
        Check(busy.Count==0,"clock: a new rate after a delay brings one frame at once and then its own distance",string.Join("; ",busy));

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

    /// <summary>The preview must not run faster than it says, and not lose frames at a rate just at the limit.</summary>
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
}
