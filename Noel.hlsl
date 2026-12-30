// Noel on the GPU. Noel.Paint in Noel.cs is the reference, and both draw from the list that Noel.Arrange fills.
// Light only adds up and stops at 255, all in whole numbers. The blend stage can do that too, so the result is the same in every pixel.
// build-native.cmd compiles every entry point into a header.
static const float2 Screen=float2(1280,720);
static const int Radius[4]={3,10,33,108},First[4]={0,4,15,49};
static const int Ray=12,Top=26,Bottom=693; // round light stays between these two rows

cbuffer Frame:register(b0){
    uint strength;uint3 none;
    uint4 television[11];           // its light by row, one byte each
    uint4 rays[5];                  // the light of a ray by distance from its middle, one byte each
    int4 lights[200];               // x, y, size and color, or for a ray: x, y, 4 or 5 for its direction, and its number
};
Texture2D<float4> still:register(t0);
Texture2D<uint> stamps:register(t1); // one quarter of each size, below each other
Texture2D<uint> mask:register(t2);
Texture2D<float4> scene:register(t3);

// The room with the light of its television, whose screen is not quite straight.
float4 RoomPixel(float4 at:SV_Position):SV_Target{
    int3 pixel=int3(at.xy,0);
    uint3 color=uint3(still.Load(pixel).rgb*255+.5);
    uint x=pixel.x-1091,y=pixel.y-331;
    if(x<145&&y<167&&(y+1)*145>12*x&&y*145<130*145+37*x){
        uint v=television[y>>4][(y>>2)&3]>>((y&3)*8)&255;
        color=min(color+uint3(v/3,v/2,v),255);
    }
    return float4(color/255.0,1);
}

struct Light{float4 at:SV_Position;nointerpolation uint id:LIGHT;};
Light LightVertex(uint id:SV_VertexID,uint instance:SV_InstanceID){
    Light l;
    l.id=instance;
    int4 light=lights[instance];
    int2 reach=light.z==4?int2(Ray,0):light.z==5?int2(0,Ray):Radius[light.z&3];
    float2 pixel=light.xy-reach+int2(id&1,id>>1)*(2*reach+1);
    if(light.z<4)pixel.y=clamp(pixel.y,Top,Bottom);
    l.at=float4(pixel.x/Screen.x*2-1,1-pixel.y/Screen.y*2,0,1);
    return l;
}
// Zero alpha leaves the one of the room as it is.
float4 LightPixel(Light l):SV_Target{
    int4 light=lights[l.id];
    uint2 d=abs(int2(l.at.xy)-light.xy);
    if(light.z<4){
        uint a=stamps.Load(int3(d.x,d.y+First[light.z],0)),color=light.w;
        return float4(((uint3(color>>16,color>>8,color)&255)*a>>8)/255.0,0);
    }
    uint n=d.x+d.y,w=rays[light.w][n>>2]>>((n&3)*8)&255;
    return float4(uint3(w,w,w/2)/255.0,0);
}

// Edge mask and opacity, with the integer steps of Surface.copy.
float4 RoomFinishPixel(float4 at:SV_Position):SV_Target{
    int3 pixel=int3(at.xy,0);
    uint a=((164+mask.Load(pixel)*91/255)*strength)>>8;
    return ((uint4(scene.Load(pixel)*255+.5)*a)>>8)/255.0;
}
