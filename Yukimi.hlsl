// Yukimi on the GPU. Torii.Frame in Torii.cs is the reference, and both draw from the list that Torii.Arrange fills.
// build-native.cmd compiles every entry point into a header. The result is the same in every pixel.
static const float2 Screen=float2(1280,720);
static const uint Rows=15;

cbuffer Frame:register(b0){
    uint strength;uint3 none;
    uint4 cells[400];               // x, y, glyph, and 1 if empty pixels of the glyph cover the picture too
};
Texture2D<float4> still:register(t0);
Texture2D<float4> glyphs:register(t1); // below each other
Texture2D<uint> mask:register(t2);

// Edge mask and opacity, with the integer steps of Surface.copy.
float4 Shade(float4 color,int3 pixel){
    uint a=(mask.Load(pixel)*strength)>>8;
    return ((uint4(color*255+.5)*a)>>8)/255.0;
}
float4 StillPixel(float4 at:SV_Position):SV_Target{
    int3 pixel=int3(at.xy,0);
    return Shade(still.Load(pixel),pixel);
}

struct Cell{float4 at:SV_Position;nointerpolation uint id:CELL;};
Cell CellVertex(uint id:SV_VertexID,uint instance:SV_InstanceID){
    Cell c;
    c.id=instance;
    float2 pixel=cells[instance].xy+float2(id&1,id>>1)*float2(8,Rows);
    c.at=float4(pixel.x/Screen.x*2-1,1-pixel.y/Screen.y*2,0,1);
    return c;
}
float4 CellPixel(Cell c):SV_Target{
    uint4 cell=cells[c.id];
    int3 pixel=int3(c.at.xy,0);
    float4 color=glyphs.Load(int3(pixel.x-cell.x,pixel.y-cell.y+cell.z*Rows,0));
    if(cell.w==0&&!any(color))discard;
    return Shade(color,pixel);
}
