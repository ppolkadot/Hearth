using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static System.Math;

namespace Hearth;

sealed class Yamada
{
    internal static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Hearth","Yamada");
    public static string Source=>Path.Combine(Folder,"portrait.jpg");
    const int W=1280,H=720,N=736;
    readonly int[] source=new int[N*N],back=new int[W*H],pixels=new int[W*H];
    readonly List<(double x,double y,double seed,int depth)> petals=new();
    public readonly WriteableBitmap Image=new(W,H,96,96,PixelFormats.Pbgra32,null);
    static double Smooth(double v){v=Clamp(v,0,1);return v*v*(3-2*v);}
    static int Mix(int a,int b,int k){
        uint u=(uint)a,v=(uint)b,t=(uint)k;
        uint rb=(((u&0xff00ff)*(256-t)+(v&0xff00ff)*t)>>8)&0xff00ff;
        uint g=(((u&0xff00)*(256-t)+(v&0xff00)*t)>>8)&0xff00;
        return (int)(0xff000000|rb|g);
    }
    public Yamada(){
        using var stream=File.OpenRead(Source);
        var f=BitmapFrame.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
        if(f.PixelWidth!=N||f.PixelHeight!=N)throw new InvalidDataException("Expected a 736 pixel square portrait.");
        new FormatConvertedBitmap(f,PixelFormats.Bgra32,null,0).CopyPixels(source,N*4,0);
        // Remove the exterior paper only. Keep the cream skin, scarf and sweater.
        var outside=new bool[N*N];
        var queue=new Queue<int>();
        void Visit(int i){
            if(i<0||i>=source.Length||outside[i])return;
            int c=source[i];
            if(Min(c&255,Min(c>>8&255,c>>16&255))<240)return;
            outside[i]=true;queue.Enqueue(i);
        }
        for(int x=0;x<N;x++)Visit(x);
        for(int y=0;y<N;y++){Visit(y*N);if(y<580)Visit(y*N+N-1);}
        while(queue.TryDequeue(out int i)){
            if(i%N!=0)Visit(i-1);
            if(i%N!=N-1)Visit(i+1);
            Visit(i-N);Visit(i+N);
        }
        for(int i=0;i<source.Length;i++){
            int x=i%N,y=i/N;
            if(outside[i]||(x<54&&y<174))source[i]=0;
            else if(x>0&&x<N-1&&y>0&&y<N-1&&(outside[i-1]||outside[i+1]||outside[i-N]||outside[i+N]))
                source[i]=Mix(source[i],0x1c1018,184);
        }
        var random=new Random(309);
        for(int y=0;y<H;y++)for(int x=0;x<W;x++){
            double r=Pow((x-790)/705.0,2)+Pow((y-295)/630.0,2);
            int c=Mix(0x170f16,0x73323e,(int)(212*Exp(-1.55*r)));
            double d=Sqrt((x-797)*(x-797)+(y-335)*(y-335));
            if(d<268)c=Mix(c,0xffc191,(int)(140-70*y/(double)H));
            if(Abs(d-280)<.85)c=Mix(c,0xf6bd8d,110);
            back[y*W+x]=Mix(c,0xffcda0,random.Next(4));
        }
        for(int j=0;j<47;j++)petals.Add((random.NextDouble(),random.NextDouble(),random.NextDouble()*Tau,j%5));
        Frame(0);
    }
    // A set of pinned controls follows the cut of the fringe, cheek lock, and rear hair.
    static (double x,double y) Motion(double x,double y,double t){
        double inhale=Sin(2*t-.45)+.13*Sin(4*t-.8);
        double shoulder=Smooth((y-462)/215)*Smooth((x-225)/180);
        double fringe=Smooth((y-120)/315)*Smooth((468-y)/52)*Smooth((278-x)/135);
        double lockWeight=Smooth((y-278)/400)*Smooth((716-y)/40)*Exp(-Pow((x-318-(y-485)*.14)/47,2));
        double rear=Smooth((x-396)/210)*Smooth((y-62)/488)*Smooth((638-y)/90);
        double wind=Sin(t-y*.004)+.42*Sin(3*t-y*.007);
        double dx=fringe*(5*wind+1.2*Sin(4*t+x*.034))+lockWeight*6.4*Sin(2*t-y*.009)
            +rear*(7*wind+1.4*Sin(3*t-x*.037))+shoulder*1.8*inhale;
        double dy=-(.95+4.4*shoulder)*inhale+1.3*fringe*Sin(2*t+x*.015)+rear*1.4*wind;
        return (dx,dy);
    }
    void Portrait(double t,double aspect){
        double size=Min(678.0,aspect*714);
        double scale=N/size,step=aspect*H/W*scale;
        double start=W-N/step;
        int top=(int)(H-size);
        int warm=(int)(14+9*Sin(t+.8)+3*Sin(3*t));
        // Interpolate neighboring rig controls. Bilinear sampling preserves fine ink lines.
        const int block=12;
        var grid=new (double x,double y)[64,64];
        for(int v=0;v<64;v++)for(int u=0;u<64;u++)grid[v,u]=Motion(u*block,v*block,t);
        for(int y=top;y<H;y++){
            double sy=(y-top)*scale;
            int row=(int)(sy/block);
            double fy=sy/block-row;
            double light=warm*(1.0-.63*y/H);
            int k=0;
            double ax=0,ay=0,bx=0,by=0;
            for(int x=(int)Ceiling(start);x<W;x++){
                double sx=(x-start)*step;
                int col=(int)(sx/block);
                if(k!=col+1){
                    k=col+1;
                    var a=grid[row,col];var b=grid[row+1,col];var c=grid[row,k];var d=grid[row+1,k];
                    ax=a.x+(b.x-a.x)*fy;ay=a.y+(b.y-a.y)*fy;
                    bx=c.x+(d.x-c.x)*fy;by=c.y+(d.y-c.y)*fy;
                }
                double fx=sx/block-col;
                double u=Clamp(sx-ax-(bx-ax)*fx,0,N-1.001);
                double v=Clamp(sy-ay-(by-ay)*fx,0,N-1.001);
                int ix=(int)u,iy=(int)v,idx=iy*N+ix;
                int a0=source[idx],a1=source[idx+1],b0=source[idx+N],b1=source[idx+N+1];
                if((a0|a1|b0|b1)==0)continue;
                int bg=pixels[y*W+x],xx=(int)((u-ix)*256),yy=(int)((v-iy)*256);
                int color=Mix(Mix(a0==0?bg:a0,a1==0?bg:a1,xx),Mix(b0==0?bg:b0,b1==0?bg:b1,xx),yy);
                pixels[y*W+x]=Mix(color,0xffbf8f,(int)(light*(1.1-sx/840)));
            }
        }
    }
    void Sprinkle(double t,bool front){
        foreach(var (x,y,s,depth) in petals){
            if((depth>=3)!=front)continue;
            double q=(y+t/Tau*(depth==4?2:1))%1;
            double px=(x*W+W*2-390*q+65*Sin(t*2+s)+18*Cos(5*t+s))%W;
            double py=(H+70)*q-35+14*Sin(t*3+s);
            double angle=s+t*(depth%3+1)+.6*Sin(t*4+s),c=Cos(angle),sn=Sin(angle);
            double radius=4+depth*2.4+2*Cos(s),tilt=.18+.82*Abs(Cos(t*3+s));
            int r=(int)Ceiling(radius*1.4);
            for(int j=-r;j<=r;j++)for(int i=-r;i<=r;i++){
                int X=(int)px+i,Y=(int)py+j;
                if(X<0||X>=W||Y<0||Y>=H)continue;
                double dx=X-px,dy=Y-py;
                double u=(dx*c+dy*sn)/radius;
                double v=(-dx*sn+dy*c)/radius/tilt-.16*u*u;
                double edge=1-u*u-2.15*v*v-.40*Max(0,1-Abs(v)*7)*Max(0,u);
                if(edge<=0)continue;
                var color=Mix(0xcf5366,0xffe0d2,(int)(Clamp(.6+.35*u+.22*v,0,1)*256));
                int alpha=(int)((front?215:112)*Min(1,edge*4));
                pixels[Y*W+X]=Mix(pixels[Y*W+X],color,alpha);
            }
        }
    }
    public int[] Frame(double time,bool preview=true,double aspect=16.0/9){
        double t=(time%10)*Tau/10;
        back.CopyTo(pixels,0);
        Sprinkle(t,false);
        Portrait(t,Clamp(aspect,.35,5));
        Sprinkle(t,true);
        if(preview)Image.WritePixels(new(0,0,W,H),pixels,W*4,0);
        return pixels;
    }
    public void Export(){
        var folder=Path.Combine(Folder,"frames");
        Directory.CreateDirectory(folder);
        for(int i=0;i<200;i++){
            Frame(i/20.0);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(Image));
            using var file=File.Create(Path.Combine(folder,$"{i:D3}.png"));
            png.Save(file);
        }
    }
}
