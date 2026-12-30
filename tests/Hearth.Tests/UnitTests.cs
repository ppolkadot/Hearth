using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static Hearth.Tests;

namespace Hearth;

sealed class FakeSurface:IFrameSurface
{
    /// <summary>Stands for an old driver or an old library: finished pixels work, the GPU version of Yamada does not.</summary>
    public bool PixelsOnly;
    public bool Fails;
    /// <summary>Lost while nothing is drawn, as after a driver restart.</summary>
    public bool Dead;
    public bool Alive()=>!Dead;
    /// <summary>False stands for a library from before Noel and Autumn.</summary>
    public bool Layouts{get;set;}=true;
    /// <summary>Like the real one: a request, then the picture with the next call. The picture is the number of the frame.</summary>
    public int Previews,Waits;
    public bool NoPreview;
    bool requested;
    public int Preview(nint target,int stride,bool wait){
        if(NoPreview)return -1;
        if(!wait&&(requested=!requested))return 0;
        if(wait)Waits++;
        Previews++;
        System.Runtime.InteropServices.Marshal.WriteInt32(target,unchecked((int)0xff000000)|PortraitFrames);
        return 1;
    }
    /// <summary>Frames counts both kinds, PortraitFrames only those that the GPU draws itself.</summary>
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
    public void Dispose()=>Closed++;
}

static class UnitTests
{
    public static void Run(string root){
        // test_control.py checks the same value, so both sides agree on the private names.
        Check(Host.Suffix(@"C:\Hearth Test")==".ab4f9f29cdde",@"suffix for C:\Hearth Test",Host.Suffix(@"C:\Hearth Test"));
        RenderGate.Verify();
        SavedSettings(Path.Combine(root,"settings-test"));
        Backend();
        Portrait();
        PauseReasons();
        Flattening();
        Masks();
        Placements();
        FrameTimes(Path.Combine(root,"frames-test"));
        LockedLog(Path.Combine(root,"frames-locked"));
    }

    /// <summary>The fallback must fade out where the native renderer does. The formulas are those of Surface::init.</summary>
    static void Masks(){
        const int w=1280,h=720;
        double Yukimi(double x,double y){double r=Math.Sqrt(Math.Pow((x-.5)/.41,2)+Math.Pow((y-.5)/.59,2));return 255*Math.Clamp(r<.53?r*.089:.047+(r-.53)*2.028,0,1);}
        foreach(var (scene,native) in new (int,Func<double,double,double>)[]{
    /// <summary>Of 255, for every pixel. A difference that nobody sees while the fallback takes over.</summary>
    internal const int MaskLimit=3;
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
        log.Woke(1.016,1.0165);log.Tracked(.0005);
        log.Frame(1.017,1.018,3,new(_=>null));
        log.Save();
        var lines=File.ReadAllLines(Path.Combine(folder,"frames.csv"));
        Check(lines is [_,"1.0000,0.00,0.00,0.00,2.00,0.00,0.00,3,0,0,0","1.0170,0.50,0.50,0.50,1.00,0.00,17.00,3,0,0,0"],"frame times split the wait, the queue and the drawing",string.Join(" | ",lines));
    }

    static void LockedLog(string folder){
        Directory.CreateDirectory(folder);
        using var open=new FileStream(Path.Combine(folder,"frames.csv"),FileMode.Create,FileAccess.Write,FileShare.None);
        var log=new FrameLog(folder);
        log.Frame(1,1.002,3,new(_=>null));
        log.Save("60 fps");
        for(int i=0;i<100&&!File.Exists(Path.Combine(folder,"fps.log"));i++)Thread.Sleep(20);
        Check(open.Length==0&&File.Exists(Path.Combine(folder,"fps.log")),"--measure works while another program holds the file");
    }

    static void SavedSettings(string folder){
        Check(Settings.Load(folder)==null,"no settings file means defaults");
        new Settings(2,33,90,true,true).Save(folder);
        Check(Settings.Load(folder)==new Settings(2,33,90,true,true),"settings survive a restart");
        Check(File.ReadAllLines(Path.Combine(folder,"settings.txt")) is ["2","33","90"],"settings.txt keeps the three lines of 0.2.0");
        Check(Directory.GetFiles(folder,"*.tmp").Length==0,"no temporary settings files remain");
        new Settings(2,33,90,false,true).Save(folder);
        Check(Settings.Load(folder) is {AlwaysMove:false,Adjusted:true},"motion override can be removed");
        Check(!new Settings(2,27,120,false,true).Untouched&&new Settings(2,27,120,false,false).Untouched,"chosen values count even when they equal the defaults");
        File.WriteAllText(Path.Combine(folder,"settings.txt"),"1\n99\n500\n");
        Check(Settings.Load(folder)==new Settings(1,40,120,false,true),"saved values are limited to the slider range");
        foreach(var (line,known,untouched) in new[]{("4\n24\n30\n",true,true),("4\n30\n30\n",true,false),("5\n22\n30\n",true,true),("6\n22\n30\n",false,false)}){
            File.WriteAllText(Path.Combine(folder,"settings.txt"),line);
            File.Delete(Path.Combine(folder,"options.txt"));
            var loaded=Settings.Load(folder)!;
            Check((loaded.Known,loaded.Untouched)==(known,untouched)&&loaded.Scene==line[0]-'0',"settings of the Autumn and Noel build load as they are: "+line.Replace('\n',' '),loaded);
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
