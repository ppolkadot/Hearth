// Autumn on the GPU. Autumn.Paint in Autumn.cs is the reference, and both draw from the list that Autumn.Arrange fills.
// The sun, the choice of a pixel in a leaf and its alpha follow the reference. Only the blend stage can round differently.
// build-native.cmd compiles every entry point into a header.
static const float2 Screen=float2(1280,720);
static const int Size=72;

cbuffer Frame:register(b0){
    uint strength,birds;uint2 none;
    int2 suns;float2 light;         // x of both suns, then how bright they are
    int4 wings[96];                 // x, y, and the alpha of this pixel and of the one below
    int4 leaves[256];               // four rows for each leaf, see Autumn.Arrange
};
Texture2D<float4> still:register(t0);
Texture2D<uint> sprites:register(t1); // four leaves below each other: alpha and plain color
Texture2D<float4> scene:register(t3);

uint3 Sun(uint3 color,float2 d,uint3 tint,float most){
    float k=max(1-dot(d,d),0);
    uint a=uint(most*k*k);
    return (color*(256-a)+tint*a)>>8;
}
float4 CourtyardPixel(float4 at:SV_Position):SV_Target{
    int3 pixel=int3(at.xy,0);
    uint3 color=uint3(still.Load(pixel).rgb*255+.5);
    color=Sun(color,(pixel.xy-int2(suns.x,120))/float2(580,540),uint3(0xff,0xc4,0x6b),light.x);
    color=Sun(color,(pixel.xy-int2(suns.y,515))/float2(290,88),uint3(0xff,0xe9,0xa3),light.y);
    return float4(color/255.0,1);
}

struct Part{float4 at:SV_Position;nointerpolation uint id:PART;};
// The birds come first, then the leaves.
Part PartVertex(uint id:SV_VertexID,uint instance:SV_InstanceID){
    Part p;
    p.id=instance;
    int2 corner=int2(id&1,id>>1),from,size;
    if(instance<birds){from=wings[instance].xy;size=int2(1,2);}
    else{
        int4 leaf=leaves[(instance-birds)*4];
        int radius=leaf.z&31;
        from=leaf.xy-radius;size=2*radius+1;
    }
    float2 pixel=from+corner*size;
    p.at=float4(pixel.x/Screen.x*2-1,1-pixel.y/Screen.y*2,0,1);
    return p;
}
float4 Tint(uint3 color,uint alpha){
    // The reference rounds down, the blend stage rounds to the nearest value.
    return float4(max(color*(alpha/256.0)-.498,0)/255,alpha/256.0);
}
float4 PartPixel(Part p):SV_Target{
    int2 pixel=int2(p.at.xy);
    if(p.id<birds){
        int4 wing=wings[p.id];
        return Tint(uint3(0x30,0x36,0x33),pixel.y==wing.y?wing.z:wing.w);
    }
    uint first=(p.id-birds)*4;
    int4 leaf=leaves[first],high=leaves[first+1],low=leaves[first+2],start=leaves[first+3];
    int2 d=pixel-leaf.xy;
    // 44 bits behind the point in two parts, because one pixel further in the leaf can be another color.
    int2 rest=d.x*low.xy+d.y*low.zw+start.zw;
    int2 at=(d.x*high.xy+d.y*high.zw+start.xy+(rest>>24))>>20;
    // C# cuts off the digits behind the point, so everything above -1 is pixel 0. The shift rounds down.
    if(any(at<-1)||any(at>=Size))discard;
    at=max(at,0);
    uint form=leaf.z,color=sprites.Load(int3(at.x,at.y+(form>>5&3)*Size,0)),alpha=color>>24;
    if(alpha==0)discard;
    alpha=(alpha*uint(leaf.w)+(alpha*(form>>7)>>24))>>24;
    return Tint(uint3(color>>16,color>>8,color)&255,alpha);
}

// Only the opacity: this scene has no soft edges.
float4 CourtyardFinishPixel(float4 at:SV_Position):SV_Target{
    return ((uint4(scene.Load(int3(at.xy,0))*255+.5)*strength)>>8)/255.0;
}
