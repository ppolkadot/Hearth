using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Hearth.Tests;

namespace Hearth;

static class WindowTests
{
    static MainWindow Make(string root,string? settings,FakeSurface? surface){
        var file=Path.Combine(root,"settings.txt");
        if(settings==null)File.Delete(file);else File.WriteAllText(file,settings);
        File.Delete(Path.Combine(root,"options.txt"));
        var window=new MainWindow();
        window.native=new NativeBackend(_=>surface);
        return window;
    }
    static JsonElement Ask(MainWindow window,Request request)=>JsonDocument.Parse(window.ControlScene(request).reply).RootElement;
    static string? Text(JsonElement reply,string name)=>reply.TryGetProperty(name,out var value)?value.ToString():null;
    static void OffScreen(Window window){
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=window.Top=-20000;window.ShowActivated=false;window.ShowInTaskbar=false;
        Fence.Around(window);
        window.Show();
    }

    /// <summary>What works with a controller that is never shown.</summary>
    public static void Layout(string root){
        Interface(root);
        Narrow(root);
        Defaults(root);
        Portrait(root);
        Overlay(root);
    }
    public static readonly Func<string,Target,Task>[] Parts=
        [Artwork,Waiting,Frozen,Fallback,States,SideWindows,MainWindows,Administrator,Placing,Events,Software,Following,Memory,PortraitOnGpu,Switching,Rates,Reports,Controller,Returning];
    public static async Task Run(string root,Target target,string[] only){
        foreach(var part in Parts)
            if(only.Length==0||only.Contains(part.Method.Name))await part(root,target);
    }

    static bool Filled(ImageSource? source){
        if(source is not System.Windows.Media.Imaging.BitmapSource bitmap)return false;
        var pixels=new int[bitmap.PixelWidth*bitmap.PixelHeight];
        bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);
        return pixels.Any(p=>p!=0);
    }
    /// <summary>A new scene must bring its picture along, whatever holds the animation back.</summary>
    static async Task Switching(string root,Target target){
        PixelTests.WritePortrait(Yamada.Source,false);
        target.Do("large");
        target.Select(true);
        var window=Make(root,null,null);
        OffScreen(window);
        window.pauses.BatterySaver=true;
        Ask(window,new(motion:"auto"));
        bool all=true;
        foreach(var button in new[]{window.Gate,window.Snow,window.Portrait,window.Fire}){
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(50);
            all&=Filled(window.Art.Source);
        }
        Check(all,"on battery saver, the preview shows each scene that the user picks");
        window.Close();

        foreach(var surface in new[]{new FakeSurface(),null}){
            window=Make(root,null,surface);
            Ask(window,new(scene:"yukimi",action:"on"));
            window.pauses.BatterySaver=true;
            Ask(window,new(motion:"auto"));
            await Task.Delay(50);
            all=true;
            foreach(var scene in new[]{"christmas-hearth","yamada","alpine-dusk","yukimi"}){
                Ask(window,new(scene:scene));
                await Task.Delay(50);
                all&=window.image.Visibility==Visibility.Hidden||Filled(window.image.Source);
            }
            Check(all,$"on battery saver, the overlay shows each new scene {(surface==null?"without":"with")} a native surface");
            window.Close();
        }

        // One frame per second: waiting for the next frame would leave the overlay empty for most of a second.
        window=Make(root,"0\n16\n1\n",null);
        Ask(window,new(action:"on"));
        await Task.Delay(300);
        all=true;
        foreach(var scene in new[]{"alpine-dusk","yamada","christmas-hearth"}){
            Ask(window,new(scene:scene));
            all&=Filled(window.image.Source);
            await Task.Delay(100);
        }
        Check(all,"at one frame per second, a new scene appears at once");
        window.Close();

        target.Select(false);
        var native=new FakeSurface();
        window=Make(root,"0\n16\n30\n",native);
        OffScreen(window);
        Ask(window,new(action:"on"));
        target.Select(true);
        await Task.Delay(3000);
        Ask(window,new(scene:"yamada",fps:60));
        bool empty=!Filled(window.Art.Source);
        Check(empty&&native.PortraitFrames>0&&window.sceneTime>0,"a new scene and a new frame rate in one request: C# does not draw the scene first",native.PortraitFrames);
        Ask(window,new(fps:0));
        await Task.Delay(100);
        Check(empty&&Filled(window.Art.Source),"freezing while a copy is on its way still fills the preview",empty);
        Ask(window,new(fps:1));
        bool fresh=true;
        foreach(var scene in new[]{"yukimi","yamada","yukimi","yamada"}){Ask(window,new(scene:scene));fresh&=Filled(window.Art.Source);}
        Check(fresh,"at one frame per second, scene changes in quick succession all reach the preview");
        foreach(int fps in new[]{30,5}){
            Ask(window,new(fps:fps));
            await Task.Delay(250);
            int frames=native.Frames,copies=native.Previews,waits=native.Waits;
            await Task.Delay(1000);
            Check(native.Frames-frames>fps*.6&&native.Previews-copies>=native.Frames-frames-1&&native.Waits>waits==(fps==5),
                $"at {fps} FPS every frame reaches the preview, {(fps==5?"at once":"and the window thread never waits")}",$"{native.Previews-copies} of {native.Frames-frames}, {native.Waits-waits} waits");
        }
        window.Close();
        foreach(var scene in new[]{"yamada","yukimi"}){
            native=new FakeSurface();
            window=Make(root,"0\n16\n1\n",native);
            Ask(window,new(scene:scene,action:"on"));
            await Task.Delay(100);
            native.Dead=true;
            while(window.image.Visibility==Visibility.Hidden)await Task.Delay(1);
            Check(Filled(window.image.Source),$"{scene} at one frame per second: a lost device leaves no empty overlay");
            native.Dead=false;
            Ask(window,new(action:"on"));
            await Task.Delay(100);
            window.Close();
            window=Make(root,"0\n16\n1\n",new FakeSurface());
            Ask(window,new(scene:scene,action:"on"));
            await Task.Delay(100);
            OffScreen(window);
            Check(Filled(window.Art.Source),$"{scene} at one frame per second: the controller opens with a picture");
            window.Close();
        }
        Directory.Delete(Yamada.Folder,true);
    }

    /// <summary>Where the time of the last measurement went, in medians: the timer, the way to the window thread, and the frame itself.</summary>
    static string timing="";
    /// <summary>How many frames per second the clock really draws, from the log of "--measure".</summary>
    static async Task<double> Drawn(MainWindow window,string root,int milliseconds=1200){
        await Task.Delay(100);
        window.log=new FrameLog(Path.Combine(root,"rates"));
        long began=System.Diagnostics.Stopwatch.GetTimestamp();
        await Task.Delay(milliseconds);
        double seconds=System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds;
        window.log.Save();
        window.log=null;
        var lines=File.ReadAllLines(Path.Combine(root,"rates","frames.csv")).Skip(1).Select(l=>l.Split(',')).ToArray();
        string Middle(int column)=>lines.Select(l=>l[column]).OrderBy(v=>double.Parse(v,System.Globalization.CultureInfo.InvariantCulture)).ElementAtOrDefault(lines.Length/2)??"-";
        timing=$"timer late {Middle(1)} ms, queue {Middle(2)} ms, frame {Middle(4)} ms";
        return lines.Length/seconds;
    }
    /// <summary>
    /// The slider says what someone wants. The clock can go slower: for the preview alone, and while C# has to draw one of the expensive scenes
    /// at a rate that nobody asked for. The limits below leave room for a busy PC, but not for the next higher rate.
    /// Two different things are checked where the overlay should have 120: the rate that the clock aims for, which has to be exact on every PC,
    /// and the rate that was drawn. The windows are outside of every display. WPF draws them there only on a PC with one display, such as the build machine.
    /// So on a PC with more displays, the drawn rate of a scene that WPF shows leaves out the work of WPF. Overlay measures that work without a window.
    /// </summary>
    static async Task Rates(string root,Target target){
        PixelTests.WriteArtwork();
        PixelTests.WritePortrait(Yamada.Source,false);
        target.Do("large");
        target.Select(true);
        string Kept()=>$"{File.ReadAllLines(Path.Combine(root,"settings.txt"))[2]} {(Settings.Load(root)!.FpsChosen?"chosen":"automatic")}";
        void Is(double rate,double from,double to,string name){
            string told=$"{rate:F1} per second, {timing}";
            Check(rate>=from&&rate<=to,name,told);
            Console.WriteLine($"      {told}");
        }

        var window=Make(root,null,new FakeSurface());
        void Aims(string name){
            string? rate=Text(Ask(window,new()),"activeFps");
            Check(rate=="120",$"{name}: the clock aims for 120",rate);
        }
        OffScreen(window);
        Is(await Drawn(window,root),20,31,"the preview alone gets 30 frames a second");
        Ask(window,new(fps:20));
        Is(await Drawn(window,root),13,21,"or fewer, when someone wants fewer");
        Ask(window,new(fps:120));
        Is(await Drawn(window,root),20,31,"also when someone chose 120");
        Ask(window,new(action:"on"));
        window.WindowState=WindowState.Normal;
        Is(await Drawn(window,root),75,125,"with the overlay, the chosen rate counts");
        Aims("with the overlay");
        target.Do("cover");
        await Task.Delay(1000);
        Is(await Drawn(window,root),20,31,"behind another window, only the preview goes on");
        target.Do("uncover");
        await Task.Delay(1000);
        Is(await Drawn(window,root),75,125,"and the overlay has its rate again when it returns");
        Aims("after it returned");
        window.Close();

        foreach(var scene in new[]{"yamada","noel","autumn"}){
            var surface=new FakeSurface();
            window=Make(root,null,surface);
            Ask(window,new(scene:scene,action:"on"));
            Is(await Drawn(window,root),75,125,$"{scene} from the GPU starts with 120 frames a second");
            surface.Fails=true;
            Is(await Drawn(window,root),25,62,$"{scene}: after a failure, C# draws at most 60 that nobody asked for");
            Check(window.Speed.Value==120,$"{scene}: the slider stays where it is",window.Speed.Value);
            surface.Fails=false;
            Ask(window,new(action:"on"));
            Is(await Drawn(window,root),75,125,$"{scene}: back on the GPU, it is 120 again");
            window.Close();
            Check(Kept()=="120 automatic",$"{scene}: and nothing of that is saved",Kept());
        }
        // Finished pictures on a native surface are drawn by C# as well.
        window=Make(root,null,new FakeSurface{PixelsOnly=true});
        Ask(window,new(scene:"autumn",action:"on"));
        Is(await Drawn(window,root),25,62,"a surface that only takes finished pictures changes nothing about that");
        Ask(window,new(fps:120));
        Is(await Drawn(window,root),64,125,"someone who asks for 120 gets it from C# too, as far as the PC can");
        window.Close();
        Check(Kept()=="120 chosen","and that is saved",Kept());
        foreach(var scene in new[]{"christmas-hearth","alpine-dusk","yukimi"}){
            window=Make(root,null,new FakeSurface{PixelsOnly=true});
            Ask(window,new(scene:scene,action:"on"));
            Is(await Drawn(window,root),70,125,$"{scene} is cheap enough for 120 without the GPU");
            Aims(scene);
            window.Close();
        }
        foreach(var file in new[]{Noel.Source,Autumn.Source,Yamada.Source})Directory.Delete(Path.GetDirectoryName(file)!,true);
    }

    /// <summary>What someone asked for, what is in force, what was measured and what Windows took are four different numbers. None of them may stand in for another.</summary>
    static async Task Reports(string root,Target target){
        PixelTests.WritePortrait(Yamada.Source,false);
        target.Do("large");
        target.Select(true);
        var surface=new FakeSurface();
        var window=Make(root,null,surface);
        OffScreen(window);
        double Number(JsonElement reply,string name)=>double.TryParse(Text(reply,name),out double value)?value:-1;
        string Said(JsonElement reply)=>string.Join(" ",new[]{"state","fps","fpsSource","activeFps","backend","drawnBy"}.Select(name=>Text(reply,name) is {Length:>0} value?value:"-"));
        async Task<bool> Titled(params string[] parts){
            for(int i=0;i<45;i++){if(parts.All(part=>part[0]=='!'?!window.Title.Contains(part[1..]):window.Title.Contains(part)))return true;await Task.Delay(100);}
            return false;
        }
        var reply=Ask(window,new());
        Check(Said(reply)=="off 120 automatic 0 - -"&&Number(reply,"renderedFps")==0&&Number(reply,"submittedFps")==0&&Text(reply,"fallback")=="","without an overlay nothing is in force",reply);
        Check(await Titled("Requested 120 fps","Active 30 fps","Overlay off","!GPU","!CPU"),"the title tells the rate of the preview",window.Title);

        Ask(window,new(scene:"yamada",action:"on"));
        await Task.Delay(900);
        reply=Ask(window,new());
        Check(Said(reply)=="live 120 automatic 120 native gpu"&&Number(reply,"renderedFps")>70&&Number(reply,"submittedFps")==Number(reply,"renderedFps")&&Text(reply,"fallback")=="",
            "the GPU draws, and the native surface took every frame",reply);
        Check(Text(reply,"displayHz")=="","outside of every display, no refresh rate is reported",reply);
        window.refresh=_=>144;
        reply=Ask(window,new());
        Check(Text(reply,"displayHz")=="144"&&Text(reply,"activeFps")=="120","a known refresh rate is told and changes nothing",reply);
        Check(await Titled("Requested 120 fps","Active 120 fps","Drawn ","Submitted ","GPU","Overlay live","Display 144 Hz"),"the title has all of it once it is measured",window.Title);

        surface.Why=new("swap->Present",unchecked((int)0x887A0005),null);
        surface.Fails=true;
        await Task.Delay(1000);
        reply=Ask(window,new());
        Check(Said(reply)=="live 120 automatic 60 wpf cpu"&&Number(reply,"renderedFps") is >20 and <63&&Number(reply,"submittedFps")==0&&Text(reply,"fallback")!.Contains("swap->Present gave 887A0005"),
            "after a failure C# draws, WPF shows it, and the reply says why",reply);
        Check(await Titled("Requested 120 fps","Active 60 fps","CPU","!GPU","!Submitted"),"so does the title",window.Title);

        surface.Fails=false;surface.PixelsOnly=true;surface.Why=new("only a software device",0,null);
        Ask(window,new(action:"on"));
        await Task.Delay(1000);
        reply=Ask(window,new());
        Check(Said(reply)=="live 120 automatic 60 native cpu"&&Number(reply,"submittedFps") is >20 and <63&&Text(reply,"fallback")!.Contains("only a software device"),
            "finished pictures from C# on the native surface do not count as drawn by the GPU",reply);
        Check(await Titled("CPU","!GPU","Submitted "),"nor in the title",window.Title);
        reply=Ask(window,new(fps:120));
        Check(Said(reply)=="live 120 chosen 120 native cpu","a chosen 120 is in force at once",reply);
        surface.PixelsOnly=false;surface.Why=null;
        Ask(window,new(action:"on"));
        await Task.Delay(100);
        reply=Ask(window,new());
        Check(Said(reply)=="live 120 chosen 120 native gpu"&&Text(reply,"fallback")=="","back on the GPU, the old reason is gone",reply);

        window.pauses.BatterySaver=true;
        await Task.Delay(100);
        reply=Ask(window,new());
        Check(Said(reply)=="paused 120 chosen 0 native gpu"&&Number(reply,"renderedFps")==0&&Number(reply,"submittedFps")==0,"a pause has no rate in force",reply);
        Check(await Titled("Requested 120 fps","Active 0 fps","Overlay paused","!Drawn","!Submitted"),"and no old number in the title",window.Title);
        window.pauses.BatterySaver=false;
        await Task.Delay(100);
        reply=Ask(window,new(fps:0));
        Check(Said(reply)=="frozen 0 chosen 0 native gpu"&&await Titled("Requested 0 fps","Active 0 fps","Overlay frozen","!Drawn"),"neither has a frozen scene",$"{reply} {window.Title}");
        Ask(window,new(fps:120));
        target.Do("cover");
        await Task.Delay(1000);
        reply=Ask(window,new());
        Check(Said(reply)=="covered 120 chosen 0 native -"&&Text(reply,"displayHz")==""&&Number(reply,"renderedFps")==0,"a covered overlay has none either",reply);
        Check(window.WindowState==WindowState.Minimized||await Titled("Active 30 fps","Overlay covered"),"while the preview goes on",window.Title);
        target.Do("uncover");
        await Task.Delay(1000);
        surface.Fails=true;
        await Task.Delay(100);
        reply=Ask(window,new(scene:"christmas-hearth"));
        Check(Said(reply)=="live 120 chosen 120 wpf cpu"&&Text(reply,"fallback")=="","a scene that WPF always shows has no reason to explain",reply);
        surface.Fails=false;
        window.native=new NativeBackend(null);
        Ask(window,new(scene:"yukimi",action:"on"));
        reply=Ask(window,new());
        Check(Said(reply)=="live 120 chosen 120 wpf cpu"&&Text(reply,"fallback")=="software mode","software mode is named",reply);
        reply=Ask(window,new(action:"off"));
        Check(Said(reply)=="off 120 chosen 0 - -"&&Text(reply,"fallback")=="","turned off, there is nothing to explain",reply);
        window.Close();
        Directory.Delete(Yamada.Folder,true);
    }

    static T? Inside<T>(DependencyObject from) where T:DependencyObject{
        if(from is T found)return found;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(from);i++)if(Inside<T>(VisualTreeHelper.GetChild(from,i)) is { } below)return below;
        return null;
    }
    static double Contrast(Color a,Color b){
        static double Light(Color c){
            static double Part(byte value){double v=value/255.0;return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);}
            return .2126*Part(c.R)+.7152*Part(c.G)+.0722*Part(c.B);
        }
        double x=Light(a),y=Light(b);
        return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }

    /// <summary>Key events need a source. This one has no window.</summary>
    sealed class NoWindow:PresentationSource
    {
        public override Visual RootVisual{get;set;}=null!;
        public override bool IsDisposed=>false;
        protected override CompositionTarget GetCompositionTargetCore()=>null!;
    }
    static void Press(MainWindow window,System.Windows.Input.Key key,int times=1){
        var source=PresentationSource.FromVisual(window)??new NoWindow();
        for(int i=0;i<times;i++){
            window.Fire.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,source,0,key){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});
            window.View.UpdateLayout();
        }
    }
    /// <summary>The controls that are still cut off after WPF brought them into view, as it does for a control that gets the focus from the keyboard.</summary>
    static string OutOfReach(MainWindow window){
        var scroll=window.View;
        var view=new Rect(0,0,scroll.ViewportWidth,scroll.ViewportHeight);
        var all=new List<FrameworkElement>(window.SceneButtons){window.Strength,window.Speed,window.Motion,window.ApplyButton};
        all.AddRange(((StackPanel)window.ApplyButton.Parent).Children.OfType<Button>());
        all.Add(window.Fire);
        var wrong=new List<string>();
        foreach(var element in all){
            element.BringIntoView();
            scroll.UpdateLayout();
            var at=element.TransformToAncestor(scroll).TransformBounds(new Rect(element.RenderSize));
            at.Inflate(-.01,-.01);
            // The line of the check box is as wide as the page. Where that is more than the room, its text starts in view and the rest can be scrolled to.
            if(at.Width>view.Width?!(at.IntersectsWith(view)&&at.Top>=0&&at.Bottom<=view.Bottom):!view.Contains(at))wrong.Add($"{element.Name} {at} in {view}");
        }
        return string.Join(", ",wrong);
    }
    /// <summary>The names that do not fit on their buttons.</summary>
    static string CutNames(MainWindow window){
        var wrong=new List<string>();
        foreach(var button in window.SceneButtons){
            var border=(Border)VisualTreeHelper.GetChild(button,0);
            var text=Inside<TextBlock>(button)!;
            text.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            double space=button.ActualWidth-border.Padding.Left-border.Padding.Right;
            if(text.DesiredSize.Width>space+.5)wrong.Add($"{button.Content} {text.DesiredSize.Width:F1} of {space:F1}");
            text.InvalidateMeasure();
        }
        return string.Join(", ",wrong);
    }
    static void Sideways(MainWindow window,string where){
        var scroll=window.View;
        Check(scroll.ComputedHorizontalScrollBarVisibility==Visibility.Visible&&Math.Abs(scroll.ExtentWidth-557)<1,where+": the page keeps its layout and scrolls sideways",$"{scroll.ExtentWidth} in {scroll.ViewportWidth}");
        string hidden=OutOfReach(window),cut=CutNames(window);
        Check(hidden=="",where+": every control can be reached",hidden);
        Check(cut=="",where+": the names fit on their buttons",cut);
        Press(window,System.Windows.Input.Key.Home);
        double start=scroll.HorizontalOffset;
        Press(window,System.Windows.Input.Key.End);
        Check(start==0&&Math.Abs(scroll.HorizontalOffset-scroll.ScrollableWidth)<1&&scroll.ScrollableWidth>0&&!scroll.Focusable,
            where+": Home and End reach both sides",$"{start}, {scroll.HorizontalOffset} of {scroll.ScrollableWidth}");
        Press(window,System.Windows.Input.Key.Home);
    }
    /// <summary>
    /// What WPF has to draw for Hearth and Alpine Dusk, in pictures of the size of a Codex window. The overlay itself is a window and has its rate in Rates.
    /// WPF does not draw a window that is outside of every display when there is more than one. So on such a PC only this here measures it.
    /// </summary>
    static void Overlay(string root){
        var compose=typeof(MainWindow).GetMethod("Compose",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        static int[] Pixels(RenderTargetBitmap picture){
            var pixels=new int[picture.PixelWidth*picture.PixelHeight];
            picture.CopyPixels(pixels,picture.PixelWidth*4,0);
            return pixels;
        }
        static RenderTargetBitmap Sized(Image image,int width,int height){
            (image.Width,image.Height)=(width,height);
            image.Measure(new Size(width,height));image.Arrange(new Rect(0,0,width,height));
            return new(width,height,96,96,PixelFormats.Pbgra32);
        }
        foreach(var (scene,number) in new[]{("christmas-hearth",0),("alpine-dusk",1)}){
            var window=Make(root,null,null);
            Ask(window,new(scene:scene));
            var picture=new Scene(number==1);
            // The same look, made by WPF: an opacity, and a mask that leaves the middle clear.
            var wanted=new Image{Source=picture.Image,Stretch=Stretch.Fill,OpacityMask=new RadialGradientBrush{RadiusX=.58,RadiusY=.59,GradientStops={
                new GradientStop(Colors.Transparent,0),new GradientStop(Color.FromArgb(12,0,0,0),.53),new GradientStop(Colors.Black,1)}}};
            RenderOptions.SetBitmapScalingMode(wanted,BitmapScalingMode.NearestNeighbor);
            int most=0;
            // Another moment each time, so that a picture of the moment before does not pass. The last two have the same opacity.
            double time=3;
            foreach(var (width,height) in new[]{(1280,720),(900,1000)})foreach(int opacity in new[]{2,16,40,40}){
                time+=.37;
                window.Strength.Value=opacity;
                picture.Frame(time);compose.Invoke(window,[time,true,16.0/9]);
                wanted.Opacity=opacity/100.0;
                RenderTargetBitmap one=Sized(wanted,width,height),two=Sized(window.image,width,height);
                one.Render(wanted);two.Render(window.image);
                foreach(var (a,b) in Pixels(one).Zip(Pixels(two)))for(int shift=0;shift<32;shift+=8)most=Math.Max(most,Math.Abs((a>>shift&255)-(b>>shift&255)));
            }
            Check(most<=UnitTests.MaskLimit,$"{scene}: opacity and edges of the overlay are within {UnitTests.MaskLimit} of 255 of what they should be",most);

            window.Strength.Value=16;
            Ask(window,new(scene:"yukimi"));
            Check(window.image.Opacity==.16&&window.image.OpacityMask!=null,$"{scene}: the next scene that WPF fades has the opacity at once",window.image.Opacity);
            Ask(window,new(scene:scene));
            Check(window.image.Source==null,$"{scene}: a scene without a picture of its own shows none");
            compose.Invoke(window,[3.0,true,16.0/9]);
            window.Strength.Value=40;
            var still=Sized(window.image,1280,720);
            still.Render(window.image);
            Check((Pixels(still)[0]>>24&255)==102,$"{scene}: the slider changes the overlay at once, without a new frame",Pixels(still)[0]>>24&255);

            // A benchmark with a limit: at 120 frames per second, each one has 8.3 ms. Other programs only ever add time, and half of the samples may have some of it.
            var times=new List<double>();
            for(int i=0;i<80;i++){
                compose.Invoke(window,[4+i/120.0,true,16.0/9]);
                long began=System.Diagnostics.Stopwatch.GetTimestamp();
                still.Clear();still.Render(window.image);
                if(i>=20)times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            }
            times.Sort();
            string told=$"median {times[30]:F1} ms, from {times[0]:F1} to {times[^1]:F1}";
            Check(times[30]<1000/120.0,$"{scene}: without a graphics card, WPF draws the overlay in less time than a frame has at 120 FPS",told);
            Console.WriteLine($"      {told}");
            window.Close();
        }
    }

    /// <summary>A display that is not as wide as the controller, for example an upright one at 200%.</summary>
    static void Narrow(string root){
        PixelTests.WriteArtwork();
        PixelTests.WritePortrait(Yamada.Source,false);
        var window=Make(root,null,null);
        void Give(double width,double height){
            // What the border and the title leave of it.
            var size=new Size(width-16,height-39);
            window.View.Measure(size);window.View.Arrange(new Rect(size));window.View.UpdateLayout();
        }
        Give(590,662);
        Check(window.View.ComputedHorizontalScrollBarVisibility==Visibility.Collapsed&&window.View.ComputedVerticalScrollBarVisibility==Visibility.Collapsed&&Math.Abs(window.Page.ActualWidth-522)<1,
            "a display with enough room gets no scroll bars",window.Page.ActualWidth);
        window.Narrow(true);
        foreach(double width in new[]{540.0,480,360})foreach(double height in new[]{662.0,464}){
            Give(width,height);
            Sideways(window,$"{width} x {height}");
            // In a real window this key moves the focus to the next button while that is in view. It would also make the window active.
            Press(window,System.Windows.Input.Key.Right);
            Check(window.View.HorizontalOffset>0,$"{width} x {height}: without a focus, the arrow keys scroll",window.View.HorizontalOffset);
        }
        Give(580,662);
        Check(window.View.ComputedHorizontalScrollBarVisibility==Visibility.Collapsed&&OutOfReach(window)=="","10 units less than usual need no scrolling");
        // The names are as wide here as in the real SemiBold of Segoe UI, whatever this PC shows instead of it. Then they are wider still.
        var longest=Inside<TextBlock>(window.Portrait)!;
        longest.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double usual=window.FontSize,real=usual*67.12/longest.DesiredSize.Width;
        longest.InvalidateMeasure();
        foreach(var (size,name) in new[]{(real,"with the real font"),(real*1.08,"with a font that is 8% wider")}){
            window.FontSize=size;
            foreach(double width in new[]{590.0,540,480}){
                window.Narrow(width<590);
                Give(width,662);
                string cut=CutNames(window),hidden=OutOfReach(window);
                Check(cut==""&&hidden=="",$"{width} units wide, {name}: every name fits on its button",cut+hidden);
            }
        }
        window.FontSize=usual;
        window.Narrow(false);
        Give(590,662);
        Check(window.View.ComputedHorizontalScrollBarVisibility==Visibility.Collapsed&&Math.Abs(window.Page.ActualWidth-522)<1,"back on a larger display, the page is as wide as before",window.Page.ActualWidth);
        var rooms=window.SceneButtons.Select(button=>button.ActualWidth+button.Margin.Left+button.Margin.Right).ToArray();
        Check(rooms.Max()-rooms.Min()<.01&&Math.Abs(rooms.Sum()-522)<1,"where every name fits, all buttons get the same room",string.Join(" ",rooms));
        window.Close();
        foreach(var file in new[]{Noel.Source,Autumn.Source,Yamada.Source})Directory.Delete(Path.GetDirectoryName(file)!,true);
    }

    /// <summary>The controller on small displays, by keyboard, and for people who cannot tell its colors apart.</summary>
    static async Task Controller(string root,Target target){
        PixelTests.WriteArtwork();
        PixelTests.WritePortrait(Yamada.Source,false);
        var window=Make(root,null,null);
        double scale=1,room=2000,across=2000;
        const int Top=-20000;
        // The test window is outside of every display, so the test says how much room there is.
        window.workArea=_=>new(){left=Top,top=Top,right=Top+(int)(across*scale),bottom=Top+(int)(room*scale)};
        OffScreen(window);
        scale=VisualTreeHelper.GetDpi(window).DpiScaleY;
        var buttons=new[]{window.Fire,window.Snow,window.Gate,window.Portrait,window.Room,window.Garden};
        await Task.Delay(100);
        double full=window.ActualHeight;
        var scroll=Inside<ScrollViewer>(window);
        Check(Math.Abs(full-662)<1&&scroll?.ComputedVerticalScrollBarVisibility==Visibility.Collapsed,"with enough room, the window has its full size and no scroll bar",full);

        // A mark that is there or not, next to the color.
        System.Windows.Shapes.Rectangle? Mark(Button button)=>Inside<System.Windows.Shapes.Rectangle>(button) is {IsVisible:true} mark?mark:null;
        var wrong=new List<string>();
        foreach(var button in buttons){
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(30);
            window.UpdateLayout();
            foreach(var other in buttons){
                bool selected=other==button,marked=Mark(other) is { } bar&&bar.ActualWidth>=20&&bar.ActualHeight>=2;
                if(marked!=selected||AutomationProperties.GetItemStatus(other)=="Selected"!=selected)wrong.Add($"{button.Content}: {other.Content} {(marked?"marked":"not marked")}");
            }
            if(Mark(button) is { } shown&&Contrast(((SolidColorBrush)shown.Fill).Color,((SolidColorBrush)button.Background).Color) is <3 and var contrast)wrong.Add($"{button.Content}: contrast {contrast:F1}");
        }
        Check(wrong.Count==0,"the selected scene has a mark that needs no color, and only that one",string.Join(", ",wrong));

        // What a 1080p display at 175% and a laptop with 1366 x 768 at 125% and at 150% leave above the taskbar.
        foreach(double height in new[]{569.0,566,464}){
            room=height;
            window.FitDisplay(true);
            await Task.Delay(50);
            window.UpdateLayout();
            Check(window.ActualHeight<=height+.5&&window.Top>=Top/scale-.5&&window.Top+window.ActualHeight<=Top/scale+height+.5&&scroll?.ComputedVerticalScrollBarVisibility==Visibility.Visible,
                $"with {height} units of room, the window fits and can scroll",$"{window.ActualHeight} at {window.Top}");
            string hidden=OutOfReach(window),cut=CutNames(window);
            Check(hidden=="","every control can be reached",hidden);
            Press(window,System.Windows.Input.Key.PageUp,3);
            double start=scroll?.VerticalOffset??-1;
            Press(window,System.Windows.Input.Key.PageDown,3);
            Check(scroll!=null&&start==0&&scroll.VerticalOffset>0&&Math.Abs(scroll.VerticalOffset-scroll.ScrollableHeight)<1&&!scroll.Focusable,"PageUp and PageDown reach both ends, and the scroll area itself takes no focus",$"{start} to {scroll?.VerticalOffset} of {scroll?.ScrollableHeight}");
            Check(cut==""&&scroll!.ComputedHorizontalScrollBarVisibility==Visibility.Collapsed,"the names still fit next to the scroll bar, and nothing is cut off at the side",cut);
        }
        // Upright displays with 1080 pixels at 200% and at 225%.
        foreach(double width in new[]{540.0,480}){
            across=width;room=700;
            window.FitDisplay(true);
            await Task.Delay(50);
            window.UpdateLayout();
            Check(window.ActualWidth<=width+.5&&window.Left>=Top/scale-.5&&window.Left+window.ActualWidth<=Top/scale+width+.5,$"with a width of {width} units, the window fits",$"{window.ActualWidth} at {window.Left}");
            Sideways(window,$"{width} units wide");
        }
        across=2000;
        window.FitDisplay(false);
        await Task.Delay(50);
        window.UpdateLayout();
        Check(Math.Abs(window.ActualWidth-590)<1&&scroll!.ComputedHorizontalScrollBarVisibility==Visibility.Collapsed,"on a wider display it has its full width again",window.ActualWidth);
        // Moved by hand: the size follows the display, the place stays with the user.
        room=700;
        window.Top=window.Left=Top/scale+300;
        await Task.Delay(50);
        Check(Math.Abs(window.ActualHeight-full)<1&&Math.Abs(window.Top-(Top/scale+300))<1&&Math.Abs(window.Left-(Top/scale+300))<1,"on a larger display it has its full size again, where someone put it",$"{window.ActualHeight} at {window.Left},{window.Top}");
        nint own=new System.Windows.Interop.WindowInteropHelper(window).Handle;
        foreach(var (message,what,wanted) in new[]{(0x7Eu,0,"a new display mode"),(0x1Au,0x2F,"a new place for the taskbar")}){
            room=520;
            SendMessage(own,message,what,0);
            await Task.Delay(100);
            Check(Math.Abs(window.ActualHeight-520)<1&&Math.Abs(window.Top-Top/scale)<1,wanted+" moves it back into view",$"{window.ActualHeight} at {window.Top}");
            room=2000;window.Top=Top/scale+300;
            await Task.Delay(50);
        }
        window.workArea=_=>null;
        window.Top=Top/scale+50;
        await Task.Delay(50);
        Check(Math.Abs(window.Top-(Top/scale+50))<1,"without a display it stays where it is",window.Top);
        Check(!HasFocus(),"and Hearth took no focus");
        window.Close();
        foreach(var file in new[]{Noel.Source,Autumn.Source,Yamada.Source})Directory.Delete(Path.GetDirectoryName(file)!,true);
    }
    /// <summary>A part of its own, because tools that animate windows draw on a display when one is minimized or returns, see Fence.Helper.</summary>
    static async Task Returning(string root,Target target){
        var window=Make(root,null,null);
        const int Edge=-20000;
        double scale=1,across=2000,room=2000;
        window.workArea=_=>new(){left=Edge,top=Edge,right=Edge+(int)(across*scale),bottom=Edge+(int)(room*scale)};
        OffScreen(window);
        scale=VisualTreeHelper.GetDpi(window).DpiScaleY;
        window.Top=window.Left=Edge/scale+300;
        await Task.Delay(100);
        window.WindowState=WindowState.Minimized;
        (across,room)=(540,520);
        SendMessage(new System.Windows.Interop.WindowInteropHelper(window).Handle,0x7E,0,0);
        await Task.Delay(100);
        window.WindowState=WindowState.Normal;
        await Task.Delay(100);
        Check(Math.Abs(window.ActualHeight-520)<1&&Math.Abs(window.ActualWidth-540)<1&&Math.Abs(window.Top-Edge/scale)<1&&Math.Abs(window.Left-Edge/scale)<1,
            "the controller fits a display that changed while it was minimized",$"{window.ActualWidth} x {window.ActualHeight} at {window.Left},{window.Top}");
        window.Close();
    }
    [System.Runtime.InteropServices.DllImport("user32")]static extern nint SendMessage(nint window,uint message,nint w,nint l);

    static void Interface(string root){
        var window=Make(root,null,null);
        var content=(FrameworkElement)window.Content;
        // The window border and title leave about 574 x 623.
        window.Status.Text="Overlay enabled. Hearth follows the visible Codex window. Closing Hearth removes the overlay. The optional palette is separate.";
        content.Measure(new Size(574,double.PositiveInfinity));
        Check(content.DesiredSize.Height<=620,"all controls fit into the window",content.DesiredSize.Height);
        content.Arrange(new Rect(0,0,574,620));content.UpdateLayout();
        var strip=(FrameworkElement)VisualTreeHelper.GetParent(window.Fire);
        var last=window.Gate.TranslatePoint(new Point(window.Gate.ActualWidth,0),strip);
        Check(window.Portrait.Visibility==Visibility.Collapsed&&Math.Abs(last.X-strip.ActualWidth)<1,"three scenes leave no empty column",$"{last.X} of {strip.ActualWidth}");
        Check(new DependencyObject[]{window.Strength,window.Speed,window.Art}.All(e=>AutomationProperties.GetName(e)!=""),"sliders and preview have names");
        Check(AutomationProperties.GetItemStatus(window.Fire)=="Selected"&&AutomationProperties.GetItemStatus(window.Gate)=="","selected scene is announced");
        Check(window.Strength.FocusVisualStyle!=null&&window.Fire.FocusVisualStyle!=null,"keyboard focus is visible");
        window.Close();
    }

    static void Defaults(string root){
        PixelTests.WriteArtwork();
        PixelTests.WritePortrait(Yamada.Source,false);
        string[] Marks()=>File.ReadAllLines(Path.Combine(root,"options.txt"));
        // Null opens Hearth as after a restart.
        JsonElement Open(string? saved,string? options,params Request[] requests){
            if(saved!=null)File.WriteAllText(Path.Combine(root,"settings.txt"),saved.Replace(' ','\n')+"\n");
            if(options!=null)File.WriteAllText(Path.Combine(root,"options.txt"),options.Replace(", ","\n"));
            else if(saved!=null)File.Delete(Path.Combine(root,"options.txt"));
            var opened=new MainWindow();
            var last=Ask(opened,new());
            foreach(var request in requests)last=Ask(opened,request);
            opened.Close();
            return last;
        }
        static string Values(JsonElement reply)=>Text(reply,"opacity")+"/"+Text(reply,"fps");

        var window=Make(root,null,null);
        var values=Scenes.Ids.Select(id=>Values(Ask(window,new(scene:id)))).ToArray();
        window.Close();
        Check(values is ["16/120","16/120","27/120","23/120","24/120","22/120"],"a new user gets 120 FPS in every scene",string.Join(" ",values));
        Check(Values(Open(null,null))=="22/120"&&Values(Open(null,null,new Request(scene:"yukimi")))=="27/120","after a restart, both values still follow the scene",string.Join(", ",Marks()));

        // Nobody can tell whether these numbers were chosen, so an update leaves the frame rate alone. The opacity never changes for another reason than a new scene.
        foreach(var (saved,options,opacity) in new[]{
            ("0 16 15",null,16),("2 16 15",null,27),("0 16 30",null,16),("1 16 30",null,16),("2 27 120",null,27),("2 27 60",null,27),("3 23 60",null,23),("4 24 30",null,24),("4 24 60",null,24),
            ("5 22 30",null,22),("5 22 60",null,22),("0 16 60",""  ,16),("5 22 60","",22),("5 22 60","motion always",22),("2 27 120","motion always",27),
            ("2 27 120","values adjusted",27),("0 16 30","values adjusted",16),("0 16 15","values adjusted",16),("4 24 30","motion always, values adjusted",24),
            ("2 27 0",null,27),("0 16 0",null,16),("5 22 0","values adjusted",22),("0 16 90",null,16),("0 19 30",null,19),("2 20 120",null,20),("3 23 30",null,23),("1 27 120",null,27)}){
            string fps=saved.Split(' ')[2],expected=opacity+"/"+fps;
            var reply=Open(saved,options);
            var kept=File.ReadAllLines(Path.Combine(root,"settings.txt"));
            bool always=options?.Contains("motion")==true;
            var again=Open(null,null);
            var other=Open(null,null,new Request(scene:saved[0]=='1'?"christmas-hearth":"alpine-dusk"));
            Check(Values(reply)==expected&&Text(reply,"motion")==(always?"always":"auto")&&kept.SequenceEqual([saved[..1],opacity.ToString(),fps])
                &&Values(again)==expected&&Text(other,"fps")==fps&&Marks().Contains("motion always")==always,
                $"saved {saved}, {(options==null?"no options":options==""?"empty options":options)}: opens with {expected} and keeps {fps} FPS in another scene",$"{reply}, saved {string.Join(" ",kept)}, then {again}, then {other}, {string.Join(", ",Marks())}");
        }
        Check(Values(Open("0 16 30",null,new Request(scene:"yukimi")))=="27/30","an opacity that Hearth brought still follows the scene, next to a kept frame rate");

        // Each of the two has its own origin.
        Make(root,null,null).Close();
        Check(Values(Open(null,null,new Request(opacity:19),new Request(scene:"yukimi")))=="19/120"&&!Settings.Load(root)!.FpsChosen,"a chosen opacity leaves the frame rate with the scene",string.Join(", ",Marks()));
        Check(Values(Open(null,null,new Request(scene:"alpine-dusk")))=="19/120"&&!Settings.Load(root)!.FpsChosen,"also after a restart",string.Join(", ",Marks()));
        Make(root,null,null).Close();
        Check(Values(Open(null,null,new Request(fps:45),new Request(scene:"yukimi")))=="27/45"&&!Settings.Load(root)!.OpacityChosen,"a chosen frame rate leaves the opacity with the scene",string.Join(", ",Marks()));
        Check(Values(Open(null,null,new Request(scene:"autumn")))=="22/45","also after a restart",string.Join(", ",Marks()));
        Make(root,null,null).Close();
        Open(null,null,new Request(fps:120));
        Check(Settings.Load(root) is {Fps:120,FpsChosen:true,OpacityChosen:false},"asking for 120 FPS is a choice, although it is the start value",string.Join(", ",Marks()));
        Open(null,null,new Request(scene:"yamada"));
        Check(Settings.Load(root) is {Fps:120,FpsChosen:true},"and stays one with the next scene and after a restart",string.Join(", ",Marks()));
        window=Make(root,null,null);
        window.Speed.Value=90;
        Ask(window,new(scene:"yukimi"));
        window.Close();
        Check(Settings.Load(root) is {Opacity:27,Fps:90,FpsChosen:true,OpacityChosen:false},"so does moving the slider",Settings.Load(root));

        // Hearth 0.2.0 only knows settings.txt. After a step back to it, the marks can be about other numbers.
        Make(root,null,null).Close();
        Check(Values(Open("0 16 60",string.Join(", ",Marks())))=="16/60"&&Settings.Load(root)!.FpsChosen,"a frame rate that an earlier version saved since then stays",string.Join(", ",Marks()));
        Make(root,null,null).Close();
        File.WriteAllText(Path.Combine(root,"settings.txt"),"3\n23\n60\n");
        using(new FileStream(Path.Combine(root,"options.txt"),FileMode.Open,FileAccess.Read,FileShare.None))
            Check(Settings.Load(root) is {Fps:60,FpsChosen:true},"options that cannot be read leave the saved frame rate alone",Settings.Load(root));
        Check(Values(Open("0 16 fast",null))=="16/120"&&!Settings.Load(root)!.FpsChosen,"a damaged frame rate counts as none",Settings.Load(root));
        foreach(var file in new[]{Noel.Source,Autumn.Source,Yamada.Source})Directory.Delete(Path.GetDirectoryName(file)!,true);

        window=Make(root,"0\n19\n45\n",null);
        var reply2=Ask(window,new(scene:"yukimi"));
        Check(Values(reply2)=="19/45","saved opacity and FPS survive a scene change",reply2);
        reply2=Ask(window,new(scene:"yukimi",fps:500));
        Check(Text(reply2,"error")!=null&&window.Speed.Value==45,"values out of range change nothing",reply2);
        reply2=Ask(window,new(motion:"always"));
        Check(Text(reply2,"motion")=="always"&&Settings.LoadAlwaysMove(root),"motion override is saved",reply2);
        Ask(window,new(motion:"auto"));
        Check(!Settings.LoadAlwaysMove(root),"motion override is removed");
        Ask(window,new(scene:"yukimi",opacity:27,fps:120));
        window.Close();
        Check(Values(Open(null,null,new Request(scene:"alpine-dusk")))=="27/120"&&Settings.Load(root) is {OpacityChosen:true,FpsChosen:true},"chosen values survive a restart even when they equal a default",Settings.Load(root));
    }

    static void Portrait(string root){
        var folder=Directory.CreateDirectory(Path.Combine(root,"Yamada")).FullName;
        File.WriteAllText(Path.Combine(folder,"portrait.jpg"),"not an image");
        var window=Make(root,"3\n23\n60\n",null);
        var reply=Ask(window,new());
        Check(Text(reply,"scene")=="christmas-hearth","an unreadable portrait falls back to Hearth",reply);
        window.Close();
        Check(File.ReadAllLines(Path.Combine(root,"settings.txt"))[0]=="3","the saved portrait choice is kept");
        window=Make(root,"3\n20\n45\n",null);
        Ask(window,new(scene:"christmas-hearth"));
        window.Close();
        Check(File.ReadAllLines(Path.Combine(root,"settings.txt"))[0]=="0","choosing the fallback scene replaces the saved portrait choice");
        window=Make(root,"2\n27\n60\n",null);
        Check(Text(Ask(window,new(scene:"yamada")),"error")!=null&&Text(Ask(window,new()),"scene")=="yukimi","a failed switch keeps the current scene");
        window.Close();
        Directory.Delete(folder,true);
        // Another build saved a scene that this one does not have.
        window=Make(root,"9\n20\n30\n",null);
        reply=Ask(window,new(opacity:21));
        Check(Text(reply,"scene")=="christmas-hearth"&&Text(reply,"fps")=="30","an unknown saved scene opens Hearth with the saved values",reply);
        window.Close();
        Check(File.ReadAllLines(Path.Combine(root,"settings.txt")) is ["9","21","30"],"the unknown scene stays saved after a slider change and a restart");
        window=new MainWindow();
        Ask(window,new(scene:"alpine-dusk"));
        window.Close();
        Check(File.ReadAllLines(Path.Combine(root,"settings.txt"))[0]=="1","choosing a scene replaces the unknown one");
        window=Make(root,"9\n20\n60\n",null);
        window.Close();
        Check(!Settings.Load(root)!.OpacityChosen,"opening Hearth does not mark the opacity of an unknown scene as chosen");
        window=new MainWindow();
        reply=Ask(window,new(scene:"yukimi"));
        Check(Text(reply,"opacity")=="27"&&Text(reply,"fps")=="60","the next scene then brings its own opacity, and the saved frame rate stays",reply);
        window.Close();
    }

    /// <summary>Noel and Autumn need pictures that only this PC has.</summary>
    static async Task Artwork(string root,Target target){
        var window=Make(root,"5\n22\n30\n",null);
        Check(window.Garden.Visibility==Visibility.Collapsed&&window.Room.Visibility==Visibility.Collapsed,"without artwork, Noel and Autumn are not offered");
        Check(Text(Ask(window,new(scene:"noel")),"error")=="Scene unavailable."&&Text(Ask(window,new()),"scene")=="christmas-hearth","and cannot be chosen");
        window.Close();
        Check(File.ReadAllLines(Path.Combine(root,"settings.txt")) is ["5","22","30"],"but the saved choice is kept until the picture is back");

        PixelTests.WriteArtwork();
        target.Do("large");
        target.Select(true);
        window=new MainWindow();
        Check(Text(Ask(window,new()),"scene")=="autumn","then Autumn opens again");
        window.Close();
        foreach(var (scene,id,marker,opacity,packed) in new[]{(4,"noel","Noel",24,256+61),(5,"autumn","Autumn",22,512+56)})foreach(bool gpu in new[]{true,false}){
            var surface=new FakeSurface{PixelsOnly=!gpu};
            window=Make(root,null,surface);
            var reply=Ask(window,new(scene:id,action:"on"));
            Check(Text(reply,"scene")==id&&Text(reply,"opacity")==opacity.ToString()&&Text(reply,"fps")=="120",$"{id} brings its own values",reply);
            await Task.Delay(300);
            Check(surface.Frames>3&&surface.Alpha==packed&&surface.ArtFrames==(gpu?surface.Frames:0)&&surface.PortraitFrames+surface.SnowFrames==0&&surface.ArtLoads==1,
                $"{id} reaches the native surface with its layout, {(gpu?"drawn by the GPU":"as finished pixels from C#")}",$"{surface.ArtFrames} of {surface.Frames} frames, {surface.Alpha}, {surface.ArtLoads} uploads");
            Check(window.image.Source==null&&window.Local!.Rests==gpu,$"{id} needs no WPF picture for that{(gpu?", and no picture in C#":"")}");
            if(gpu)await Preview(window,surface,id);
            Check(System.Threading.EventWaitHandle.TryOpenExisting(Host.Event(marker+"Active"),out var live),$"{id} announces itself to the chat commands");
            live?.Dispose();
            surface.Fails=true;
            await Task.Delay(200);
            Check(window.image.Visibility==Visibility.Visible&&Filled(window.image.Source),$"{id} continues in WPF after a failure");
            surface.Fails=false;
            Ask(window,new(fps:0));
            Ask(window,new(action:"on"));
            await Task.Delay(100);
            int frames=surface.Frames;
            await Task.Delay(200);
            Check(surface.Frames==frames,$"{id} at zero FPS does no work",surface.Frames-frames);
            window.Close();
            Check(File.ReadAllLines(Path.Combine(root,"settings.txt"))[0]==scene.ToString(),$"{id} keeps its number in settings.txt");
            if(gpu)await OldLibrary(root,scene,id,opacity);
        }
        window=Make(root,null,null);
        PixelTests.WritePortrait(Yamada.Source,false);
        window.Close();
        window=Make(root,null,null);
        var content=(FrameworkElement)window.Content;
        content.Measure(new Size(574,double.PositiveInfinity));
        content.Arrange(new Rect(0,0,574,620));content.UpdateLayout();
        foreach(var button in new[]{window.Fire,window.Snow,window.Gate,window.Portrait,window.Room,window.Garden}){
            var text=(FrameworkElement)VisualTreeHelper.GetChild(VisualTreeHelper.GetChild(button,0),0);
            text.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            var border=(Border)VisualTreeHelper.GetChild(button,0);
            double room=button.ActualWidth-border.Padding.Left-border.Padding.Right;
            Check(button.IsVisible||button.Visibility==Visibility.Visible&&text.DesiredSize.Width<=room+.5,$"six scenes: the name {button.Content} fits",$"{text.DesiredSize.Width:F1} of {room:F1}");
        }
        window.Close();
        foreach(var file in new[]{Noel.Source,Autumn.Source,Yamada.Source})Directory.Delete(Path.GetDirectoryName(file)!,true);
    }

    /// <summary>The controller opens while the GPU draws the scene.</summary>
    static async Task Preview(MainWindow window,FakeSurface surface,string id){
        OffScreen(window);
        await Task.Delay(500);
        Check(surface.Previews>5&&surface.Waits==0&&surface.ArtFrames==surface.Frames&&(Picture(window)[0]&0xffffff) is >0 and <1000,
            $"{id}: the preview is a copy from the GPU",$"{surface.Previews} copies, {surface.Waits} waits");
        Check(window.Local!.Rests,$"{id}: C# keeps no picture for that");
        surface.NoPreview=true;
        await Task.Delay(200);
        var drawn=Picture(window);
        await Task.Delay(200);
        Check(!Picture(window).Skip(1).SequenceEqual(drawn.Skip(1)),$"{id}: a surface without preview copies leaves the preview to C#");
        surface.NoPreview=false;
        await Task.Delay(200);
        Check(window.Local.Rests,$"{id}: C# gives its picture up again when the GPU takes over");
        Ask(window,new(fps:0));
        Check((Picture(window)[0]&0xffffff)==surface.ArtFrames,$"{id}: freezing leaves the preview at the moment of the overlay",$"{Picture(window)[0]&0xffffff} of {surface.ArtFrames}");
        Ask(window,new(fps:30));
        window.WindowState=WindowState.Minimized;
        await Task.Delay(100);
    }

    /// <summary>
    /// Hearth next to a library from before Noel and Autumn. That one takes the number for the layout as a very high opacity and uses the edges of Yukimi.
    /// So WPF has to draw, and the result has to be what the current library would show.
    /// </summary>
    static async Task OldLibrary(string root,int scene,string id,int opacity){
        PixelTests.WritePortrait(Yamada.Source,false);
        var surface=new FakeSurface{Layouts=false};
        var window=Make(root,null,surface);
        Ask(window,new(scene:id,action:"on"));
        await Task.Delay(300);
        var reply=Ask(window,new(fps:0));
        await Task.Delay(100);
        Check(surface.Frames==0&&Text(reply,"backend")=="wpf"&&Text(reply,"state")=="frozen"&&window.image.Visibility==Visibility.Visible,$"{id} with an older library is drawn by WPF",$"{surface.Frames} native frames, {reply}");
        Check(surface.Closed==1,"and Hearth asks that library only once",surface.Closed);
        var top=(Visual)PresentationSource.FromVisual(window.image).RootVisual;
        double dpi=96*VisualTreeHelper.GetDpi(top).DpiScaleX;
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(1280,720,dpi,dpi,PixelFormats.Pbgra32);
        bitmap.Render(top);
        var shown=new int[1280*720];
        bitmap.CopyPixels(shown,1280*4,0);
        var picture=scene==4?new Noel().Frame(window.sceneTime,false):new Autumn().Frame(window.sceneTime,false);
        // Autumn is two pixels larger than the window, so only its strength is compared.
        int most=0,alpha=(int)(opacity*2.56);
        for(int i=0;i<shown.Length;i++){
            double r=Math.Sqrt(Math.Pow((i%1280/1280.0-.5)/.41,2)+Math.Pow((i/1280/720.0-.5)/.59,2));
            int edge=(int)(255*Math.Clamp(r<.53?r*.089:.047+(r-.53)*2.028,0,1)),a=scene==4?(164+edge*91/255)*alpha>>8:alpha;
            most=Math.Max(most,Math.Abs((shown[i]>>24&255)-(a*255>>8)));
            if(scene==4)for(int shift=0;shift<24;shift+=8)most=Math.Max(most,Math.Abs((shown[i]>>shift&255)-((picture[i]>>shift&255)*a>>8)));
        }
        Check(most<=UnitTests.MaskLimit,$"{id} then looks as with the current library",most);
        foreach(var other in new[]{"yukimi","yamada"}){
            int before=surface.Frames;
            Ask(window,new(scene:other));
            await Task.Delay(200);
            reply=Ask(window,new());
            Check(Text(reply,"backend")=="native"&&surface.Frames>before,$"and that library still shows {other}",reply);
        }
        window.Close();
        Directory.Delete(Yamada.Folder,true);
    }

    /// <summary>Yamada with a made-up picture: which side draws, and that every other rule still holds.</summary>
    static async Task PortraitOnGpu(string root,Target target){
        PixelTests.WritePortrait(Yamada.Source,false);
        target.Do("large");
        target.Select(false);
        var surface=new FakeSurface();
        var window=Make(root,"3\n23\n60\n",surface);
        OffScreen(window);
        var reply=Ask(window,new(action:"on"));
        Check(Text(reply,"state")=="waiting"&&surface.Loads==0&&surface.Frames==0,"Yamada without Codex draws and uploads nothing",reply);
        target.Select(true);
        // Without a window, Hearth looks for one every two seconds. On a busy PC it can take longer until the first frames.
        for(int i=0;i<80&&Text(Ask(window,new()),"state")!="live";i++)await Task.Delay(100);
        await Task.Delay(500);
        reply=Ask(window,new());
        Check(Text(reply,"state")=="live"&&Text(reply,"backend")=="native"&&surface.Frames>0&&surface.PortraitFrames==surface.Frames,
            "while the controller is visible, the GPU still draws the overlay",$"{surface.PortraitFrames} of {surface.Frames}, {reply}");
        int frames=surface.Frames,own=surface.Previews,shown=Picture(window)[0];
        await Task.Delay(1000);
        Check(surface.Previews-own is >=20 and <=32&&surface.Frames-frames>50&&Picture(window)[0]!=shown&&surface.Waits==0,
            "the preview gets up to 30 copies a second and never waits",$"{surface.Previews-own} of {surface.Frames-frames}, {surface.Waits} waits");
        surface.NoPreview=true;
        await Task.Delay(200);
        var drawn=Picture(window);
        await Task.Delay(200);
        Check(!Picture(window).Skip(1).SequenceEqual(drawn.Skip(1)),"a surface without preview copies leaves the preview to the CPU");
        surface.NoPreview=false;
        Ask(window,new(fps:0));
        await Task.Delay(100);
        Ask(window,new(opacity:24));
        Check(surface.Waits>0&&Picture(window)[0]==(unchecked((int)0xff000000)|surface.PortraitFrames),"a still scene gets its preview at once",surface.Waits);
        Ask(window,new(opacity:25));
        Ask(window,new(opacity:26));
        Check(Picture(window)[0]==(unchecked((int)0xff000000)|surface.PortraitFrames),"also after two changes in a row",$"{Picture(window)[0]&0xffffff} of {surface.PortraitFrames}");
        int behind=0;
        for(int i=0;i<10;i++){
            Ask(window,new(fps:120));
            await Task.Delay(100+i*3);
            Ask(window,new(fps:0));
            if(Picture(window)[0]!=(unchecked((int)0xff000000)|surface.PortraitFrames))behind++;
        }
        Check(behind==0,"freezing at any moment leaves the preview at the moment of the overlay",$"{behind} of 10");
        Ask(window,new(fps:60,opacity:23));
        window.WindowState=WindowState.Minimized;
        await Task.Delay(300);
        frames=surface.Frames;own=surface.PortraitFrames;int copies=surface.Previews;
        await Task.Delay(500);
        Check(surface.Previews==copies,"a minimized controller gets no copies",surface.Previews-copies);
        Check(surface.PortraitFrames>own+10&&surface.PortraitFrames-own==surface.Frames-frames&&surface.Loads==1,
            "with the controller minimized, the GPU draws every frame",$"{surface.PortraitFrames-own} of {surface.Frames-frames}, {surface.Loads} uploads");
        Check(surface.Alpha==-58&&(surface.Width,surface.Height)==(1280,720)&&!HasFocus(),"opacity and size are right, and Hearth takes no focus",$"{surface.Alpha} {surface.Width}x{surface.Height}, focus {HasFocus()}");
        reply=Ask(window,new());
        Check(reply.GetProperty("scene").GetString()=="yamada"&&Text(reply,"visible")=="True","the reply names Yamada",reply);

        Ask(window,new(fps:0));
        await Task.Delay(200);
        reply=Ask(window,new());
        frames=surface.Frames;var still=surface.Data;
        await Task.Delay(300);
        Check(Text(reply,"state")=="frozen"&&surface.Frames==frames,"Yamada at zero FPS does no work",$"{surface.Frames-frames} frames, {reply}");
        Ask(window,new(opacity:40));
        Check(surface.Alpha==-102&&surface.Frames==frames+1&&surface.Data.SequenceEqual(still),"a new opacity repeats the same moment",surface.Alpha);
        target.Do("small");
        await Task.Delay(300);
        Check((surface.Width,surface.Height)==(900,1000)&&!surface.Data.SequenceEqual(still)&&surface.Data.Take(8).SequenceEqual(still.Take(8)),
            "a resize moves the portrait but not the time",$"{surface.Width}x{surface.Height}");
        window.pauses.DisplayOff=true;
        frames=surface.Frames;
        Ask(window,new(opacity:10));
        await Task.Delay(100);
        Check(surface.Frames==frames,"a dark display draws nothing");
        window.pauses.DisplayOff=false;
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionLock);
        await Task.Delay(100);
        frames=surface.Frames;
        Ask(window,new(opacity:23));
        await Task.Delay(100);
        Check(surface.Frames==frames,"a locked session draws no portrait");
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionUnlock);
        await Task.Delay(100);
        Check(surface.Alpha==-58&&surface.Frames==frames+1,"unlock shows the new opacity",surface.Alpha);

        Ask(window,new(fps:60));
        await Task.Delay(200);
        var old=Picture(window);
        await Task.Delay(200);
        Check(old.Length==0&&Picture(window).Length==0,"while the GPU draws, there is no WPF picture");
        surface.Fails=true;
        await Task.Delay(200);
        reply=Ask(window,new());
        Check(Text(reply,"backend")=="wpf"&&Text(reply,"state")=="live"&&window.image.Visibility==Visibility.Visible,"a lost device shows the CPU picture",reply);
        var first=Picture(window);
        await Task.Delay(200);
        Check(first.Any(p=>p!=0)&&!Picture(window).SequenceEqual(first),"that picture is new and moves");
        Ask(window,new(fps:0));
        var wide=new Yamada();
        Check(Picture(window).SequenceEqual(wide.Frame(window.sceneTime,false,900/1000.0)),"and it has the shape of the Codex window");
        Ask(window,new(fps:60));
        surface.Fails=false;
        reply=Ask(window,new(action:"on"));
        await Task.Delay(100);
        Check(Text(reply,"backend")=="native"&&surface.Loads==2&&window.image.Visibility==Visibility.Hidden,"asking again returns to the GPU",$"{surface.Loads} uploads, {reply}");
        Ask(window,new(scene:"yukimi"));
        await Task.Delay(200);
        own=surface.PortraitFrames;frames=surface.Frames;int snow=surface.SnowFrames;
        await Task.Delay(300);
        Check(surface.PortraitFrames==own&&surface.Frames>frames&&surface.SnowFrames-snow==surface.Frames-frames&&surface.SnowLoads==1,
            "after a scene change the GPU draws Yukimi",$"{surface.SnowFrames-snow} of {surface.Frames-frames}, {surface.SnowLoads} uploads");
        surface.PixelsOnly=true;
        Ask(window,new(scene:"yamada"));Ask(window,new(scene:"yukimi"));
        await Task.Delay(100);
        frames=surface.Frames;snow=surface.SnowFrames;
        await Task.Delay(300);
        Check(surface.SnowFrames==snow&&surface.Frames>frames,"a surface that cannot draw Yukimi gets finished pixels");
        window.Close();

        surface=new FakeSurface{PixelsOnly=true};
        window=Make(root,"3\n23\n60\n",surface);
        reply=Ask(window,new(action:"on"));
        await Task.Delay(400);
        Check(Text(reply,"backend")=="native"&&surface.Frames>5&&surface.PortraitFrames==0&&surface.Loads==1,"without portrait support the CPU draws Yamada",$"{surface.Frames} frames, {surface.Loads} uploads");
        window.Close();
        Directory.Delete(Yamada.Folder,true);
    }
    static int[] Picture(MainWindow window){
        if(window.image.Source is not System.Windows.Media.Imaging.BitmapSource bitmap)return [];
        var pixels=new int[bitmap.PixelWidth*bitmap.PixelHeight];
        bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);
        return pixels;
    }
    [System.Runtime.InteropServices.DllImport("user32")]static extern nint GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32")]static extern uint GetWindowThreadProcessId(nint window,out int process);
    static bool HasFocus(){GetWindowThreadProcessId(GetForegroundWindow(),out int process);return process==Environment.ProcessId;}

    static async Task Waiting(string root,Target target){
        target.Select(false);
        var window=Make(root,"2\n27\n60\n",new FakeSurface());
        OffScreen(window);
        var reply=Ask(window,new(action:"on"));
        Check(Text(reply,"state")=="waiting"&&Text(reply,"visible")=="False","without Codex the reply says waiting",reply);
        Check(window.WindowState==WindowState.Normal&&window.Status.Text.Contains("No Codex window"),"the controller stays open and explains why",window.Status.Text);
        target.Select(true);
        Check(Text(Ask(window,new()),"state")=="waiting","a status request only reads and does not search");
        await Task.Delay(3000);
        reply=Ask(window,new());
        Check(Text(reply,"state")=="live"&&Text(reply,"visible")=="True","a Codex window that opens later is found",reply);
        await Task.Delay(700);
        reply=Ask(window,new());
        Check(reply.GetProperty("renderedFps").GetDouble()>10,"measured FPS is reported soon after the start",reply);
        Ask(window,new(action:"off"));
        reply=Ask(window,new(action:"on"));
        Check(window.WindowState==WindowState.Minimized&&Text(reply,"visible")=="True","with Codex open the first reply says visible",reply);
        window.Close();
    }

    static async Task Frozen(string root,Target target){
        var window=Make(root,"2\n20\n0\n",new FakeSurface());
        var reply=Ask(window,new(action:"on"));
        Check(Text(reply,"state")=="frozen"&&Text(reply,"backend")=="native","zero FPS reports a frozen scene",reply);
        window.Close();

        // Refuse every placement for a while, as Windows can during a display change. How many it takes depends on the other windows of the PC.
        // An overlay that nobody can see is covered, also at zero FPS: the scene is not what keeps it away.
        var surface=new FakeSurface();
        window=Make(root,"2\n20\n0\n",surface);
        int moves=0;
        bool refuse=true;
        var place=window.move;
        window.move=(h,after,r,flags)=>{moves++;return !refuse&&place(h,after,r,flags);};
        reply=Ask(window,new(action:"on"));
        Check(moves>0&&Text(reply,"state")=="covered"&&Text(reply,"visible")=="False","nothing is called frozen while Windows refuses every place",$"{moves} moves, {reply}");
        refuse=false;
        Check(await Settles(()=>Text(reply=Ask(window,new()),"state")=="frozen"&&Text(reply,"visible")=="True"),"a refused placement is tried again",$"{moves} moves, {reply}");
        await Task.Delay(300);
        int before=surface.Frames,moved=moves;
        await Task.Delay(300);
        Check(surface.Frames==before&&moves==moved,"a frozen scene does no work while nothing changes",$"{surface.Frames-before} frames, {moves-moved} moves");
        Check(window.image.Source==null,"without a visible controller, native drawing needs no WPF picture");
        Ask(window,new(opacity:40));
        Check(surface.Alpha==102&&surface.Frames==before+1,"a frozen scene shows a new opacity at once",surface.Alpha);
        var folder=Path.Combine(root,"frozen-log");
        window.log=new FrameLog(folder);
        await Task.Delay(100);
        Ask(window,new(opacity:39));
        await Task.Delay(100);
        Ask(window,new(opacity:40));
        window.log.Save();
        var lines=File.ReadAllLines(Path.Combine(folder,"frames.csv")).Skip(1).Select(l=>l.Split(',')).ToArray();
        Check(lines.Length==2&&lines.All(l=>l[6]=="0.00"&&l[^1]=="1"),"--measure also lists frames of a frozen scene, without a gap",string.Join(" | ",lines.Select(l=>string.Join(",",l))));
        window.log=null;
        static string[][] Rows(MainWindow window,string folder){
            window.log!.Save();window.log=null;
            return File.ReadAllLines(Path.Combine(folder,"frames.csv")).Skip(1).Select(l=>l.Split(',')).ToArray();
        }
        target.Do("small");
        await Task.Delay(300);
        Check((surface.Width,surface.Height)==(900,1000),"a frozen scene follows a resize",$"{surface.Width}x{surface.Height}");
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionLock);
        await Task.Delay(100);
        before=surface.Frames;
        reply=Ask(window,new(opacity:10));
        await Task.Delay(100);
        Check(Text(reply,"state")=="paused"&&Text(reply,"opacity")=="10"&&surface.Frames==before,"a locked session draws nothing for a new opacity",$"{surface.Frames-before} frames, {reply}");
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionUnlock);
        await Task.Delay(100);
        Check(surface.Alpha==25&&surface.Frames==before+1,"unlock shows the new opacity with one frame",$"alpha {surface.Alpha}, {surface.Frames-before} frames");
        surface.Dead=true;
        await Task.Delay(800);
        reply=Ask(window,new());
        Check(Text(reply,"state")=="frozen"&&Text(reply,"backend")=="wpf"&&surface.Closed==1&&window.image.Visibility==Visibility.Visible,
            "a frozen scene notices a lost device and shows the WPF image",reply);
        surface.Dead=false;before=surface.Frames;
        window.log=new FrameLog(folder);
        reply=Ask(window,new(action:"on"));
        Check(Text(reply,"backend")=="native"&&surface.Frames==before+1&&window.image.Visibility==Visibility.Hidden,"a new surface shows the frozen moment again",reply);
        lines=Rows(window,folder);
        Check(lines.Length==1&&lines[0][8]=="1"&&lines[0][^1]=="1","--measure lists the frame that opened the surface",string.Join(" | ",lines.Select(l=>string.Join(",",l))));
        Ask(window,new(fps:1));
        await Task.Delay(100);
        window.log=new FrameLog(folder);
        Ask(window,new(opacity:12));
        Ask(window,new(scene:"christmas-hearth"));
        lines=Rows(window,folder);
        Check(lines.Length==1&&lines[0][7]=="0"&&lines[0][^1]=="1","--measure marks the frame of a new scene while the clock runs",string.Join(" | ",lines.Select(l=>string.Join(",",l))));
        window.Close();
        Check(surface.Closed==2,"closing Hearth releases the native surface");
    }

    static async Task Fallback(string root,Target target){
        var surface=new FakeSurface{Fails=true};
        var window=Make(root,"2\n20\n60\n",surface);
        var reply=Ask(window,new(action:"on"));
        Check(Text(reply,"visible")=="True"&&Text(reply,"backend")=="wpf","a native failure falls back to WPF",reply);
        surface.Fails=false;
        await Task.Delay(100);
        Check(surface.Frames==0,"the fallback does not retry on every frame");
        reply=Ask(window,new(action:"on"));
        Check(Text(reply,"backend")=="native"&&surface.Frames>0&&window.image.Visibility==Visibility.Hidden,"asking again returns to native drawing",reply);
        surface.Fails=true;
        await Task.Delay(200);
        reply=Ask(window,new());
        Check(Text(reply,"backend")=="wpf"&&Text(reply,"state")=="live"&&window.image.Visibility==Visibility.Visible,"a failure while running shows the WPF image",reply);
        window.Close();
    }

    [System.Runtime.InteropServices.DllImport("user32")]static extern bool GetWindowRect(nint window,out RectI r);
    [System.Runtime.InteropServices.DllImport("user32")]static extern bool GetClientRect(nint window,out RectI r);
    [System.Runtime.InteropServices.DllImport("user32")]static extern int MapWindowPoints(nint from,nint to,ref RectI r,int points);
    [System.Runtime.InteropServices.DllImport("user32")]static extern nint GetWindow(nint window,uint command);
    [System.Runtime.InteropServices.DllImport("user32")]static extern bool IsWindowVisible(nint window);
    static string Order(MainWindow window,nint target){
        nint own=new System.Windows.Interop.WindowInteropHelper(window.overlay!).Handle;var list=new List<string>();
        for(nint h=GetWindow(target,3);h!=0&&list.Count<12;h=GetWindow(h,3))if(IsWindowVisible(h)){GetWindowThreadProcessId(h,out int id);GetWindowRect(h,out var r);list.Add((h==own?"OVERLAY":System.Diagnostics.Process.GetProcessById(id).ProcessName)+$" {r.left},{r.top}");}
        return $"{Text(Ask(window,new()),"state")} visible {window.overlay!.IsVisible} above: "+string.Join(" | ",list);
    }
    /// <summary>Waits until something is true and stays true for a tenth of a second. How long that takes depends on what else the PC does.</summary>
    static async Task<bool> Settles(Func<bool> there,int limit=5000){
        var clock=System.Diagnostics.Stopwatch.StartNew();
        for(long since=-1;clock.ElapsedMilliseconds<limit;await Task.Delay(10)){
            if(!there())since=-1;
            else if(since<0)since=clock.ElapsedMilliseconds;
            else if(clock.ElapsedMilliseconds-since>=100)return true;
        }
        return false;
    }
    /// <summary>The overlay has exactly the place of the content of this window and no window between them lies over it.</summary>
    static bool On(MainWindow window,nint target){
        if(window.overlay?.IsVisible!=true)return false;
        nint own=new System.Windows.Interop.WindowInteropHelper(window.overlay).Handle,above=target;
        if(!GetWindowRect(own,out var a)||!GetClientRect(target,out var b))return false;
        MapWindowPoints(target,0,ref b,2);
        do above=GetWindow(above,3);
        while(above!=0&&above!=own&&(!IsWindowVisible(above)||!GetWindowRect(above,out var c)||c.left>=b.right||c.right<=b.left||c.top>=b.bottom||c.bottom<=b.top));
        return a.Equals(b)&&above==own;
    }

    /// <summary>
    /// The Codex app opens more windows than the main one: a small helper that stays on top, see-through layers, dialogs, chats of their own.
    /// Tests never take the focus, so they tell Hearth which window is active.
    /// </summary>
    static async Task SideWindows(string root,Target target){
        target.Do("large");
        target.Select(true);
        PixelTests.WriteArtwork();
        PixelTests.WritePortrait(Yamada.Source,false);
        nint main=target.Open("main"),active=main;
        var window=Make(root,"2\n20\n60\n",new FakeSurface());
        window.foreground=()=>active;
        Ask(window,new(action:"on"));
        Check(await Settles(()=>On(window,main)),"the overlay lies on the main window");
        foreach(var kind in new[]{"hud","veil","dialog","tool","chat","pinned chat"}){
            active=target.Open(kind);
            // Long enough for a wrong move to happen, see Track.
            await Task.Delay(700);
            string? state=null;
            Check(await Settles(()=>(state=Text(Ask(window,new()),"state"))=="live"&&On(window,main)),$"{kind}: opening it leaves the overlay on the main window",state);
            active=main;
            Check(await Settles(()=>On(window,main)),$"{kind}: also after a click on the main window behind it");
            target.Do("close side");
            Check(await Settles(()=>On(window,main)),$"{kind}: and after it closes");
        }
        // On a PC with more than one display, WPF does not draw outside of them. What it does to the place of the overlay with each picture does not show there.
        foreach(var scene in Scenes.Ids){
            Ask(window,new(scene:scene));
            active=target.Open("chat");
            await Task.Delay(100);
            bool open=On(window,main);
            active=main;target.Do("close side");
            await Task.Delay(100);
            Check(open&&On(window,main),$"{scene} keeps its place while a side window comes and goes");
        }
        window.Close();

        foreach(var kind in new[]{"hud","veil","chat","pinned chat"}){
            active=target.Open(kind);
            window=Make(root,"2\n20\n60\n",new FakeSurface());
            window.foreground=()=>active;
            Ask(window,new(action:"on"));
            Check(await Settles(()=>On(window,main)),$"{kind}: Hearth started while it is active finds the main window");
            window.Close();
        }

        foreach(var file in new[]{Noel.Source,Autumn.Source,Yamada.Source})Directory.Delete(Path.GetDirectoryName(file)!,true);
    }

    /// <summary>Hearth keeps only what the selected scene needs, and gives the rest back once.</summary>
    static async Task Memory(string root,Target target){
        target.Do("large");
        target.Select(true);
        PixelTests.WriteArtwork();
        PixelTests.WritePortrait(Yamada.Source,false);
        nint main=target.Open("main");
        var surface=new FakeSurface();
        var window=Make(root,"3\n23\n60\n",surface);
        window.foreground=()=>main;
        object? Field(string name)=>typeof(MainWindow).GetField(name,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(window);
        string Kept()=>string.Join(" ",new[]{"gate","portrait","room","garden"}.Where(name=>Field(name)!=null)
            .Concat(((Scene?[])Field("scenes")!).Select((s,i)=>s==null?"":"scene"+i)).Where(s=>s!=""));
        System.Windows.Interop.RenderMode? Mode(Window? of)=>
            of!=null&&PresentationSource.FromVisual(of) is System.Windows.Interop.HwndSource{CompositionTarget:{} t}?t.RenderMode:null;
        const System.Windows.Interop.RenderMode without=System.Windows.Interop.RenderMode.SoftwareOnly,with=System.Windows.Interop.RenderMode.Default;
        Ask(window,new(action:"on"));
        var kept=new List<string>();
        foreach(var scene in Scenes.Ids){Ask(window,new(scene:scene));await Task.Delay(30);kept.Add(Kept());}
        Check(kept.SequenceEqual(["scene0","scene1","gate","portrait","room","garden"]),"only the selected scene stays in memory",string.Join(", ",kept));
        static int[] Pixels(System.Windows.Media.Imaging.BitmapSource image){
            var pixels=new int[image.PixelWidth*image.PixelHeight];
            image.CopyPixels(pixels,image.PixelWidth*4,0);
            return pixels;
        }
        bool same=true;
        foreach(bool night in new[]{false,true}){
            Scene used=new(night),fresh=new(night);
            foreach(double t in new[]{1.0,7.5,3})used.Frame(t);
            used.Frame(5);fresh.Frame(5);
            same&=Pixels(used.Image).SequenceEqual(Pixels(fresh.Image));
        }
        var seen=new Torii();
        foreach(double t in new[]{1.0,7.5,3})seen.Frame(t,false);
        same&=seen.Frame(5,false).SequenceEqual(new Torii().Frame(5,false));
        var met=new Yamada();
        foreach(double t in new[]{1.0,7.5,3})met.Frame(t,false,1.5);
        same&=met.Frame(5,false,1.5).SequenceEqual(new Yamada().Frame(5,false,1.5));
        Check(same,"a scene that is made again looks the same at the same moment");
        int collected=GC.CollectionCount(2);
        bool waits=window.tidy.IsEnabled;
        await Task.Delay(2500);
        int once=GC.CollectionCount(2)-collected;
        await Task.Delay(2500);
        Check(waits&&!window.tidy.IsEnabled&&once>0&&GC.CollectionCount(2)-collected==once,"after scene changes, the rest is collected once",$"{once}, then {GC.CollectionCount(2)-collected}");

        Ask(window,new(scene:"yamada"));
        await Task.Delay(100);
        Check(Mode(window.overlay)==without&&window.image.Source==null,"while the native surface draws, WPF needs no graphics device and no picture",Mode(window.overlay));
        OffScreen(window);
        await Task.Delay(200);
        Check(Mode(window)==with&&Mode(window.overlay)==with&&Filled(window.Art.Source),"the open controller gets both",Mode(window));
        window.WindowState=WindowState.Minimized;
        await Task.Delay(200);
        object? picture=typeof(Yamada).GetField("image",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(Field("portrait"));
        Check(Mode(window)==without&&window.image.Source==null&&window.Art.Source==null&&picture==null&&window.tidy.IsEnabled,"and gives them back when it is minimized",$"{Mode(window)} {picture}");
        window.WindowState=WindowState.Normal;
        await Task.Delay(200);
        Check(Filled(window.Art.Source),"the preview returns with the controller");
        window.WindowState=WindowState.Minimized;
        await Task.Delay(100);
        surface.Fails=true;
        await Task.Delay(100);
        Check(Mode(window.overlay)==with&&Filled(window.image.Source),"after a failure, WPF draws with its device",Mode(window.overlay));
        surface.Fails=false;
        Ask(window,new(action:"on"));
        await Task.Delay(100);
        Check(Mode(window.overlay)==without,"and gives it back when the native surface works again",Mode(window.overlay));

        // The finished picture in C#: there while C# draws, gone while the GPU does, and never a new one for each frame.
        foreach(var (scene,name,field) in new[]{("yamada","portrait","pixels"),("yukimi","gate","output"),("noel","room","pixels")}){
            int[] Finished()=>(int[])(name=="room"?typeof(Artwork):Field(name)!.GetType()).GetField(field,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(Field(name))!;
            surface.PixelsOnly=true;
            // The library is asked once for each new surface, so the scene has to change.
            Ask(window,new(scene:"alpine-dusk"));
            Ask(window,new(scene:scene,action:"on"));
            await Task.Delay(100);
            var one=Finished();int before=surface.Frames;
            await Task.Delay(150);
            Check(one.Length==1280*720&&ReferenceEquals(one,Finished())&&surface.Frames>before+2,$"{scene}: C# draws every frame into the same picture",$"{one.Length}, {surface.Frames-before} frames");
            surface.PixelsOnly=false;
            window.tidy.Stop();
            Ask(window,new(action:"on"));
            await Task.Delay(150);
            Check(Finished().Length==0&&window.tidy.IsEnabled,$"{scene}: it goes when the GPU takes over, and the memory is collected",Finished().Length);
            window.tidy.Stop();
            await Task.Delay(150);
            Check(!window.tidy.IsEnabled,$"{scene}: once, not with every frame");
            window.WindowState=WindowState.Normal;
            await Task.Delay(300);
            Check(Filled(window.Art.Source)&&Finished().Length==0==(scene!="yukimi"),$"{scene}: with the controller open, only the preview of Yukimi needs one",Finished().Length);
            surface.Fails=true;
            await Task.Delay(200);
            Ask(window,new(fps:0));
            double aspect=surface.Width/(double)surface.Height;
            var fresh=scene=="yamada"?new Yamada().Frame(window.sceneTime,false,aspect):scene=="yukimi"?new Torii().Frame(window.sceneTime,false):new Noel().Frame(window.sceneTime,false);
            Check(Finished().SequenceEqual(fresh)&&Picture(window).SequenceEqual(fresh),$"{scene}: made again after a failure, it is the same picture as from a new scene");
            surface.Fails=false;
            Ask(window,new(fps:60,action:"on"));
            window.WindowState=WindowState.Minimized;
            await Task.Delay(150);
            Check(Finished().Length==0&&window.image.Source==null,$"{scene}: and it goes again",Finished().Length);
        }
        Ask(window,new(scene:"alpine-dusk"));
        await Task.Delay(100);
        Check(Mode(window.overlay)==with,"Alpine Dusk, which WPF draws, has the device",Mode(window.overlay));
        Ask(window,new(action:"off"));
        Check(Mode(window)==without&&window.tidy.IsEnabled,"off needs none",Mode(window));
        window.Close();
        Check(!window.tidy.IsEnabled,"a closed Hearth collects nothing");
        foreach(var file in new[]{Noel.Source,Autumn.Source,Yamada.Source})Directory.Delete(Path.GetDirectoryName(file)!,true);
    }

    /// <summary>The overlay moves with the Codex window because Windows reports each move. Without its clock, Hearth can no longer look by itself.</summary>
    static async Task Following(string root,Target target){
        target.Do("large");target.Do("home");
        target.Select(true);
        nint main=target.Open("main");
        var surface=new FakeSurface();
        var window=Make(root,"2\n20\n0\n",surface);
        window.foreground=()=>main;
        Ask(window,new(action:"on"));
        // Every change of the active window on this PC starts this time again, so other programs can prolong it.
        for(int i=0;i<60&&window.timer.Interval.TotalMilliseconds!=100;i++)await Task.Delay(100);
        Check(On(window,main)&&window.timer.Interval.TotalMilliseconds==100,"at rest, ten looks a second are enough",window.timer.Interval);
        var set=window.move;int moves=0;
        window.move=(h,after,r,flags)=>{moves++;return set(h,after,r,flags);};
        async Task<bool> Arrives(Func<bool> there,int wait=60){
            window.timer.Stop();
            for(int i=0;i<wait/5&&!there();i++)await Task.Delay(5);
            return there();
        }
        target.Do("shift");
        bool moved=await Arrives(()=>On(window,main));
        // The handler has to survive a collection.
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        target.Do("shift");
        Check(moved&&await Arrives(()=>On(window,main)),"a move reaches the overlay without the clock",$"{moved} {Order(window,main)}");
        // WPF and other programs can move the overlay as well.
        window.timer.Start();
        SetWindowPos(new System.Windows.Interop.WindowInteropHelper(window.overlay!).Handle,0,-14000,-14000,0,0,0x15);
        Check(await Settles(()=>On(window,main)),"an overlay that something else moved returns",Order(window,main));
        int frames=surface.Frames;
        target.Do("small");
        Check(await Arrives(()=>On(window,main)&&(surface.Width,surface.Height)==(900,1000))&&surface.Placed==(900,1000)&&surface.Frames>frames,
            "so does a new size, with a fitting picture",$"{surface.Placed}, {surface.Width}x{surface.Height}, {surface.Frames-frames} frames, {Order(window,main)}");
        target.Do("large");
        await Arrives(()=>On(window,main));
        Ask(window,new(fps:60));
        moves=0;
        // At this speed, moves have to wait for each other. The last one must not get lost.
        int missed=0;
        for(int i=0;i<4;i++){
            await Task.Run(()=>target.Do("drag"));
            if(!await Arrives(()=>On(window,main)))missed++;
        }
        Check(missed==0,"no drag ends behind the window",$"{missed} of 4");
        moves=0;
        // Counts frames while the drag keeps Windows busy with events.
        var drag=Task.Run(()=>target.Do("drag"));
        await Task.Delay(100);
        window.timer.Stop();
        frames=surface.Frames;
        long began=System.Diagnostics.Stopwatch.GetTimestamp();
        await drag;
        double rate=(surface.Frames-frames)/System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds;
        Check(await Arrives(()=>On(window,main))&&moves is >20 and <=1000,"a fast drag ends in the right place",$"{moves} moves");
        Check(rate>50,"and takes no frames away",$"{rate:F1} per second");
        Console.WriteLine($"      {rate:F1} frames per second");
        target.Do("minimize");
        Check(await Arrives(()=>!window.overlay!.IsVisible,300),"minimizing Codex hides the overlay without the clock");
        target.Do("restore");
        window.timer.Start();
        for(int i=0;i<100&&!On(window,main);i++)await Task.Delay(5);
        Check(On(window,main)&&window.timer.Interval.TotalMilliseconds==30,"and restoring brings it back",$"{window.timer.Interval} {Order(window,main)}");
        target.Do("home");
        target.Do("cover");
        for(int i=0;i<200&&window.overlay!.IsVisible;i++)await Task.Delay(10);
        bool hidden=!window.overlay!.IsVisible;
        bool? inPlace=null;
        void Shown(object sender,DependencyPropertyChangedEventArgs e){
            GetWindowRect(new System.Windows.Interop.WindowInteropHelper(window.overlay!).Handle,out var a);
            if((bool)e.NewValue)inPlace=GetWindowRect(main,out var b)&&a.Equals(b);
        }
        window.overlay.IsVisibleChanged+=Shown;
        target.Do("shift");
        target.Do("small");
        for(int i=0;i<200&&!On(window,main);i++)await Task.Delay(10);
        window.overlay.IsVisibleChanged-=Shown;
        target.Do("uncover");
        target.Do("large");
        Check(hidden&&inPlace==true,"an overlay that was hidden does not appear at its old place first",$"{hidden} {inPlace}");

        // Moves of another window are none of its business.
        nint side=target.Open("chat");
        await Task.Delay(50);
        moves=0;
        SetWindowPos(side,0,-15000,-15000,0,0,0x15);
        await Task.Delay(100);
        Check(moves==0&&On(window,main),"a side window that moves does not move the overlay",moves);
        target.Do("close side");
        Ask(window,new(action:"off"));
        moves=0;
        target.Do("shift");
        await Task.Delay(50);
        Check(moves==0&&!window.events.Working,"after off, no events arrive",moves);
        Ask(window,new(action:"on"));
        target.Do("shift");
        Check(await Arrives(()=>On(window,main))&&window.events.Working,"and on brings them back");
        target.Do("close");
        Check(await Arrives(()=>!window.overlay!.IsVisible,300),"closing Codex hides the overlay without the clock");
        window.timer.Start();
        target.Do("reopen");
        main=target.Open("main");
        await Task.Delay(2600);
        target.Do("home");
        Check(await Arrives(()=>On(window,main)),"a new Codex window is followed the same way",Order(window,main));
        // An older library cannot fit the last picture. The next frame does it, as before.
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionLock);
        await Task.Delay(50);
        int looks=0;
        window.foreground=()=>{looks++;return main;};
        moves=0;surface.Placed=default;
        target.Do("shift");
        target.Do("small");
        await Task.Delay(100);
        Check(looks==0&&moves==0&&surface.Placed==default,"a locked session looks at no windows and moves nothing",$"{looks} looks, {moves} moves, {surface.Placed}");
        window.pauses.DisplayOff=true;
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionUnlock);
        await Task.Delay(50);
        looks=moves=0;
        target.Do("shift");
        await Task.Delay(100);
        Check(looks==0&&moves==0,"nor does a dark display",$"{looks} looks, {moves} moves");
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionLock);
        window.pauses.DisplayOff=false;
        target.Do("large");
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionUnlock);
        Check(await Settles(()=>On(window,main)),"after a locked session the overlay is in place",Order(window,main));

        // The time that events cost belongs into the frame log as well.
        var folder=Path.Combine(root,"tracked");
        window.timer.Stop();
        window.log=new FrameLog(folder);
        await Task.Delay(50);
        window.foreground=()=>{System.Threading.Thread.Sleep(40);return main;};
        target.Do("small");
        await Task.Delay(200);
        window.foreground=()=>main;
        window.log.Save();window.log=null;
        double longest=File.ReadAllLines(Path.Combine(folder,"frames.csv")).Skip(1).Max(l=>double.Parse(l.Split(',')[3],System.Globalization.CultureInfo.InvariantCulture));
        Check(longest>35,"--measure charges the look that an event caused",longest);
        target.Do("large");
        window.timer.Start();

        // Between displays with different scaling, Windows can round the place of the overlay in its own way.
        window.move=(h,after,r,flags)=>{if((flags&2)==0){moves++;r.right--;}return set(h,after,r,flags);};
        target.Do("shift");
        for(int i=0;i<60&&window.timer.Interval.TotalMilliseconds!=100;i++)await Task.Delay(100);
        moves=0;
        await Task.Delay(500);
        Check(moves==0&&!On(window,main)&&window.timer.IsEnabled,"a place that Windows rounds is not set again and again",$"{moves}, {window.timer.Interval} {window.timer.IsEnabled} {Order(window,main)}");
        window.move=set;
        target.Do("shift");
        await Task.Delay(100);
        Check(!HasFocus(),"and Hearth took no focus");
        target.Do("home");
        window.Close();
    }

    [System.Runtime.InteropServices.DllImport("user32")]static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
    /// <summary>
    /// Windows refuses every change that would put the overlay directly behind a window of an app that runs as administrator, such as Task Manager.
    /// A window of this process plays that part here, and the test refuses instead of Windows.
    /// </summary>
    static async Task Administrator(string root,Target target){
        target.Do("large");
        target.Select(true);
        nint main=target.Open("main");
        GetWindowRect(main,out var place);
        var above=new Window{WindowStyle=WindowStyle.None,ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,
            Left=place.right+10,Top=place.top,Width=100,Height=200};
        above.Show();
        nint blocker=new System.Windows.Interop.WindowInteropHelper(above).Handle;
        void Behind()=>SetWindowPos(main,blocker,0,0,0,0,0x13);
        Behind();
        var window=Make(root,"2\n20\n60\n",new FakeSurface());
        window.foreground=()=>0;
        var set=window.move;int refused=0;
        window.move=(h,after,r,flags)=>{if(after==blocker&&(flags&4)==0){refused++;return false;}return set(h,after,r,flags);};
        bool Fits()=>GetWindowRect(new System.Windows.Interop.WindowInteropHelper(window.overlay!).Handle,out var a)&&GetWindowRect(main,out var b)&&a.Equals(b);
        Ask(window,new(action:"on"));
        await Task.Delay(200);
        bool start=window.overlay!.IsVisible&&Fits();
        target.Do("small");
        await Task.Delay(300);
        Check(refused>0&&start&&window.overlay.IsVisible&&Fits(),"behind the window of an administrator, the overlay still follows Codex",$"{refused} refused, {start}, {Order(window,main)}");
        target.Do("large");
        above.Left=place.left+100;
        Behind();
        await Task.Delay(300);
        Check(!window.overlay.IsVisible&&Text(Ask(window,new()),"state")=="covered","but it never lies over such a window",Order(window,main));
        int shown=0;
        window.overlay.IsVisibleChanged+=(_,_)=>shown++;
        await Task.Delay(700);
        Check(shown==0,"and does not flicker there",shown);
        above.Left=place.right+10;
        await Task.Delay(300);
        Check(window.overlay.IsVisible&&Fits()&&Text(Ask(window,new()),"state")=="live","it returns when that window moves away",Order(window,main));
        above.Close();
        Check(await Settles(()=>On(window,main)),"and takes its usual place when it closes",Order(window,main));

        // The window directly above Codex closes after Hearth has looked and before it places the overlay.
        Window Other(){
            var made=new Window{WindowStyle=WindowStyle.None,ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,
                Left=place.left+100,Top=place.top,Width=100,Height=200};
            made.Show();
            return made;
        }
        Window app=Other(),closing=Other();
        nint appId=new System.Windows.Interop.WindowInteropHelper(app).Handle,closingId=new System.Windows.Interop.WindowInteropHelper(closing).Handle;
        nint own=new System.Windows.Interop.WindowInteropHelper(window.overlay).Handle;
        bool closed=false,over=false;
        window.move=(h,after,r,flags)=>{
            if(after==closingId&&!closed){closed=true;closing.Close();}
            bool done=set(h,after,r,flags);
            if(closed)for(nint w=GetWindow(appId,3);w!=0;w=GetWindow(w,3))over|=w==own;
            return done;
        };
        SetWindowPos(appId,0,0,0,0,0,0x13);SetWindowPos(closingId,appId,0,0,0,0,0x13);SetWindowPos(main,closingId,0,0,0,0,0x13);
        await Task.Delay(300);
        Check(closed&&!over&&On(window,main),"when the window above Codex closes at the wrong moment, the overlay does not jump over another app",$"{closed} {over} {Order(window,main)}");
        app.Close();
        window.Close();

        // Windows refuses the place itself.
        bool refuse=false;
        window=Make(root,"2\n20\n60\n",new FakeSurface());
        window.foreground=()=>0;
        var real=window.move;
        window.move=(h,after,r,flags)=>(!refuse||(flags&2)!=0)&&real(h,after,r,flags); // 2: only the order changes
        Ask(window,new(action:"on"));
        await Task.Delay(200);
        start=window.overlay!.IsVisible&&Fits();
        refuse=true;
        target.Do("small");
        await Task.Delay(300);
        Check(start&&!window.overlay.IsVisible,"an overlay that Windows does not move is hidden, so it never stays at an old place",$"{start} {window.overlay.IsVisible}");
        refuse=false;
        await Task.Delay(300);
        Check(window.overlay.IsVisible&&Fits(),"it returns as soon as Windows moves it");
        target.Do("large");
        window.Close();
    }

    /// <summary>
    /// Windows can refuse a change, or accept it and do something else. The overlay would then lie over something else, so it has to go at once.
    /// The clock of Hearth stands still here, so nothing can hide the overlay later by chance.
    /// </summary>
    static async Task Placing(string root,Target target){
        target.Do("large");target.Do("home");
        target.Select(true);
        nint main=target.Open("main");
        var window=Make(root,"2\n20\n0\n",new FakeSurface());
        window.foreground=()=>main;
        Ask(window,new(action:"on"));
        var set=window.move;var read=window.where;
        nint own=new System.Windows.Interop.WindowInteropHelper(window.overlay!).Handle;
        async Task<bool> Until(Func<bool> done,int wait=2000){
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(!done()&&clock.ElapsedMilliseconds<wait)await Task.Delay(5);
            return done();
        }
        bool start=await Until(()=>On(window,main));
        int tried=0;
        foreach(var (name,place,where) in new (string,Func<nint,nint,RectI,int,bool>,Func<nint,RectI?>)[]{
            ("a move that Windows refuses",(h,after,r,flags)=>{tried++;return false;},read),
            ("a move that Windows accepts and does not make",(h,after,r,flags)=>{tried++;return true;},read),
            ("a move to a very different place",(h,after,r,flags)=>{tried++;r.left+=40;return set(h,after,r,flags);},read),
            ("a move to a very different size",(h,after,r,flags)=>{tried++;r.right+=r.right/4;return set(h,after,r,flags);},read),
            ("a move whose result cannot be read",(h,after,r,flags)=>{tried++;return set(h,after,r,flags);},_=>null)}){
            window.timer.Stop();
            tried=0;
            window.move=(h,after,r,flags)=>(flags&2)!=0?set(h,after,r,flags):place(h,after,r,flags); // 2: only the order changes
            window.where=where;
            target.Do("shift");
            await Until(()=>tried>0);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            bool hidden=!window.overlay!.IsVisible;
            string? state=Text(Ask(window,new()),"state");
            window.move=set;window.where=read;
            window.timer.Start();
            bool back=await Until(()=>On(window,main));
            Check(start&&tried>0&&hidden&&state=="covered"&&back,$"{name} hides the overlay at once, and it returns later",$"{start}, {tried} tried, hidden {hidden}, {state}, back {back}");
        }
        window.timer.Stop();
        window.move=(h,after,r,flags)=>{if((flags&2)==0){r.left++;r.right--;}return set(h,after,r,flags);};
        target.Do("shift");
        await Task.Delay(200);
        Check(window.overlay!.IsVisible&&Text(Ask(window,new()),"state")=="frozen","one pixel of rounding is fine");
        window.move=set;
        target.Do("home");
        window.timer.Start();
        await Until(()=>On(window,main));

        // Now the order. The overlay is behind Codex, and Windows does not let it come back.
        void Behind()=>SetWindowPos(own,main,0,0,0,0,0x13);
        bool Pinned()=>(GetWindowLong(own,-20)&8)!=0;
        int asked=0;
        window.move=(h,after,r,flags)=>{if((flags&2)==0)return set(h,after,r,flags);asked++;return false;};
        Behind();
        bool gone=await Until(()=>asked>0&&!window.overlay.IsVisible);
        string? told=Text(Ask(window,new()),"state");
        window.move=set;
        Check(gone&&told=="covered"&&await Until(()=>On(window,main)),"an overlay that cannot go above Codex is hidden, and returns later",$"{asked} tried, hidden {gone}, {told}, {Order(window,main)}");
        // The answer to a request is right even then: it does not wait like the overlay by itself.
        window.move=(h,after,r,flags)=>(flags&2)==0&&set(h,after,r,flags);
        Behind();
        gone=await Until(()=>!window.overlay.IsVisible);
        window.move=set;
        told=Text(Ask(window,new(action:"on")),"state");
        Check(gone&&told=="frozen"&&On(window,main),"a request to show the overlay is tried at once",$"hidden {gone}, {told}, {Order(window,main)}");
        // Windows says yes to the front place and does nothing. Hearth then pins the overlay for a moment, and this time that cannot be undone.
        bool stuck=true,pinned=false,over=false;
        window.move=(h,after,r,flags)=>{
            if((flags&2)==0||!stuck)return set(h,after,r,flags);
            if(after==-1)return pinned=set(h,after,r,flags);
            return after==0;
        };
        await Task.Delay(300);
        window.overlay.IsVisibleChanged+=(_,_)=>over|=window.overlay?.IsVisible==true&&Pinned();
        Behind();
        gone=await Until(()=>pinned&&!window.overlay.IsVisible);
        await Task.Delay(200);
        bool kept=Pinned()&&!window.overlay.IsVisible;
        stuck=false;
        Check(gone&&kept&&!over&&await Until(()=>On(window,main)&&!Pinned()),"an overlay that stays pinned by mistake is hidden until that is undone",$"pinned {pinned}, hidden {gone}, {kept} {over}, {Order(window,main)}");
        // The usual case: Codex is the active window. Windows then puts a window of a background process below it, also when that window appears.
        // The window of this test must not become active, so this repeats what Windows does then.
        int shows=0,repairs=0;
        nint Appears(nint h,int message,nint w,nint l,ref bool done){
            // WM_WINDOWPOSCHANGED with SWP_SHOWWINDOW
            if(message==0x47&&(System.Runtime.InteropServices.Marshal.ReadInt32(l,32)&0x40)!=0){shows++;Behind();}
            return 0;
        }
        var source=System.Windows.Interop.HwndSource.FromHwnd(own);
        source.AddHook(Appears);
        foreach(var (still,normal) in new[]{(false,false),(true,false),(true,true)}){
            // With a normal window above Codex, the overlay does not go to the front but behind that window.
            if(normal)target.Open("tool");
            int round=0;
        Again:
            bool other=false;
            window.move=(h,after,r,flags)=>(flags&2)!=0;
            Behind();
            gone=await Until(()=>!window.overlay.IsVisible);
            await Task.Delay(300);
            // Without one, only windows that stay on top may be above it. Another test that runs now can still bring one there. Then this round says nothing.
            if(!normal){SetWindowPos(main,-1,0,0,0,0,0x13);SetWindowPos(main,-2,0,0,0,0,0x13);}
            shows=repairs=0;
            window.move=(h,after,r,flags)=>{
                other|=!normal&&after>0;
                if(after==-1&&shows>0)repairs++;
                if((flags&2)!=0&&(after==0||still&&window.overlay.IsVisible)){Behind();return true;}
                return set(h,after,r,flags);
            };
            bool back=await Until(()=>On(window,main),1000);
            if(still){
                await Task.Delay(1000);
                if(other&&++round<5)goto Again;
                Check(gone&&shows is >2 and <=9,"one that never stays above "+(normal?"Codex, but below another window,":"the active Codex window")+" is not tried all the time",$"{gone}, shown {shows} times in 2 s");
            }else{
                await Task.Delay(400);
                if(other&&++round<5)goto Again;
                Check(gone&&back&&shows==1&&repairs==1&&On(window,main),"an overlay that Windows puts below the active Codex window comes above it, and stays",$"{gone} {back}, shown {shows} times, {repairs} repairs, {Order(window,main)}");
            }
        }
        source.RemoveHook(Appears);
        window.move=set;
        // While Hearth puts the overlay in its place, the window above Codex can move as well.
        nint side=target.Open("tool");
        bool ready=await Until(()=>On(window,main));
        int hides=0,slips=0;
        window.overlay.IsVisibleChanged+=(_,_)=>hides+=window.overlay?.IsVisible==false?1:0;
        window.move=(h,after,r,flags)=>{
            bool done=set(h,after,r,flags);
            if((flags&2)!=0&&slips++==0)SetWindowPos(side,own,0,0,0,0,0x13);
            return done;
        };
        Behind();
        bool above=await Until(()=>slips>1&&On(window,main));
        Check(ready&&above&&hides==0,"a window that slips in between does not make the overlay blink",$"{ready} {above}, {slips} tries, hidden {hides} times, {Order(window,main)}");
        window.move=set;
        window.Close();
    }

    /// <summary>Reports of Windows that still wait when nobody wants them any more, and reports that Windows does not give.</summary>
    static async Task Events(string root,Target target){
        target.Do("large");target.Do("home");
        target.Select(true);
        nint main=target.Open("main");
        int moved=0,changed=0;
        var own=System.Windows.Threading.Dispatcher.CurrentDispatcher;
        async Task<bool> Ready(WindowEvents events){for(int i=0;i<100&&!events.Working;i++)await Task.Delay(5);return events.Working;}
        var events=new WindowEvents(own,()=>moved++,()=>changed++);
        events.Follow(main);
        bool works=await Ready(events);
        // This thread is busy meanwhile, so the report has to wait.
        target.Do("shift");System.Threading.Thread.Sleep(100);
        events.Dispose();
        await Task.Delay(100);
        Check(works&&moved+changed==0,"a report that still waits when Hearth stops listening is dropped",$"{works} {moved} {changed}");
        events.Follow(main);
        await Ready(events);
        target.Do("shift");System.Threading.Thread.Sleep(100);
        events.Dispose();events.Follow(main);
        works=await Ready(events);
        moved=0;
        target.Do("shift");
        await Task.Delay(100);
        Check(works&&moved>0,"and does not hold back those of the next start",$"{works} {moved}");
        events.Dispose();
        foreach(uint lost in new uint[]{3,0x800B,0x8001}){
            events=new(own,()=>{},()=>{},(first,last,module,handler,process,thread,flags)=>first==lost?0:SetHook(first,last,module,handler,process,thread,flags));
            events.Follow(main);
            await Task.Delay(100);
            Check(!events.Working,$"when Windows does not report event {lost:X}, Hearth looks often by itself");
            events.Dispose();
        }

        var window=Make(root,"2\n20\n0\n",new FakeSurface());
        window.foreground=()=>main;
        Ask(window,new(action:"on"));
        await Ready(window.events);
        var set=window.move;int moves=0;
        window.move=(h,after,r,flags)=>{moves++;return set(h,after,r,flags);};
        await Task.Delay(100);
        target.Do("shift");target.Do("small");System.Threading.Thread.Sleep(100);
        moves=0;
        window.Hold();
        await Task.Delay(300);
        Check(moves==0&&!window.events.Working&&!window.timer.IsEnabled,"after --verify takes over, a report that still waits moves nothing and starts nothing",$"{moves} moves, events {window.events.Working}");
        window.Close();
        target.Do("large");target.Do("home");
    }
    /// <summary>
    /// The other tests use a fake surface. This one opens the given library on the overlay, which is outside of every display.
    /// One from "build-native.cmd warp" needs no graphics device.
    /// </summary>
    public static async Task Library(string root,Target target,string file){
        System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(MainWindow).Assembly,(name,_,_)=>name=="HearthSurface"?System.Runtime.InteropServices.NativeLibrary.Load(Path.GetFullPath(file)):0);
        nint library=System.Runtime.InteropServices.NativeLibrary.Load(Path.GetFullPath(file));
        bool Has(string name)=>System.Runtime.InteropServices.NativeLibrary.TryGetExport(library,name,out _);
        Console.WriteLine($"      LoadSnow {Has("LoadSnow")}, LoadArt {Has("LoadArt")}, SurfacePlacement {Has("SurfacePlacement")}, PlaceSurface {Has("PlaceSurface")}, SurfaceFailure {Has("SurfaceFailure")}");
        PixelTests.WriteArtwork();
        target.Do("large");target.Do("home");
        target.Select(true);
        nint main=target.Open("main");
        var told=new List<string>();
        var window=Make(root,"2\n20\n0\n",null);
        window.native=new(DirectCompositionSurface.Open){Report=told.Add};
        window.foreground=()=>main;
        async Task<bool> Until(Func<bool> done){for(int i=0;i<60&&!done();i++)await Task.Delay(50);return done();}
        string? Backend()=>Text(Ask(window,new()),"backend");
        Ask(window,new(action:"on"));
        Check(await Until(()=>On(window,main)&&Backend()=="native"),"a still Yukimi is on the native surface",string.Join(" | ",told));
        var folder=Path.Combine(root,"library");
        window.log=new FrameLog(folder);
        target.Do("small");
        bool fits=await Until(()=>On(window,main));
        await Task.Delay(200);
        window.log.Save();window.log=null;
        Check(fits&&Backend()=="native"&&File.ReadAllLines(Path.Combine(folder,"frames.csv")).Length>1,"it takes a new size with a new frame, without a clock",string.Join(" | ",told));
        Ask(window,new(scene:"noel",fps:30));
        await Task.Delay(300);
        // One with the layout but without the scene gets finished pictures.
        Check(Backend()==(Has("SurfacePlacement")?"native":"wpf")&&told.Contains("library too old for this scene")!=Has("SurfacePlacement"),"Noel only goes to a library that knows its layout",$"{Backend()}, {string.Join(" | ",told)}");
        Ask(window,new(scene:"yukimi",fps:30));
        Check(await Until(()=>Backend()=="native"),"Yukimi then goes back to it",string.Join(" | ",told));
        Check(told.All(t=>!t.StartsWith("failed"))&&told.Any(t=>t.EndsWith("this library does not tell"))==!Has("LoadArt")&&(Has("SurfaceFailure")||!told.Any(t=>t.Contains("00000000"))),
            "nothing failed, and what the library does not tell does not look like a success",string.Join(" | ",told));
        Console.WriteLine("      "+string.Join(" | ",told));
        window.Close();
        target.Do("large");
        foreach(var picture in new[]{Noel.Source,Autumn.Source})Directory.Delete(Path.GetDirectoryName(picture)!,true);
    }
    [System.Runtime.InteropServices.DllImport("user32",EntryPoint="SetWinEventHook")]static extern nint SetHook(uint first,uint last,nint module,WindowEvents.Handler handler,uint process,uint thread,uint flags);

    /// <summary>With --software, no part of Hearth may go back to the graphics card. The scene here is one that the native surface usually draws.</summary>
    static async Task Software(string root,Target target){
        target.Do("large");target.Do("home");
        target.Select(true);
        Make(root,"2\n20\n60\n",null).Close();
        Host.Software=true;
        try{
            var window=new MainWindow();
            OffScreen(window);
            var reply=Ask(window,new(action:"on"));
            await Task.Delay(300);
            var modes=new[]{window,window.overlay!}.Select(w=>((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(w)).CompositionTarget.RenderMode).ToArray();
            reply=Ask(window,new());
            Check(Text(reply,"backend")=="wpf"&&window.image.Visibility==Visibility.Visible,"with --software, WPF draws Yukimi",reply);
            Check(modes.All(m=>m==System.Windows.Interop.RenderMode.SoftwareOnly),"and both windows draw with the processor only",string.Join(" ",modes));
            window.Close();
        }finally{Host.Software=false;}
    }

    delegate void ReorderHandler(nint hook,uint id,nint window,int part,int child,uint thread,uint time);
    [System.Runtime.InteropServices.DllImport("user32")]static extern nint SetWinEventHook(uint first,uint last,nint module,ReorderHandler handler,int process,uint thread,uint flags);
    [System.Runtime.InteropServices.DllImport("user32")]static extern bool UnhookWinEvent(nint hook);
    [System.Runtime.InteropServices.DllImport("user32")]static extern int GetWindowLong(nint window,int index);
    /// <summary>Two windows of about the same size are both main windows. The one used last gets the overlay.</summary>
    static async Task MainWindows(string root,Target target){
        target.Do("large");
        target.Select(true);
        nint main=target.Open("main"),active=main;
        var window=Make(root,"2\n20\n60\n",new FakeSurface());
        window.foreground=()=>active;
        nint second=target.Open("second main");
        target.Do("maximize");
        Ask(window,new(action:"on"));
        await Task.Delay(700);
        bool large=On(window,main);
        active=second;
        await Task.Delay(300);
        Check(large&&On(window,second),"a maximized main window does not make the other one a side window",$"{large} {Order(window,second)}");
        target.Do("unmaximize");
        await Task.Delay(100);
        bool first=On(window,second);
        active=main;
        await Task.Delay(100);
        bool back=On(window,main);
        active=second;
        await Task.Delay(100);
        Check(first&&back&&On(window,second),"with two main windows, the overlay is on the active one",$"{first} {back}");
        nint other=new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        active=other;
        // Long enough for a wrong move to happen, see Track.
        await Task.Delay(700);
        Check(await Settles(()=>On(window,second)),"another app does not get the overlay");
        target.Do("close side");
        Check(await Settles(()=>On(window,main)),"after the active one closes, the overlay goes to the one that is left");

        active=target.Open("chat");
        target.Do("minimize");
        Check(await Settles(()=>On(window,active)),"a chat window gets the overlay while the main window is minimized");
        target.Do("restore");
        active=main;
        Check(await Settles(()=>On(window,main)),"which returns to the main window");
        // Somebody makes the chat as large as the main window, and then the main window much smaller.
        active=target.Open("chat");
        await Task.Delay(300);
        bool stayed=On(window,main);
        target.Do("large side");
        await Task.Delay(700);
        bool chatHas=On(window,active);
        target.Do("half");
        active=main;
        await Task.Delay(300);
        Check(stayed&&chatHas&&On(window,main),"no window that had the overlay loses it for good, whatever its size",$"{stayed} {chatHas} {Order(window,main)}");
        target.Do("large");

        // A window that stays on top can be the only one.
        nint pinned=target.Open("pinned chat"),layer=new System.Windows.Interop.WindowInteropHelper(window.overlay!).Handle;
        target.Do("minimize");
        active=0;
        await Task.Delay(2600);
        bool onTop=On(window,pinned);
        int changes=0;
        ReorderHandler count=(_,_,_,_,_,_,_)=>changes++;
        nint hook=SetWinEventHook(0x8004,0x8004,0,count,Environment.ProcessId,0,0);
        await Task.Delay(1000);
        UnhookWinEvent(hook);
        GC.KeepAlive(count);
        Check(onTop&&changes==0,"a pinned window alone has the overlay, which stays where it is",$"{onTop}, {changes} changes of order, {Order(window,pinned)}");
        target.Do("restore");
        // In front of all others that are not pinned. Being the front one does not make it active.
        SetWindowPos(main,0,0,0,0,0,0x13);
        active=main;
        Check(await Settles(()=>On(window,main)&&(GetWindowLong(layer,-20)&8)==0),"and nothing stays pinned on the main window",Order(window,main));
        target.Do("close side");
        active=target.Open("hud");
        target.Do("minimize");
        await Task.Delay(2600);
        Check(Text(Ask(window,new()),"state")=="waiting"&&!window.overlay!.IsVisible,"a small helper window alone gets no overlay");
        // As Codex does it when somebody brings its window back.
        var places=new List<string>();
        nint own=new System.Windows.Interop.WindowInteropHelper(window.overlay!).Handle;
        void Shown(object sender,DependencyPropertyChangedEventArgs e){if((bool)e.NewValue&&GetWindowRect(own,out var r))places.Add($"{r.right-r.left}x{r.bottom-r.top}");}
        window.overlay!.IsVisibleChanged+=Shown;
        active=target.Open("stand-in");
        await Task.Delay(500);
        target.Do("restore");
        active=main;
        await Task.Delay(300);
        target.Do("close side");
        await Task.Delay(100);
        window.overlay.IsVisibleChanged-=Shown;
        Check(On(window,main)&&places.SequenceEqual(["1280x720"]),"the main window has it again after its return, and the window that stood in for it never had it",$"{string.Join(" ",places)} {Order(window,main)}");
        target.Do("close");
        await Task.Delay(300);
        Check(Text(Ask(window,new()),"state")=="waiting"&&!window.overlay!.IsVisible,"a closed main window leaves no overlay behind");
        target.Do("reopen");
        await Task.Delay(2600);
        Check(On(window,target.Open("main")),"a new main window is found");
        Check(!HasFocus(),"and Hearth took no focus");
        window.Close();
    }

    static async Task States(string root,Target target){
        var surface=new FakeSurface();
        var window=Make(root,"2\n20\n60\n",surface);
        Ask(window,new(action:"on"));
        async Task<string?> After(string command,int wait){target.Do(command);await Task.Delay(wait);return Text(Ask(window,new()),"state");}
        var state=await After("cover",1000);
        int frames=surface.Frames;
        await Task.Delay(300);
        Check(state=="covered"&&surface.Frames==frames,"a covered window stops drawing",state);
        state=await After("uncover",1000);
        Check(state=="live","an uncovered window draws again",state);
        state=await After("minimize",400);
        frames=surface.Frames;
        await Task.Delay(300);
        Check(state=="waiting"&&surface.Frames==frames&&surface.Closed==0,"a minimized window stops drawing, and the native surface stays open for its return",$"{state}, {surface.Closed} closed");
        state=await After("restore",500);
        Check(state=="live","a restored window draws again",state);

        window.pauses.BatterySaver=true;
        await Task.Delay(100);
        var reply=Ask(window,new());
        frames=surface.Frames;
        await Task.Delay(300);
        Check(Text(reply,"state")=="paused"&&Text(reply,"pause")=="battery-saver"&&surface.Frames==frames,"battery saver holds a still image",reply);
        reply=Ask(window,new(motion:"always"));
        await Task.Delay(200);
        Check(Text(reply,"state")=="live"&&surface.Frames>frames,"the user can keep the scene moving",reply);
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionLock);
        await Task.Delay(100);
        frames=surface.Frames;
        await Task.Delay(300);
        Check(surface.Frames==frames&&!window.timer.IsEnabled,"a locked session stops drawing and polling");
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionUnlock);
        await Task.Delay(300);
        Check(surface.Frames>frames&&window.timer.IsEnabled,"unlock resumes both");
        reply=Ask(window,new(action:"off"));
        Check(Text(reply,"state")=="off"&&!window.timer.IsEnabled&&surface.Closed==1,"off stops polling and closes the native surface",$"{surface.Closed} closed, {reply}");
        Ask(window,new(action:"on"));
        // A lock event can still be queued when the window closes.
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionLock);
        window.pauses.OnSession(Microsoft.Win32.SessionSwitchReason.SessionUnlock);
        window.Close();
        await Task.Delay(100);
        Check(!window.timer.IsEnabled&&Text(Ask(window,new()),"state")=="off","a late power event does not restart a closed Hearth");
    }
}
