using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Hearth.Tests;

namespace Hearth;

/// <summary>
/// Compares each scene on the GPU with its C# version, the reference. Run: Hearth.Tests.exe pixels [output folder] [library].
/// It needs a graphics device, or the library from "build-native.cmd warp". It draws into the back buffer only, so nothing appears on the screen.
/// </summary>
static class PixelTests
{
    const int W=1280,H=720,N=736,Times=20,ArtTimes=72;
    // Bias: a small error in one direction is no visible difference either, but it means that some step rounds wrongly.
    const double Share=.999,Bias=.05;
    const int Near=2,Most=16;
    [DllImport("HearthSurface")]static extern nint OpenSurface(nint hwnd);
    [DllImport("HearthSurface")]static extern int LoadPortrait(nint surface,int[] cutout,int[] back,float[] waves);
    [DllImport("HearthSurface")]static extern int CaptureSurface(nint surface,int[]? pixels,float[]? frame,int alpha,int[] result);
    [DllImport("HearthSurface")]static extern int LoadSnow(nint surface,int[] back,int[] glyphs,int count);
    [DllImport("HearthSurface")]static extern int CaptureSnow(nint surface,int[] cells,int count,int alpha,int[] result);
    [DllImport("HearthSurface")]static extern int LoadArt(nint surface,int scene,int[] back,int[] table);
    [DllImport("HearthSurface")]static extern int CaptureArt(nint surface,int[] placed,int count,int alpha,int[] result);
    [DllImport("HearthSurface")]static extern int CopyPreview(nint surface,int[] target,int stride,int wait);
    [DllImport("HearthSurface")]static extern void SurfacePlacement(int w,int h,int alpha,float[] result);
    [DllImport("HearthSurface")]static extern void CloseSurface(nint surface);
    [DllImport("HearthSurface")]static extern int DrawSurface(nint surface,int[] pixels,int w,int h,int alpha);
    struct Told{public nint Step;public int Code,Device,Known;}
    [DllImport("HearthSurface")]static extern void SurfaceFailure(nint surface,out Told told);
    [DllImport("HearthSurface")]static extern int PlaceSurface(nint surface,int w,int h,int alpha);

    /// <summary>
    /// A made-up figure on white paper. It has a ragged outline, soft color, single dark lines, and a patch of noise,
    /// which is the hardest case for sampling. Half covers about half of the picture, full nearly all of it.
    /// </summary>
    public static void WritePortrait(string file,bool full){
        var random=new Random(7);
        var pixels=new int[N*N];
        for(int y=0;y<N;y++)for(int x=0;x<N;x++){
            double ragged=9*Math.Sin(x*.21)+7*Math.Sin(y*.17)+4*Math.Sin(y*.9);
            double rx=full?500:250,ry=full?560:360;
            double r=Math.Pow((x-400+ragged)/rx,2)+Math.Pow((y-430+ragged)/ry,2);
            if(r>1){pixels[y*N+x]=-1;continue;}
            int red=(int)(150+80*Math.Sin(x*.013)),green=(int)(100+70*Math.Cos(y*.017)),blue=(int)(90+60*Math.Sin((x+y)*.011));
            if((x+y/3)%23==0)red=green=blue=25;
            if(x is >300 and <420&&y is >330 and <430)(red,green,blue)=(random.Next(230),random.Next(230),random.Next(230));
            pixels[y*N+x]=unchecked((int)0xff000000)|red<<16|green<<8|blue;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Save(file,pixels,N,N,PixelFormats.Bgr32);
    }
    static void Save(string file,int[] pixels,int w,int h,PixelFormat format){
        // PNG data under the fixed file name. Hearth looks at the content, not at the extension.
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,h,96,96,format,null,pixels,w*4)));
        using var stream=File.Create(file);
        png.Save(stream);
    }

    readonly record struct Difference(double Near,int Most,double Mean,double Exact){
        public bool Good=>Near>=Share&&Most<=PixelTests.Most&&Math.Abs(Mean)<=Bias;
        public override string ToString()=>$"{Near:P4} within {PixelTests.Near}, max {Most}, mean {Mean:+0.0000;-0.0000}, exact {Exact:P2}";
    }
    /// <summary>Compares the first channels: 3 without alpha, which is always full before mask and opacity, or 4.</summary>
    static Difference Compare(int[] expected,int[] actual,int channels){
        long near=0,exact=0,sum=0;int most=0;
        for(int i=0;i<expected.Length;i++){
            if(expected[i]==actual[i]){exact+=channels;near+=channels;continue;}
            for(int shift=0;shift<channels*8;shift+=8){
                int d=(actual[i]>>shift&255)-(expected[i]>>shift&255);
                sum+=d;d=Math.Abs(d);
                if(d==0)exact++;
                if(d<=PixelTests.Near)near++;
                most=Math.Max(most,d);
            }
        }
        double all=expected.Length*(double)channels;
        return new(near/all,most,sum/all,exact/all);
    }

    public static void Run(string? output,string? library){
        if(library!=null)NativeLibrary.SetDllImportResolver(typeof(PixelTests).Assembly,(_,_,_)=>NativeLibrary.Load(Path.GetFullPath(library)));
        if(output!=null)Directory.CreateDirectory(output);
        var log=new List<string>();
        using var window=new HwndSource(new HwndSourceParameters("Hearth pixel test"){WindowStyle=0,Width=W,Height=H,PositionX=-20000,PositionY=-20000});
        nint surface=OpenSurface(window.Handle);
        Check(surface!=0,"a graphics device is available");
        if(surface==0)return;
        try{
            NoSize(surface);
            Reopen();
            Snow(surface,log);
            Covers(surface);
            Art(surface,log,output);
            InTurn(surface);
            foreach(bool full in new[]{false,true}){
                WritePortrait(Yamada.Source,full);
                var scene=new Yamada();
                string fixture=full?"full":"half";
                Check(LoadPortrait(surface,scene.Cutout,scene.Back,Yamada.Waves())!=0,$"{fixture}: the device accepts the scene",Marshal.GetLastPInvokeErrorMessage());
                // Common, wide and narrow windows.
                foreach(var (w,h) in new[]{(1280,720),(2560,1080),(900,1000)}){
                    Difference scenes=new(1,0,0,0),shown=scenes;
                    for(int i=0;i<Times;i++){
                        double time=i*10.0/Times+.037,aspect=w/(double)h;
                        var expected=(int[])scene.Frame(time,false,aspect).Clone();
                        var data=scene.FrameData(time,aspect);
                        var actual=new int[W*H];
                        // Before edge mask and opacity.
                        bool ok=CaptureSurface(surface,null,data,0,actual)!=0;
                        var plain=Compare(expected,actual,3);
                        if(plain.Most>scenes.Most&&output!=null){
                            Save(Path.Combine(output,$"{fixture}-{w}x{h}-cpu.png"),expected,W,H,PixelFormats.Bgr32);
                            Save(Path.Combine(output,$"{fixture}-{w}x{h}-gpu.png"),actual,W,H,PixelFormats.Bgr32);
                        }
                        // As the overlay shows it, at the opacity of 23% that Hearth starts with, then at 100%.
                        var composed=plain;
                        foreach(int alpha in new[]{-58,-256}){
                            var copied=new int[W*H];
                            ok&=CaptureSurface(surface,expected,null,alpha,copied)!=0&&CaptureSurface(surface,null,data,alpha,actual)!=0;
                            var d=Compare(copied,actual,4);
                            composed=alpha==-58?d:Worse(composed,d);
                        }
                        log.Add($"{fixture} {w}x{h} t={time:F3}  scene: {plain}  shown: {composed}");
                        if(!ok)plain=composed=new(0,255,0,0);
                        scenes=i==0?plain:Worse(scenes,plain);
                        shown=i==0?composed:Worse(shown,composed);
                    }
                    Check(scenes.Good,$"{fixture} {w}x{h}: scene",scenes);
                    Check(shown.Good,$"{fixture} {w}x{h}: with mask and opacity",shown);
                    Console.WriteLine($"      scene {scenes}\n      shown {shown}");
                    log.Add($"{fixture} {w}x{h} worst  scene: {scenes}  shown: {shown}");
                }
                // The comparison has to notice a frame that is only one sixtieth of a second late.
                var late=new int[W*H];
                CaptureSurface(surface,null,scene.FrameData(3+1/60.0,W/(double)H),0,late);
                var off=Compare(scene.Frame(3,false,W/(double)H),late,3);
                Check(!off.Good,$"{fixture}: a late frame is noticed",off);
                log.Add($"{fixture} control, 1/60 s late: {off}");
                // The controller shows the same scene, without mask and opacity. Its picture has to be opaque.
                int[] preview=new int[W*H],later=new int[W*H];
                bool filled=CopyPreview(surface,preview,W*4,1)==1;
                int calls=1;
                while(CopyPreview(surface,later,W*4,0)==0&&calls<2000){calls++;Thread.Sleep(1);}
                Check(filled&&preview.Zip(late).All(p=>p.First==(p.Second|unchecked((int)0xff000000)))&&later.SequenceEqual(preview),
                    $"{fixture}: the controller preview is the finished scene",$"{calls} calls");
                // The copy that was asked for before the next frame may still show the one before. The copy after it has to be new.
                CaptureSurface(surface,null,scene.FrameData(7,W/(double)H),0,late);
                bool fresh=true;
                foreach(int wait in new[]{0,1}){
                    for(int copy=0;copy<2-wait;copy++)
                        for(calls=0;CopyPreview(surface,later,W*4,wait)==0&&calls<2000;calls++)Thread.Sleep(1);
                    fresh&=late.Zip(later).All(p=>(p.First|unchecked((int)0xff000000))==p.Second);
                    CaptureSurface(surface,null,scene.FrameData(8,W/(double)H),0,late);
                }
                Check(fresh&&!later.SequenceEqual(preview),$"{fixture}: the preview follows the next frames");
            }
        }finally{
            CloseSurface(surface);
            if(output!=null)File.WriteAllLines(Path.Combine(output,"pixels.txt"),log);
        }
    }
    /// <summary>While Codex is minimized, its window can have no size for a moment. Dividing by it would hand Windows a place that is not a number.</summary>
    static void NoSize(nint surface){
        var wrong=new List<string>();
        for(int scene=2;scene<6;scene++)foreach(var (w,h) in new[]{(0,0),(0,720),(1280,0),(-1,-1)}){
            var place=new float[6];
            SurfacePlacement(w,h,MainWindow.Packed(scene,20),place);
            if(!place.All(float.IsFinite))wrong.Add($"{MainWindow.SceneIds[scene]} {w}x{h}: {string.Join(" ",place)}");
        }
        Check(wrong.Count==0,"a window without a size gives no broken place",string.Join(", ",wrong));
        var picture=new int[W*H];
        int alpha=MainWindow.Packed(2,20);
        Check(PlaceSurface(surface,0,0,alpha)!=0&&DrawSurface(surface,picture,0,0,alpha)!=0&&DrawSurface(surface,picture,W,H,alpha)!=0,"and the surface goes on after it");
    }
    /// <summary>Windows allows one surface of this kind per window, so the next one can only open when nothing of the one before is left.</summary>
    static void Reopen(){
        using var window=new HwndSource(new HwndSourceParameters("Hearth pixel test"){WindowStyle=0,Width=W,Height=H,PositionX=-20000,PositionY=-20000});
        using var self=System.Diagnostics.Process.GetCurrentProcess();
        var picture=new int[W*H];
        int good=0,handles=0;
        for(int i=0;i<60;i++){
            nint surface=OpenSurface(window.Handle);
            if(surface!=0&&DrawSurface(surface,picture,W,H,MainWindow.Packed(2,20))!=0)good++;
            if(surface!=0)CloseSurface(surface);
            self.Refresh();
            // The first ones also start the threads of the graphics library.
            if(i==9)handles=self.HandleCount;
        }
        int more=self.HandleCount-handles;
        nint none=OpenSurface(0);
        SurfaceFailure(0,out var told);
        string? step=Marshal.PtrToStringAnsi(told.Step);
        Check(none==0&&told.Code<0&&told is {Device:0,Known:1}&&step?.Contains("CreateTargetForHwnd")==true,"a surface that does not open tells which step failed, and why",$"{step} {told.Code:X8}");
        Console.WriteLine($"      without a window: {step} {told.Code:X8}");
        Check(good==60&&more<20,"60 surfaces in turn open on one window and leave nothing behind",$"{good} opened, {more} more handles");
        Console.WriteLine($"      {more} more handles after 50 surfaces");
    }
    /// <summary>Yukimi has no soft sampling, so every pixel has to be the same.</summary>
    static void Snow(nint surface,List<string> log){
        var scene=new Torii();
        Check(LoadSnow(surface,scene.Still,scene.Glyphs(),scene.GlyphCount)!=0,"yukimi: the device accepts the scene",Marshal.GetLastPInvokeErrorMessage());
        int[] expected=new int[W*H],actual=new int[W*H];
        int wrong=0,most=0,known=scene.GlyphCount;
        for(int i=0;i<60;i++){
            // Two minutes, with uneven steps, so that all lantern colors and many flake positions come up.
            double time=i*2.0371;
            int alpha=new[]{69,102,5,255}[i%4];
            bool ok=CaptureSurface(surface,scene.Frame(time,false),null,alpha,expected)!=0;
            int count=scene.Arrange(time);
            most=Math.Max(most,count);
            ok&=CaptureSnow(surface,scene.Placed,count,alpha,actual)!=0;
            int different=ok?expected.Zip(actual).Count(p=>p.First!=p.Second):W*H;
            wrong+=different;
            log.Add($"yukimi t={time:F3} alpha {alpha}: {count} cells, {different} pixels differ");
        }
        Check(wrong==0,"yukimi: every pixel equals the reference",$"{wrong} differ");
        Check(expected.Any(p=>p!=0)&&most is >200 and <=Torii.MostPlaced&&scene.GlyphCount==known,"yukimi: the list and the glyphs stay within what the GPU has",$"{most} cells, {scene.GlyphCount} glyphs");
        CaptureSurface(surface,scene.Frame(3,false),null,255,expected);
        CaptureSnow(surface,scene.Placed,scene.Arrange(3+1/60.0),255,actual);
        Check(!expected.SequenceEqual(actual),"yukimi: a late frame is noticed");
    }
    /// <summary>
    /// Noel only adds whole numbers, so every pixel has to be the same. Autumn also blends, where a graphics card can round in its own way, so the limits of Yamada count.
    /// The moments cover the whole loop. The second picture has every color from black to white, side by side.
    /// </summary>
    static void Art(nint surface,List<string> log,string? output){
        foreach(bool harsh in new[]{false,true})foreach(int number in new[]{4,5}){
            WriteArtwork(harsh:harsh);
            Artwork scene=number==4?new Noel():new Autumn();
            string name=MainWindow.SceneIds[number]+(harsh?", harsh colors":"");
            Check(LoadArt(surface,number,scene.Still,scene.Table)!=0,$"{name}: the device accepts the scene",Marshal.GetLastPInvokeErrorMessage());
            Difference scenes=new(1,0,0,1),shown=scenes;
            int[] actual=new int[W*H],copied=new int[W*H];
            int most=0,parts=0;
            for(int i=0;i<ArtTimes;i++){
                double time=(i+.37)*(number==4?8:12)/ArtTimes;
                var expected=scene.Frame(time,false);
                int count=scene.Arrange(time);
                parts=Math.Max(parts,count);
                // Before edges and opacity, where alpha has to be full, then as the overlay shows it.
                bool ok=CaptureArt(surface,scene.Placed,count,MainWindow.Packed(number,0),actual)!=0;
                var plain=Compare(expected,actual,4);
                if(plain.Most>most){
                    most=plain.Most;
                    if(output!=null)foreach(var (side,picture) in new[]{("cpu",expected),("gpu",actual)})
                        Save(Path.Combine(output,$"{MainWindow.SceneIds[number]}{(harsh?"-harsh":"")}-{side}.png"),picture,W,H,PixelFormats.Bgr32);
                }
                Difference composed=new(1,0,0,1);
                foreach(double opacity in new[]{number==4?24:22,99.9}){
                    int alpha=MainWindow.Packed(number,opacity);
                    ok&=CaptureSurface(surface,expected,null,alpha,copied)!=0&&CaptureArt(surface,scene.Placed,count,alpha,actual)!=0;
                    composed=Worse(composed,Compare(copied,actual,4));
                }
                if(!ok)plain=composed=new(0,255,0,0);
                log.Add($"{name} t={time:F3}: {count} parts  scene: {plain}  shown: {composed}");
                scenes=Worse(scenes,plain);shown=Worse(shown,composed);
            }
            bool Same(Difference d)=>number==4?d.Exact==1:d.Good;
            Check(Same(scenes),$"{name}: {(number==4?"every pixel equals the reference":"scene")}",scenes);
            Check(Same(shown),$"{name}: with edges and opacity",shown);
            Check(parts<=(number==4?Noel.MostLights:Autumn.MostBirds+Autumn.LeafCount)&&parts>100,$"{name}: the list stays within what the GPU has",parts);
            Console.WriteLine($"      scene {scenes}\n      shown {shown}\n      {parts} parts");
            log.Add($"{name} worst  scene: {scenes}  shown: {shown}");
            CaptureArt(surface,scene.Placed,scene.Arrange(3+1/60.0),MainWindow.Packed(number,0),actual);
            var late=Compare(scene.Frame(3,false),actual,4);
            Check(!Same(late),$"{name}: a late frame is noticed",late);
            Check(CopyPreview(surface,copied,W*4,1)==1&&copied.SequenceEqual(actual),$"{name}: the controller preview is the finished scene");
            Check(CaptureArt(surface,scene.Placed,0,MainWindow.Packed(9-number,20),actual)==0,$"{name}: the layout of the other scene is refused");
        }
        WriteArtwork(clear:true);
        foreach(int number in new[]{4,5}){
            Artwork scene=number==4?new Noel():new Autumn();
            var result=new int[W*H];
            Check(LoadArt(surface,number,scene.Still,scene.Table)==0&&CaptureSurface(surface,scene.Frame(1,false),null,MainWindow.Packed(number,20),result)!=0&&result.Any(p=>p!=0),
                $"{MainWindow.SceneIds[number]}: clear artwork stays with C#");
        }
        foreach(var file in new[]{Noel.Source,Autumn.Source})Directory.Delete(Path.GetDirectoryName(file)!,true);
    }
    /// <summary>The scenes share one device. None may leave something behind that changes the next one.</summary>
    static void InTurn(nint surface){
        WriteArtwork();WritePortrait(Yamada.Source,false);
        var gate=new Torii();var portrait=new Yamada();Artwork[] art=[new Noel(),new Autumn()];
        var waves=Yamada.Waves();
        int[] Draw(int number){
            var result=new int[W*H];
            bool ok=number switch{
                2=>CaptureSnow(surface,gate.Placed,gate.Arrange(5),69,result)!=0,
                3=>LoadPortrait(surface,portrait.Cutout,portrait.Back,waves)!=0&&CaptureSurface(surface,null,portrait.FrameData(5,16.0/9),-58,result)!=0,
                _=>LoadArt(surface,number,art[number-4].Still,art[number-4].Table)!=0
                    &&CaptureArt(surface,art[number-4].Placed,art[number-4].Arrange(5),MainWindow.Packed(number,24),result)!=0};
            return ok?result:[];
        }
        var first=Enumerable.Range(2,4).Select(Draw).ToArray();
        var wrong=new List<string>();
        for(int before=2;before<6;before++)for(int number=2;number<6;number++){
            Draw(before);
            var after=Draw(number);
            if(after.Length==0||!after.SequenceEqual(first[number-2]))wrong.Add($"{MainWindow.SceneIds[number]} after {MainWindow.SceneIds[before]}");
        }
        Check(wrong.Count==0,"each scene looks the same, whichever was drawn before it",string.Join(", ",wrong));
        // Windows adds such a pixel to what is behind it, so a color above its alpha would shine through as white.
        int bright=first.Sum(p=>p.Count(c=>{uint a=(uint)c>>24;return (c&255)>a||(c>>8&255)>a||(c>>16&255)>a;}));
        Check(bright==0&&first.All(p=>p.Any(c=>c!=0)),"no color is stronger than its alpha",$"{bright} pixels");
    }
    /// <summary>Opacity and edges that the native surface gives finished pixels. C# draws them when the GPU version of a scene is not available.</summary>
    static void Covers(nint surface){
        var random=new Random(5);
        var picture=Enumerable.Range(0,W*H).Select(_=>unchecked((int)0xff000000)|random.Next(0x1000000)).ToArray();
        var actual=new int[W*H];
        foreach(int scene in new[]{2,3,4,5}){
            int wrong=0;
            foreach(int opacity in new[]{2,22,24,40}){
                int alpha=MainWindow.Packed(scene,opacity),plain=(int)(opacity*2.56);
                bool ok=CaptureSurface(surface,picture,null,alpha,actual)!=0;
                for(int i=0;i<picture.Length;i++){
                    double r=Math.Sqrt(Math.Pow((i%W/(double)W-.5)/.41,2)+Math.Pow((i/W/(double)H-.5)/.59,2));
                    double side=Math.Clamp((i%W/(double)W-.44)/.27,0,1);
                    int edge=(int)(scene==3?32+223*side*side*(3-2*side):255*Math.Clamp(r<.53?r*.089:.047+(r-.53)*2.028,0,1));
                    uint c=(uint)picture[i],a=(uint)(scene==5?plain:(scene==4?164+edge*91/255:edge)*plain>>8);
                    uint expected=(((c&0xff00ff)*a)>>8)&0xff00ff|((c>>8)&0xff00ff)*a&0xff00ff00;
                    if(!ok||(uint)actual[i]!=expected)wrong++;
                }
            }
            Check(wrong==0,$"{MainWindow.SceneIds[scene]}: opacity and edges of finished pixels",$"{wrong} differ");
            // The WPF fallback has to fade out in the same places.
            Array.Fill(picture,-1);
            // Close to full strength, because the opacities that Hearth offers would round too coarsely for this.
            // 255 of 256, once for the opacity and once for the picture, rounds down twice. The WPF mask gets the same treatment.
            CaptureSurface(surface,picture,null,MainWindow.Packed(scene,99.9),actual);
            var mask=UnitTests.Strength(MainWindow.Mask(scene));
            double most=0;
            for(int i=0;i<actual.Length;i++)most=Math.Max(most,Math.Abs(((uint)actual[i]>>24)-((mask[i]*255>>8)*255>>8)));
            Check(most<=UnitTests.MaskLimit,$"{MainWindow.SceneIds[scene]}: the WPF mask is within {UnitTests.MaskLimit} of 255 of the native one",most);
            Console.WriteLine($"      largest difference {most}");
            for(int i=0;i<picture.Length;i++)picture[i]=unchecked((int)0xff000000)|random.Next(0x1000000);
        }
        // Scale and position in the window, compared with the WPF fallback, which has its own test.
        double farthest=0;
        for(int scene=2;scene<6;scene++)foreach(var (w,h) in new[]{(1280,720),(2560,1080),(900,1000),(1100,900),(600,300),(1537,865)}){
            var native=new float[6];
            SurfacePlacement(w,h,MainWindow.Packed(scene,20),native);
            var (origin,x,y)=MainWindow.Placement(scene,w,h);
            foreach(var (a,b) in new[]{(native[0]*W,w*x),(native[3]*H,h*y),(native[4],origin.X*w*(1-x)),(native[5],origin.Y*h*(1-y)),(native[1],0),(native[2],0)})
                farthest=Math.Max(farthest,Math.Abs(a-b));
        }
        Check(farthest<.01,"native renderer and WPF put every scene in the same place",farthest);
    }
    /// <summary>Made-up pictures for the scenes that need artwork of this PC.</summary>
    public static void WriteArtwork(bool clear=false,bool harsh=false){
        var random=new Random(11);
        foreach(var (file,w,h) in new[]{(Noel.Source,1920,1080),(Autumn.Source,1600,1000)}){
            var pixels=new int[w*h];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                pixels[y*w+x]=unchecked((int)0xff000000)|(int)(70+60*Math.Sin(x*.011))<<16|(int)(80+60*Math.Cos(y*.013))<<8|(x^y)&127;
            // Blocks of six pixels, so that the extremes survive when the picture is made smaller.
            if(harsh)for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                pixels[y*w+x]=y%6!=0?pixels[(y-1)*w+x]:x%6!=0?pixels[y*w+x-1]:unchecked((int)0xff000000)|random.Next(0x1000000);
            // White at half strength at the left, nothing at all at the right.
            if(clear)for(int y=0;y<h/3;y++)for(int x=0;x<w/5;x++){pixels[y*w+x]=unchecked((int)0x80ffffff);pixels[y*w+w-1-x]=0xffffff;}
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            Save(file,pixels,w,h,clear?PixelFormats.Bgra32:PixelFormats.Bgr32);
        }
    }
    static Difference Worse(Difference a,Difference b)=>new(Math.Min(a.Near,b.Near),Math.Max(a.Most,b.Most),Math.Abs(a.Mean)>Math.Abs(b.Mean)?a.Mean:b.Mean,Math.Min(a.Exact,b.Exact));
}
