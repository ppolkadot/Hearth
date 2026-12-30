using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Hearth.Tests;

namespace Hearth;

/// <summary>
/// Compares Yamada on the GPU with Yamada.Frame, the reference. Run: Hearth.Tests.exe pixels [output folder] [library].
/// It needs a graphics device, or the library from "build-native.cmd warp". It draws into the back buffer only, so nothing appears on the screen.
/// </summary>
static class PixelTests
{
    const int W=1280,H=720,N=736,Times=20;
    // Bias: a small error in one direction is no visible difference either, but it means that some step rounds wrongly.
    const double Share=.999,Bias=.05;
    const int Near=2,Most=16;
    [DllImport("HearthSurface")]static extern nint OpenSurface(nint hwnd);
    [DllImport("HearthSurface")]static extern int LoadPortrait(nint surface,int[] cutout,int[] back,float[] waves);
    [DllImport("HearthSurface")]static extern int CaptureSurface(nint surface,int[]? pixels,float[]? frame,int alpha,int[] result);
    [DllImport("HearthSurface")]static extern int LoadSnow(nint surface,int[] back,int[] glyphs,int count);
    [DllImport("HearthSurface")]static extern int CaptureSnow(nint surface,int[] cells,int count,int alpha,int[] result);
    [DllImport("HearthSurface")]static extern int CopyPreview(nint surface,int[] target,int stride,int wait);
    [DllImport("HearthSurface")]static extern void SurfacePlacement(int w,int h,int alpha,float[] result);
    [DllImport("HearthSurface")]static extern void CloseSurface(nint surface);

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
        for(int i=0;i<expected.Length;i++)for(int shift=0;shift<channels*8;shift+=8){
            int d=(actual[i]>>shift&255)-(expected[i]>>shift&255);
            sum+=d;d=Math.Abs(d);
            if(d==0)exact++;
            if(d<=PixelTests.Near)near++;
            most=Math.Max(most,d);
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
            Snow(surface,log);
            Covers(surface);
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
    /// <summary>Opacity and edges that the native surface gives finished pixels, for each scene that it does not draw itself.</summary>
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
    public static void WriteArtwork(bool clear=false){
        foreach(var (file,w,h) in new[]{(Noel.Source,1920,1080),(Autumn.Source,1600,1000)}){
            var pixels=new int[w*h];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                pixels[y*w+x]=unchecked((int)0xff000000)|(int)(70+60*Math.Sin(x*.011))<<16|(int)(80+60*Math.Cos(y*.013))<<8|(x^y)&127;
            // White at half strength at the left, nothing at all at the right.
            if(clear)for(int y=0;y<h/3;y++)for(int x=0;x<w/5;x++){pixels[y*w+x]=unchecked((int)0x80ffffff);pixels[y*w+w-1-x]=0xffffff;}
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            Save(file,pixels,w,h,clear?PixelFormats.Bgra32:PixelFormats.Bgr32);
        }
    }
    static Difference Worse(Difference a,Difference b)=>new(Math.Min(a.Near,b.Near),Math.Max(a.Most,b.Most),Math.Abs(a.Mean)>Math.Abs(b.Mean)?a.Mean:b.Mean,Math.Min(a.Exact,b.Exact));
}
