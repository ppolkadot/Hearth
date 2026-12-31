using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hearth;

sealed class Torii
{
    const int W=160,H=48,C=8,R=15;
    const int White=0xEDF4F8, Ice=0xA6D5F5, Pine=0x508395, Deep=0x365674,
        Red=0xFF7554, Shade=0xB24436, Gold=0xFFBC72;
    WriteableBitmap? image;
    public WriteableBitmap Image=>image??=new(W*C,H*R,96,96,PixelFormats.Pbgra32,null);
    internal void DropImage()=>image=null;
    /// <summary>Gives up the finished frame. The next Frame makes a new one. True when there was one.</summary>
    internal bool Rest(){bool had=output.Length>0;output=[];return had;}
    readonly int[] background=new int[W*C*H*R];
    int[] output=[];
    // Every glyph that moves or changes has a number, which is its place in the list.
    readonly Dictionary<(char,int),int> numbers=new();
    readonly List<int[]> glyphs=new();
    readonly (char ch,int color)[] still=new (char,int)[W*H],cells=new (char,int)[W*H];
    readonly Random rng=new(1208);
    readonly List<(double x,double y,double phase,int layer)> flakes=new();
    void Put(int x,int y,char ch,int color){
        if(x>=0&&x<W&&y>=0&&y<H)cells[y*W+x]=(ch,color);
    }
    void Row(int x,int y,string s,int color){
        foreach(char ch in s)Put(x++,y,ch,color);
    }
    void Center(int x,int y,string s,int color)=>Row(x-s.Length/2,y,s,color);
    void Fir(int x,int foot,int h,int color){
        for(int i=0;i<h;i++){
            int y=foot-h+i;
            int w=(int)(i*.46*(.64+(i%4)*.12));
            for(int k=-w;k<=w;k++){
                bool snow=Math.Abs(k)==w&&i%4!=0;
                Put(x+k,y,snow?(k<0?'/':'\\'):"/|*^\\+"[rng.Next(6)],snow?Ice:color);
            }
        }
        Center(x,foot,"||",color);
    }
    public Torii(){
        for(int i=0;i<105;i++)Put(rng.Next(W),rng.Next(28),i%7==0?'+':'.',Deep);
        for(int y=-5;y<=5;y++)
        for(int x=-11;x<=11;x++){
            double d=x*x/109.0+y*y/28.0;
            if(d<1)Put(32+x,9+y,d>.85?'o':"@%#@"[rng.Next(4)],d>.72?Ice:White);
        }
        for(int i=0;i<11;i++)Row(rng.Next(10,58),rng.Next(11,16),new string('_',rng.Next(3,16)),Pine);
        for(int x=0;x<W;x++){
            int y=29+(int)(3*Math.Sin(x*.11)+2*Math.Sin(x*.26))+rng.Next(2);
            for(int j=y;j<38;j++)Put(x,j,".:;^/\\ "[rng.Next(7)],Deep);
        }
        for(int i=0;i<17;i++){
            int w=6+(int)(i*1.65+i*i*.075);
            for(int j=-w;j<=w;j++){
                bool snow=i<4+Math.Sin(j*1.3)*1.6+rng.Next(3);
                char c=snow?"#%*/\\"[rng.Next(5)]:"  .:;/\\"[rng.Next(7)];
                Put(46+j,17+i,Math.Abs(j)==w?(j<0?'/':'\\'):c,snow?White:j<0?Pine:Deep);
            }
        }
        for(int i=0;i<47;i++)Fir(rng.Next(W),rng.Next(33,39),rng.Next(3,10),Deep);
        for(int y=37;y<H;y++)
        for(int x=0;x<W;x++){
            if(rng.Next(9)<3)Put(x,y,"__.-~"[rng.Next(5)],y<40?Pine:Deep);
        }
        foreach(var (x,h) in new[]{(19,15),(9,26),(0,32),(27,10),(151,24),(159,31),(145,14)})
            Fir(x,42+rng.Next(4),h,Pine);
        const int mid=117;
        for(int i=0;i<7;i++)Center(mid,41+i,new string(i%2==0?'_':'=',26+6*i),i%2==0?Ice:Deep);
        for(int side=-1;side<=1;side+=2){
            for(int i=0;i<30;i++){
                int x=mid+side*(17+i/12);
                Center(x,12+i,"|###|",Red);
                Put(x+2,12+i,'|',Shade);
                Put(x-1,12+i,'!',0xFFAE76);
            }
            for(int j=0;j<3;j++)Center(mid+19*side,39+j,j==0?"[=====]":"[#####]",j==0?Gold:Pine);
        }
        for(int x=-31;x<=31;x++){
            int a=Math.Abs(x);
            int y=10-(a>28?2:a>23?1:0);
            Put(mid+x,y-1,a>28?'*':'_',White);
            Put(mid+x,y,'#',Ice);
            Put(mid+x,y+1,'@',Red);
            if(a<29)Put(mid+x,y+2,'=',Shade);
            if(a<25)Put(mid+x,y+3,'#',Red);
            if(a<26){
                Put(mid+x,18,'_',White);
                Put(mid+x,19,'#',Red);
                Put(mid+x,20,'=',Shade);
            }
        }
        for(int y=14;y<19;y++)Center(mid,y,y==14||y==18?"+---+":"| : |",Gold);
        for(int j=-15;j<=15;j++)Put(mid+j,24-j*j/70,'~',Gold);
        foreach(int j in new[]{-12,-6,0,6,12}){
            Put(mid+j,25-j*j/70,'/',White);
            Put(mid+j-1,26-j*j/70,'>',White);
        }
        foreach(int x in new[]{91,143}){
            for(int y=21;y<25;y++)Put(x,y,'|',Gold);
            Center(x,25,".===.",White);
            Center(x,30,"'==='",Shade);
            Center(x,31,"v",Gold);
        }
        cells.CopyTo(still,0);
        for(int n=0;n<cells.Length;n++){
            var (ch,color)=cells[n];
            if(ch>' ')Stamp(background,n%W*C,n/W*R,glyphs[Glyph(ch,color)]);
        }
        // Number the glyphs of the snow and of all three lantern colors now, because the GPU gets them only once.
        for(int layer=0;layer<3;layer++)snow[layer]=Glyph(".+*"[layer],layer==0?0x729AB8:layer==1?Ice:White);
        foreach(int light in new[]{Gold,Bright,Dim}){
            foreach(int x in lanterns)Lantern(x,light);
            PlaceLanterns();
        }
        for(int i=0;i<335;i++)flakes.Add((rng.NextDouble()*W,rng.NextDouble()*H,rng.NextDouble()*Math.Tau,i%9==0?2:i%3==0?1:0));
    }
    int Glyph(char ch,int color){
        if(numbers.TryGetValue((ch,color),out int number))return number;
        var visual=new DrawingVisual();
        TextOptions.SetTextRenderingMode(visual,TextRenderingMode.Grayscale);
        using(var dc=visual.RenderOpen()){
            var brush=new SolidColorBrush(Color.FromRgb((byte)(color>>16),(byte)(color>>8),(byte)color));
            var text=new FormattedText(ch.ToString(),CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Consolas"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal),14,brush,1);
            dc.DrawText(text,new Point(0,-1));
        }
        var bmp=new RenderTargetBitmap(C,R,96,96,PixelFormats.Pbgra32);
        bmp.Render(visual);
        var data=new int[C*R];bmp.CopyPixels(data,C*4,0);
        glyphs.Add(data);
        return numbers[(ch,color)]=glyphs.Count-1;
    }
    static void Stamp(int[] picture,int x,int y,int[] glyph){
        int width=Math.Min(C,W*C-x);
        for(int row=0;row<R && row+y<H*R;row++)
            Array.Copy(glyph,row*C,picture,(row+y)*W*C+x,width);
    }
    const int Bright=0xFFF2BB,Dim=0xFF923E;
    static readonly int[] lanterns=[91,143];
    readonly int[] snow=new int[3];
    void Lantern(int x,int light){
        for(int y=26;y<=29;y++){
            Center(x,y,y==26||y==29?"(###)":"(#####)",Red);
            Center(x,y,y==26||y==29?"*":"@|@",light);
        }
    }
    void PlaceLanterns(){
        foreach(int x in lanterns)
        for(int y=26;y<=29;y++)
        for(int dx=-3;dx<=3;dx++){
            var (ch,color)=cells[y*W+x+dx];
            if(ch>' ')Place((x+dx)*C,y*R,Glyph(ch,color),1);
        }
    }

    /// <summary>What changes from frame to frame, in drawing order: x, y, glyph, and 1 if empty pixels of the glyph cover the picture too.</summary>
    internal readonly int[] Placed=new int[4*MostPlaced];
    /// <summary>56 lantern cells and 335 flakes at most. Yukimi.hlsl and Surface.cpp have the same number.</summary>
    internal const int MostPlaced=400;
    int count;
    void Place(int x,int y,int glyph,int covers){
        int at=count++*4;
        (Placed[at],Placed[at+1],Placed[at+2],Placed[at+3])=(x,y,glyph,covers);
    }
    /// <summary>Fills Placed for this moment. The CPU and the GPU draw from the same list.</summary>
    internal int Arrange(double time){
        count=0;
        still.CopyTo(cells,0);
        double t=time*Math.Tau/8;
        foreach(int x in lanterns){
            double flicker=Math.Sin(t*7+x)+Math.Sin(t*13+x);
            Lantern(x,flicker>.45?Bright:flicker<-.6?Dim:Gold);
        }
        PlaceLanterns();
        foreach(var (sx,sy,phase,layer) in flakes){
            int x=(int)(((sx+W+Math.Sin(t+phase)*(2+layer)+2*Math.Sin(t*2+phase*.3))%W)*C);
            int y=(int)(((sy+time*(layer+1)*H/8)%H)*R);
            if(layer==0&&cells[y/R*W+x/C].ch>' ')continue;
            Place(x,y,snow[layer],0);
        }
        return count;
    }
    internal int[] Still=>background;
    /// <summary>All glyphs below each other, 8 pixels wide.</summary>
    internal int[] Glyphs()=>glyphs.SelectMany(g=>g).ToArray();
    internal int GlyphCount=>glyphs.Count;

    public int[] Frame(double time,bool preview=true){
        if(output.Length==0)output=new int[W*C*H*R];
        background.CopyTo(output,0);
        int end=Arrange(time)*4;
        for(int at=0;at<end;at+=4){
            int x=Placed[at],y=Placed[at+1];
            var glyph=glyphs[Placed[at+2]];
            if(Placed[at+3]!=0){Stamp(output,x,y,glyph);continue;}
            for(int j=0;j<R && y+j<H*R;j++)
            for(int i=0;i<C && x+i<W*C;i++){
                int px=glyph[j*C+i];
                if(px!=0)output[(y+j)*W*C+x+i]=px;
            }
        }
        if(preview)Image.WritePixels(new(0,0,W*C,H*R),output,W*C*4,0);
        return output;
    }
    public void Export(){
        Directory.CreateDirectory("frames");
        for(int i=0;i<80;i++){
            Frame(i/10.0);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(Image));
            using var stream=File.Create($"frames/{i:D2}.png");
            png.Save(stream);
        }
    }
}
