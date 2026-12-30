// Yamada on the GPU. Yamada.Frame in Yamada.cs is the reference: same steps, same integer color math.
// build-native.cmd compiles every entry point into a header, so Hearth needs no shader compiler at run time.
static const float2 Screen=float2(1280,720);
static const float Portrait=736,Block=12;

cbuffer Frame:register(b0){
    float4 cosines,sines;           // of t, 2t, 3t and 4t
    float scale,stride,start,top;   // Yamada.Layout
    float warm,behind,strength,unused;
    float4 petals[94];              // two rows each: whole pixel and rest, then cosine, sine, radius, tilt
};
cbuffer Layer:register(b1){uint first,density;uint2 none;};
Texture2DArray<float2> waves:register(t0);
Texture2D<float2> grid:register(t1);
Texture2D<uint> portrait:register(t2);
Texture2D<uint> mask:register(t3);
Texture2D<float4> scene:register(t4);

uint3 Rgb(uint c){return uint3(c>>16,c>>8,c)&255;}
uint3 Mix(uint3 a,uint3 b,uint k){return (a*(256-k)+b*k)>>8;}
float4 Place(float2 pixel){return float4(pixel.x/Screen.x*2-1,1-pixel.y/Screen.y*2,0,1);}
float2 Corner(uint id){return float2(id&1,id>>1);}

float4 FullVertex(uint id:SV_VertexID):SV_Position{return Place(Corner(id)*Screen);}

// How far each control node moves the portrait at this moment.
float2 GridPixel(float4 at:SV_Position):SV_Target{
    int2 node=int2(at.xy);
    float2 sum=waves.Load(int4(node,0,0));
    for(int k=0;k<4;k++)
        sum+=cosines[k]*waves.Load(int4(node,2*k+1,0))+sines[k]*waves.Load(int4(node,2*k+2,0));
    return sum;
}

float4 PortraitVertex(uint id:SV_VertexID):SV_Position{
    float2 from=float2(ceil(start),top);
    return Place(from+Corner(id)*(Screen-from));
}
float4 PortraitPixel(float4 at:SV_Position):SV_Target{
    float2 pixel=floor(at.xy);
    float2 s=(pixel-float2(start,top))*float2(stride,scale);
    float2 cell=s/Block;
    int3 node=int3(cell,0);
    float2 f=cell-node.xy;
    float2 shift=lerp(lerp(grid.Load(node),grid.Load(node+int3(1,0,0)),f.x),
        lerp(grid.Load(node+int3(0,1,0)),grid.Load(node+int3(1,1,0)),f.x),f.y);
    float2 uv=clamp(s-shift,0,Portrait-1.001);
    int3 i=int3(uv,0);
    uint2 w=uint2((uv-i.xy)*256);
    uint a0=portrait.Load(i),a1=portrait.Load(i+int3(1,0,0)),b0=portrait.Load(i+int3(0,1,0)),b1=portrait.Load(i+int3(1,1,0));
    if((a0|a1|b0|b1)==0)discard;
    static const uint3 Light=uint3(0xff,0xbf,0x8f);
    uint tint=uint(warm*(1-.63*pixel.y/Screen.y)*(1.1-s.x/840));
    if(a0!=0&&a1!=0&&b0!=0&&b1!=0)
        return float4(Mix(Mix(Mix(Rgb(a0),Rgb(a1),w.x),Mix(Rgb(b0),Rgb(b1),w.x),w.y),Light,tint)/255.0,1);
    // Next to paper that was cut out, the picture behind shows through. The blend stage knows it, this shader does not.
    float4 share=float4((256-w.x)*(256-w.y),w.x*(256-w.y),(256-w.x)*w.y,w.x*w.y)/65536.0;
    float4 solid=share*(uint4(a0,a1,b0,b1)!=0);
    float3 color=solid.x*Rgb(a0)+solid.y*Rgb(a1)+solid.z*Rgb(b0)+solid.w*Rgb(b1);
    float keep=(256-tint)/256.0;
    // The integer steps of the reference round down three times, on average by this much.
    color=color*keep+Light*(tint/256.0)-(keep+.5);
    return float4(max(color,0)/255,1-(1-dot(solid,1))*keep);
}

struct Petal{float4 at:SV_Position;nointerpolation uint id:PETAL;};
Petal PetalVertex(uint id:SV_VertexID,uint instance:SV_InstanceID){
    Petal p;
    p.id=(first+instance)*2;
    float r=ceil(petals[p.id+1].z*1.4);
    p.at=Place(petals[p.id].xy-r+Corner(id)*(2*r+1));
    return p;
}
float4 PetalPixel(Petal p):SV_Target{
    float4 place=petals[p.id],form=petals[p.id+1];
    float2 d=floor(p.at.xy)-place.xy-place.zw;
    float u=dot(d,form.xy)/form.z;
    float v=(d.y*form.x-d.x*form.y)/form.z/form.w-.16*u*u;
    float edge=1-u*u-2.15*v*v-.40*max(0,1-abs(v)*7)*max(0,u);
    if(edge<=0)discard;
    uint3 color=Mix(uint3(0xcf,0x53,0x66),uint3(0xff,0xe0,0xd2),uint(saturate(.6+.35*u+.22*v)*256));
    uint alpha=uint(density*min(1,edge*4));
    // The reference rounds down, the blend stage rounds to the nearest value.
    return float4(max(color*(alpha/256.0)-.498,0)/255,alpha/256.0);
}

// Edge mask and opacity, which leaves premultiplied color. The same integer steps as Surface.copy.
float4 FinishPixel(float4 at:SV_Position):SV_Target{
    int3 pixel=int3(at.xy,0);
    uint a=(mask.Load(pixel)*uint(strength))>>8;
    return ((uint4(scene.Load(pixel)*255+.5)*a)>>8)/255.0;
}
