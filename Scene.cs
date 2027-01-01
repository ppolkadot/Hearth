using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hearth;

public sealed class Scene
{
    const int W=400,H=240;
    readonly int[] pixels=new int[W*H];
    readonly int[] still=new int[W*H];
    readonly Random rng=new(417);
    readonly List<(int x,int y)> bulbs=new();
    readonly bool outside;
    public readonly WriteableBitmap Image=new(W,H,96,96,PixelFormats.Bgr32,null);
    /// <summary>
    /// The same picture for the overlay, with the opacity and the clear middle in its alpha, see Cover. An opacity and a mask of WPF would look the same.
    /// But WPF then draws two more pictures of the size of the window for each frame. Without a graphics card, that takes longer than a frame has at 60 FPS.
    /// </summary>
    public readonly WriteableBitmap Layer=new(W,H,96,96,PixelFormats.Pbgra32,null);
    readonly byte[] alpha=new byte[W*H];
    readonly int[] faded=new int[W*H];
    // The opacity in alpha, and the one that Layer has for the newest picture.
    int strength=-1,covered=-1;
    public Scene(bool night)
    {
        outside=night;
        if(night) Landscape(); else Cabin();
        pixels.CopyTo(still,0);
        Frame(0);
    }
    void Box(int x,int y,int w,int h,int c)
    {
        int l=Math.Max(0,x),r=Math.Min(W,x+w);
        if(l>=r)return;
        for(int j=Math.Max(0,y);j<Math.Min(H,y+h);j++)Array.Fill(pixels,c,j*W+l,r-l);
    }
    void Disc(int x,int y,int r,int c)
    {
        for(int j=-r;j<=r;j++){
            int a=(int)Math.Sqrt(r*r-j*j);
            Box(x-a,y+j,2*a+1,1,c);
        }
    }
    static int Mix(int a,int b,double t)
    {
        int channel(int s)=>(int)(((a>>s)&255)*(1-t)+((b>>s)&255)*t);
        return channel(16)<<16|channel(8)<<8|channel(0);
    }
    readonly Dictionary<int,double[]> falloffs=new();
    /// <summary>Light strength around a source. The same few radii repeat every frame.</summary>
    double[] Falloff(int r)
    {
        if(falloffs.TryGetValue(r,out var weights))return weights;
        weights=new double[4*r*r];
        for(int j=-r;j<r;j++)
        for(int i=-r;i<r;i++){
            double t=1-Math.Sqrt(i*i+j*j)/r;
            if(t>0)weights[(j+r)*2*r+i+r]=t*t;
        }
        return falloffs[r]=weights;
    }
    void Light(int x,int y,int r,int color,double power)
    {
        var weights=Falloff(r);
        for(int j=Math.Max(0,y-r);j<Math.Min(y+r,H);j++)
        for(int i=Math.Max(0,x-r);i<Math.Min(x+r,W);i++){
            double weight=weights[(j-y+r)*2*r+i-x+r];
            if(weight>0)pixels[j*W+i]=Mix(pixels[j*W+i],color,weight*power);
        }
    }
    void Sky(int x,int y,int w,int h)
    {
        for(int j=0;j<h;j++)Box(x,y+j,w,1,Mix(0x091331,0x696fa4,(double)j/h));
        for(int i=0;i<w/2;i++)Box(x+rng.Next(w),y+rng.Next(h),1,1,0xc6dafa);
        int mx=x+w*2/3,my=y+h/4;
        Light(mx,my,42,0xbcdaff,.5);
        Disc(mx,my,11,0xfff1ce);
        Disc(mx-4,my-3,10,0x394b79);
    }
    void Pine(int x,int y,int size,int c)
    {
        for(int i=0;i<size;i++){
            int w=(int)(i*.26*(.72+.28*(i%14)/13))+rng.Next(2);
            Box(x-w,y-size+i,2*w+1,1,c);
        }
    }
    void Landscape()
    {
        Sky(0,0,400,206);
        for(int k=0;k<3;k++)
        for(int i=0;i<W;i++){
            int top=(int)(108+31*k+22*Math.Sin(i*.036+k*5)+11*Math.Sin(i*.077)+rng.Next(4));
            Box(i,top,1,240,new[]{0x414977,0x262f57,0x151e3e}[k]);
            if(k==2 && i%4==0)Pine(i,top+9,rng.Next(15,54),0x151e3e);
        }
        for(int i=0;i<W;i++)Box(i,195+(int)(Math.Sin(i*.024)*8),1,68,0x8095bb);
        for(int i=0;i<16;i++)Pine(rng.Next(2)==0?rng.Next(80):rng.Next(315,400),rng.Next(201,241),rng.Next(65,186),0x0a132b);
        Box(88,171,57,33,0x301f38);
        for(int i=0;i<26;i++)Box(116-i*3/2,147+i,i*3+1,1,i<21?0xd0dcec:0x1b192e);
        for(int i=0;i<3;i++){Box(95+17*i,179,9,14,0xffb75f);Box(99+17*i,179,1,14,0x622e37);Light(99+17*i,186,24,0xff8f44,.46);}
    }
    void Cabin()
    {
        Box(0,0,W,H,0x281825);
        for(int j=0;j<195;j+=12){
            Box(0,j,W,10,0x43232a);
            Box(0,j,W,1,0x603238);
            for(int k=0;k<45;k++)Box(rng.Next(W),j+rng.Next(1,10),rng.Next(2,18),1,0x38202a);
        }
        for(int j=195;j<H;j+=9){Box(0,j,W,8,0x562d2b);Box(rng.Next(W),j,2,8,0x211522);}
        Box(160,24,120,132,0x160f20);Box(163,27,114,125,0x945243);
        Sky(168,32,104,114);
        for(int i=0;i<15;i++)Pine(rng.Next(181,259),146,rng.Next(20,69),0x172343);
        Box(168,140,104,6,0xb7cbe6);
        Box(154,152,132,6,0xa15b43);
        // Masonry, hearth and mantel
        Box(0,0,137,199,0x251522);
        for(int y=0;y<198;y+=9)
        for(int x=-((y/9)%2)*10;x<135;x+=21){
            Box(x,y,Math.Min(20,135-x),8,Mix(0x562532,0x934536,rng.NextDouble()));
            Box(x,y,Math.Min(20,135-x),1,0x9f4e3d);
        }
        Box(16,119,105,79,0xc06b43);Box(20,122,97,76,0x381622);
        Box(25,126,87,72,0x170f1b);Box(0,196,145,10,0x341824);Box(0,196,145,3,0xc47a50);
        Box(0,87,147,13,0x301521);Box(0,88,147,5,0xb25936);Box(0,87,147,2,0xf6a658);
        for(int k=0;k<3;k++){
            int x=16+44*k;
            Box(x,101,11,20,0xae2231);Box(x-6,115,17,8,0xdf3937);Box(x-2,99,15,6,0xffddb0);
        }
        for(int i=0;i<110;i++){
            double a=i*.32;
            Disc(68+(int)(Math.Cos(a)*23),43+(int)(Math.Sin(a)*23),rng.Next(4,9),i%2==0?0x133331:0x265743);
            if(i%7==0)Disc(68+(int)(Math.Cos(a)*23),43+(int)(Math.Sin(a)*23),2,0xe24b33);
        }
        Box(57,59,22,8,0xb52c30);Box(66,60,5,6,0xff8151);
        for(int i=0;i<400;i+=3){
            int y=6+(int)(12*Math.Abs(Math.Sin(i*Math.PI/100)));
            Disc(i,y,3,0x163632);
            if(i%12==0)bulbs.Add((i,y+3));
        }
        // Fir branches, ornaments, star and parcels
        Box(338,170,14,38,0x4a2522);
        for(int k=4;k>=0;k--){
            int w=24+k*10;
            for(int j=0;j<52;j++){
                int a=j*w/52;
                for(int i=-a;i<=a;i++)
                    Box(345+i,39+k*24+j-Math.Abs(i)/6+rng.Next(3),1,3,j>45?0x112c2b:j>37?0x1c4637:0x24604a);
            }
            for(int i=-w+7;i<w-6;i+=10){
                int y=75+k*24-Math.Abs(i)/5;
                bulbs.Add((345+i,y));
                if(i%3==0){Disc(345+i,y+8,4,0xb62332);Disc(344+i,y+7,1,0xffab71);}
            }
        }
        for(int i=-10;i<=10;i++){int w=12/(Math.Abs(i)+1);Box(345-w,39+i,w*2,1,0xffdc75);}
        Light(345,39,26,0xffbe44,.55);
        for(int i=0;i<4;i++){
            int x=282+27*i,y=186+rng.Next(14);
            Box(x,y,26,23,i%2==0?0xb82933:0x166661);Box(x+10,y,5,23,0xf7ac53);Box(x,y+4,26,3,0xffcb73);
        }
        // Sleeping ginger cat
        for(int i=-14;i<=14;i++){int w=(int)(88*Math.Sqrt(1-i*i/196.0));Box(195-w,216+i,2*w,1,Math.Abs(i)>11?0xd28a51:0x912d36);}
        Disc(197,205,15,0xbf552c);Disc(181,207,12,0xef8843);
        Box(171,194,6,7,0xe77b35);Box(186,194,5,7,0xe77b35);
        Box(174,207,4,1,0x321921);Box(184,207,4,1,0x321921);Box(180,210,2,1,0x58202a);
        Box(190,214,25,5,0xfa9e4c);
    }
    public void Frame(double time)
    {
        still.CopyTo(pixels,0);
        for(int i=0;i<(outside?320:72);i++){
            int x=(int)(i*73+(i*i%67)*19+time*3+4*Math.Sin(time+i)+10)%(outside?400:103);
            int y=(int)(i*47+(i*i%41)*11+time*(5+i%14))%(outside?239:113);
            int s=i%5==0?2:1;
            Box(x+(outside?0:168),y+(outside?0:32),s,s,0xe0edff);
        }
        if(!outside){
            Box(218,30,5,117,0x41202a);Box(167,85,106,5,0x41202a);
            Light(68,174,124,0xff6715,.53+.05*Math.Sin(time*9));
            for(int i=0;i<17;i++){
                int x=34+i*4;
                int h=(int)((38+12*Math.Sin(time*6+i*.8)+7*Math.Sin(time*12-i))*(1-Math.Abs(i-8)*.075));
                for(int j=0;j<h;j++)Box(x+(int)(Math.Sin(time*5+j*.18+i)*j*.13),187-j,1+(h-j)*7/h,1,j<h*.42?0xffe585:j<h*.75?0xff9024:0xf44813);
            }
            for(int i=0;i<12;i++)Box(38+i*5,180-(int)((time*22+i*33)%51),1,2,0xffc95c);
            Box(32,186,72,7,0x551f20);Box(37,186,63,2,0xf57829);
            foreach(var (x,y) in bulbs){
                int c=x%4==1?0xff6640:0xffca65;
                Light(x,y,11,c,.55+.35*Math.Sin(x+time*3));Disc(x,y,1,c);
            }
        }
        Image.WritePixels(new(0,0,W,H),pixels,W*4,0);
        covered=-1;
    }
    /// <summary>Brings Layer to the newest picture and to an opacity in percent. Does nothing when it has both.</summary>
    public void Cover(int opacity){
        if(opacity==covered)return;
        if(opacity!=strength)
            for(int y=0;y<H;y++)for(int x=0;x<W;x++){
                // 12 of 255 are left at a good half of the way from the middle to the edge, and everything from there on.
                double far=Math.Sqrt(Math.Pow(((x+.5)/W-.5)/.58,2)+Math.Pow(((y+.5)/H-.5)/.59,2));
                double left=far<.53?far/.53*12:Math.Min(255,12+(far-.53)/.47*243);
                alpha[y*W+x]=(byte)(left*opacity/100+.5);
            }
        strength=covered=opacity;
        for(int i=0;i<faded.Length;i++){
            // Red and blue at once, then green: each times alpha, divided by 255 and rounded.
            uint p=(uint)pixels[i],a=alpha[i],rb=(p&0xff00ff)*a+0x800080,g=(p>>8&0xff)*a+0x80;
            rb=(rb+(rb>>8&0xff00ff))>>8&0xff00ff;
            g=(g+(g>>8))>>8;
            faded[i]=(int)(a<<24|rb|g<<8);
        }
        Layer.WritePixels(new(0,0,W,H),faded,W*4,0);
    }
}
