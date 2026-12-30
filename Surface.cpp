#include <windows.h>
#include <d3d11.h>
#include <dcomp.h>
#include <dxgi1_3.h>
#include <wrl/client.h>
#include <cmath>
#include <cstring>
#include <memory>
#include <new>
#include <algorithm>
// Compiled from the .hlsl files by build-native.cmd.
#include "FullVertex.h"
#include "GridPixel.h"
#include "PortraitVertex.h"
#include "PortraitPixel.h"
#include "PetalVertex.h"
#include "PetalPixel.h"
#include "FinishPixel.h"
#include "StillPixel.h"
#include "CellVertex.h"
#include "CellPixel.h"
#include "RoomPixel.h"
#include "LightVertex.h"
#include "LightPixel.h"
#include "RoomFinishPixel.h"
#include "CourtyardPixel.h"
#include "PartVertex.h"
#include "PartPixel.h"
#include "CourtyardFinishPixel.h"
using Microsoft::WRL::ComPtr;
constexpr int width=1280,height=720;
#ifndef HEARTH_DRIVER
#define HEARTH_DRIVER D3D_DRIVER_TYPE_HARDWARE
#endif
// Only the library from "build-native.cmd warp" sets this.
#ifndef HEARTH_ALLOW_SOFTWARE
#define HEARTH_ALLOW_SOFTWARE false
#endif
// What failed last and why, for "--measure". It stays until SurfaceFailure hands it out, so that work that succeeds later does not hide it.
// All calls come from one thread.
struct Failure {
    const char* step;
    // S_OK when it was not an error of Windows.
    HRESULT code;
    // The state of the graphics device, if there was one.
    HRESULT device;
    int known;
};
static Failure failure;
static bool failed(HRESULT code,const char* step){
    if(SUCCEEDED(code))return false;
    failure.step=step;failure.code=code;
    return true;
}
static bool refused(const char* why){failure.step=why;failure.code=S_OK;return false;}
#define CHECK(call) if(failed((call),#call))return false
// Yamada on the GPU. All pictures are uploaded once. A frame needs only the numbers from Yamada.FrameData.
struct PortraitScene {
    static constexpr int size=736,nodes=64,slices=9,petals=47,frameSize=16+petals*8;
    static constexpr int behindAt=13,strengthAt=14;
    // Opacity of the petals, out of 256.
    static constexpr unsigned behindDensity=112,frontDensity=215;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D11Texture2D> background,scene;
    ComPtr<ID3D11RenderTargetView> output,gridOutput,sceneOutput;
    ComPtr<ID3D11ShaderResourceView> waves,grid,portrait,mask,sceneInput;
    ComPtr<ID3D11Buffer> constants,behindLayer,frontLayer;
    ComPtr<ID3D11VertexShader> fullVertex,portraitVertex,petalVertex;
    ComPtr<ID3D11PixelShader> gridPixel,portraitPixel,petalPixel,finishPixel;
    ComPtr<ID3D11BlendState> over;
    static bool picture(ID3D11Device* device,DXGI_FORMAT format,int w,int h,int count,const void* data,int texel,
        ID3D11Texture2D** texture,ID3D11ShaderResourceView** view){
        D3D11_SUBRESOURCE_DATA parts[slices]={};
        for(int i=0;i<count;i++){
            parts[i].pSysMem=(const char*)data+size_t(i)*w*h*texel;
            parts[i].SysMemPitch=UINT(w*texel);
        }
        CD3D11_TEXTURE2D_DESC desc(format,w,h,count,1,D3D11_BIND_SHADER_RESOURCE,D3D11_USAGE_IMMUTABLE);
        ComPtr<ID3D11Texture2D> made;
        CHECK(device->CreateTexture2D(&desc,parts,&made));
        if(view)CHECK(device->CreateShaderResourceView(made.Get(),nullptr,view));
        if(texture)*texture=made.Detach();
        return true;
    }
    // A texture that one pass draws and a later pass reads.
    static bool canvas(ID3D11Device* device,DXGI_FORMAT format,int w,int h,
        ID3D11Texture2D** texture,ID3D11RenderTargetView** target,ID3D11ShaderResourceView** view){
        const CD3D11_TEXTURE2D_DESC desc(format,w,h,1,1,D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_RENDER_TARGET);
        ComPtr<ID3D11Texture2D> made;
        CHECK(device->CreateTexture2D(&desc,nullptr,&made));
        CHECK(device->CreateRenderTargetView(made.Get(),nullptr,target));
        CHECK(device->CreateShaderResourceView(made.Get(),nullptr,view));
        if(texture)*texture=made.Detach();
        return true;
    }
    static bool layer(ID3D11Device* device,unsigned first,unsigned density,ID3D11Buffer** made){
        const unsigned values[4]={first,density,0,0};
        const D3D11_SUBRESOURCE_DATA data={values};
        const CD3D11_BUFFER_DESC desc(sizeof values,D3D11_BIND_CONSTANT_BUFFER,D3D11_USAGE_IMMUTABLE);
        CHECK(device->CreateBuffer(&desc,&data,made));
        return true;
    }
    bool init(ID3D11Device* device,ID3D11DeviceContext* with,ID3D11Texture2D* into,
        const unsigned* cutout,const unsigned* back,const float* motion,const unsigned char* strength){
        context=with;
        CHECK(device->CreateRenderTargetView(into,nullptr,&output));
        if(!picture(device,DXGI_FORMAT_B8G8R8A8_UNORM,width,height,1,back,4,&background,nullptr))return false;
        if(!picture(device,DXGI_FORMAT_R32_UINT,size,size,1,cutout,4,nullptr,&portrait))return false;
        if(!picture(device,DXGI_FORMAT_R8_UINT,width,height,1,strength,1,nullptr,&mask))return false;
        if(!picture(device,DXGI_FORMAT_R32G32_FLOAT,nodes,nodes,slices,motion,8,nullptr,&waves))return false;
        if(!canvas(device,DXGI_FORMAT_R32G32_FLOAT,nodes,nodes,nullptr,&gridOutput,&grid))return false;
        if(!canvas(device,DXGI_FORMAT_B8G8R8A8_UNORM,width,height,&scene,&sceneOutput,&sceneInput))return false;
        const CD3D11_BUFFER_DESC numbers(frameSize*sizeof(float),D3D11_BIND_CONSTANT_BUFFER,D3D11_USAGE_DYNAMIC,D3D11_CPU_ACCESS_WRITE);
        CHECK(device->CreateBuffer(&numbers,nullptr,&constants));
        // The number of petals behind the portrait is part of each frame. Three of the five depths are behind it.
        int behind=0;
        for(int i=0;i<petals;i++)behind+=i%5<3;
        if(!layer(device,0,behindDensity,&behindLayer)||!layer(device,behind,frontDensity,&frontLayer))return false;
        CHECK(device->CreateVertexShader(FullVertex,sizeof FullVertex,nullptr,&fullVertex));
        CHECK(device->CreateVertexShader(PortraitVertex,sizeof PortraitVertex,nullptr,&portraitVertex));
        CHECK(device->CreateVertexShader(PetalVertex,sizeof PetalVertex,nullptr,&petalVertex));
        CHECK(device->CreatePixelShader(GridPixel,sizeof GridPixel,nullptr,&gridPixel));
        CHECK(device->CreatePixelShader(PortraitPixel,sizeof PortraitPixel,nullptr,&portraitPixel));
        CHECK(device->CreatePixelShader(PetalPixel,sizeof PetalPixel,nullptr,&petalPixel));
        CHECK(device->CreatePixelShader(FinishPixel,sizeof FinishPixel,nullptr,&finishPixel));
        CD3D11_BLEND_DESC premultiplied{CD3D11_DEFAULT()};
        auto& blend=premultiplied.RenderTarget[0];
        blend.BlendEnable=TRUE;
        blend.SrcBlend=blend.SrcBlendAlpha=D3D11_BLEND_ONE;
        blend.DestBlend=blend.DestBlendAlpha=D3D11_BLEND_INV_SRC_ALPHA;
        CHECK(device->CreateBlendState(&premultiplied,&over));
        return true;
    }
    void pass(ID3D11VertexShader* vertex,ID3D11PixelShader* pixel,ID3D11BlendState* state,int count=1){
        context->VSSetShader(vertex,nullptr,0);
        context->PSSetShader(pixel,nullptr,0);
        context->OMSetBlendState(state,nullptr,~0u);
        context->DrawInstanced(4,count,0,0);
    }
    void petalPass(ID3D11Buffer* which,int count){
        context->VSSetConstantBuffers(1,1,&which);
        context->PSSetConstantBuffers(1,1,&which);
        pass(petalVertex.Get(),petalPixel.Get(),over.Get(),count);
    }
    bool draw(const float* frame,int alpha){
        D3D11_MAPPED_SUBRESOURCE data;
        CHECK(context->Map(constants.Get(),0,D3D11_MAP_WRITE_DISCARD,0,&data));
        std::memcpy(data.pData,frame,frameSize*sizeof(float));
        static_cast<float*>(data.pData)[strengthAt]=float(alpha);
        context->Unmap(constants.Get(),0);
        const int behind=std::clamp(int(frame[behindAt]),0,petals);
        context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP);
        context->VSSetConstantBuffers(0,1,constants.GetAddressOf());
        context->PSSetConstantBuffers(0,1,constants.GetAddressOf());
        const CD3D11_VIEWPORT gridArea(0.f,0.f,float(nodes),float(nodes)),screen(0.f,0.f,float(width),float(height));
        // The two textures that change stay out until they are drawn: nothing can be input and target at once.
        ID3D11ShaderResourceView* inputs[]={waves.Get(),nullptr,portrait.Get(),mask.Get(),nullptr};
        context->PSSetShaderResources(0,5,inputs);
        context->OMSetRenderTargets(1,gridOutput.GetAddressOf(),nullptr);
        context->RSSetViewports(1,&gridArea);
        pass(fullVertex.Get(),gridPixel.Get(),nullptr);
        context->CopyResource(scene.Get(),background.Get());
        context->OMSetRenderTargets(1,sceneOutput.GetAddressOf(),nullptr);
        context->PSSetShaderResources(1,1,grid.GetAddressOf());
        context->RSSetViewports(1,&screen);
        petalPass(behindLayer.Get(),behind);
        pass(portraitVertex.Get(),portraitPixel.Get(),over.Get());
        petalPass(frontLayer.Get(),petals-behind);
        // Presenting unbinds the back buffer, so every frame binds it again.
        context->OMSetRenderTargets(1,output.GetAddressOf(),nullptr);
        context->PSSetShaderResources(4,1,sceneInput.GetAddressOf());
        pass(fullVertex.Get(),finishPixel.Get(),nullptr);
        return true;
    }
};
// Yukimi on the GPU. The still picture and the glyphs are uploaded once. A frame needs only the list from Torii.Arrange.
struct SnowScene {
    static constexpr int most=400,glyphWidth=8,glyphHeight=15;
    struct Numbers{unsigned strength,none[3],cells[most][4];};
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D11RenderTargetView> output;
    ComPtr<ID3D11ShaderResourceView> still,glyphs,mask;
    ComPtr<ID3D11Buffer> constants;
    ComPtr<ID3D11VertexShader> fullVertex,cellVertex;
    ComPtr<ID3D11PixelShader> stillPixel,cellPixel;
    bool init(ID3D11Device* device,ID3D11DeviceContext* with,ID3D11Texture2D* into,
        const unsigned* back,const unsigned* sheet,int count,const unsigned char* strength){
        context=with;
        CHECK(device->CreateRenderTargetView(into,nullptr,&output));
        if(!PortraitScene::picture(device,DXGI_FORMAT_B8G8R8A8_UNORM,width,height,1,back,4,nullptr,&still))return false;
        if(!PortraitScene::picture(device,DXGI_FORMAT_B8G8R8A8_UNORM,glyphWidth,glyphHeight*count,1,sheet,4,nullptr,&glyphs))return false;
        if(!PortraitScene::picture(device,DXGI_FORMAT_R8_UINT,width,height,1,strength,1,nullptr,&mask))return false;
        const CD3D11_BUFFER_DESC numbers(sizeof(Numbers),D3D11_BIND_CONSTANT_BUFFER,D3D11_USAGE_DYNAMIC,D3D11_CPU_ACCESS_WRITE);
        CHECK(device->CreateBuffer(&numbers,nullptr,&constants));
        CHECK(device->CreateVertexShader(FullVertex,sizeof FullVertex,nullptr,&fullVertex));
        CHECK(device->CreateVertexShader(CellVertex,sizeof CellVertex,nullptr,&cellVertex));
        CHECK(device->CreatePixelShader(StillPixel,sizeof StillPixel,nullptr,&stillPixel));
        CHECK(device->CreatePixelShader(CellPixel,sizeof CellPixel,nullptr,&cellPixel));
        return true;
    }
    bool draw(const unsigned* cells,int count,int alpha){
        count=std::clamp(count,0,most);
        D3D11_MAPPED_SUBRESOURCE data;
        CHECK(context->Map(constants.Get(),0,D3D11_MAP_WRITE_DISCARD,0,&data));
        auto numbers=static_cast<Numbers*>(data.pData);
        numbers->strength=unsigned(alpha);
        std::memcpy(numbers->cells,cells,size_t(count)*sizeof numbers->cells[0]);
        context->Unmap(constants.Get(),0);
        const CD3D11_VIEWPORT screen(0.f,0.f,float(width),float(height));
        ID3D11ShaderResourceView* inputs[]={still.Get(),glyphs.Get(),mask.Get()};
        context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP);
        context->VSSetConstantBuffers(0,1,constants.GetAddressOf());
        context->PSSetConstantBuffers(0,1,constants.GetAddressOf());
        context->PSSetShaderResources(0,3,inputs);
        context->RSSetViewports(1,&screen);
        // Presenting unbinds the back buffer, so every frame binds it again.
        context->OMSetRenderTargets(1,output.GetAddressOf(),nullptr);
        context->VSSetShader(fullVertex.Get(),nullptr,0);
        context->PSSetShader(stillPixel.Get(),nullptr,0);
        context->Draw(4,0);
        // Later cells replace earlier ones, as in the reference, so there is no blending.
        context->VSSetShader(cellVertex.Get(),nullptr,0);
        context->PSSetShader(cellPixel.Get(),nullptr,0);
        context->DrawInstanced(4,count,0,0);
        return true;
    }
};
// Where a picture goes and how its edges fade. C# packs this and the opacity into one number, see MainWindow.Packed.
struct Look {
    enum Layout{gate,portrait,room,courtyard} layout;
    int alpha;
    explicit Look(int packed){
        layout=packed<0?portrait:packed>=512?courtyard:packed>=256?room:gate;
        alpha=layout==portrait?-packed:layout==courtyard?packed-512:layout==room?packed-256:packed;
    }
};
// Noel and Autumn on the GPU. Both go the same way: the still picture with its wide light, then many small parts blended over it, then edges and opacity.
// The still picture and the table of shapes are uploaded once. A frame needs only the list from Artwork.Arrange.
struct ArtScene {
    struct Code{const void* data;size_t size;};
    // Rows is the size of the constant buffer in the .hlsl file, in rows of four numbers.
    struct Kind{UINT rows;int most,tableWidth,tableHeight;D3D11_BLEND under;Code first,vertex,pixel,last;};
    Look::Layout layout;
    const Kind& kind;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D11Texture2D> scene;
    ComPtr<ID3D11RenderTargetView> output,sceneOutput;
    ComPtr<ID3D11ShaderResourceView> still,table,mask,sceneInput;
    ComPtr<ID3D11Buffer> constants;
    ComPtr<ID3D11VertexShader> fullVertex,partVertex;
    ComPtr<ID3D11PixelShader> firstPixel,partPixel,lastPixel;
    ComPtr<ID3D11BlendState> blend;
    static const Kind& find(Look::Layout layout){
        #define CODE(name) {name,sizeof name}
        // Light adds up. Leaves cover what is under them.
        static const Kind room={217,200,109,158,D3D11_BLEND_ONE,CODE(RoomPixel),CODE(LightVertex),CODE(LightPixel),CODE(RoomFinishPixel)};
        static const Kind courtyard={354,160,72,288,D3D11_BLEND_INV_SRC_ALPHA,CODE(CourtyardPixel),CODE(PartVertex),CODE(PartPixel),CODE(CourtyardFinishPixel)};
        #undef CODE
        return layout==Look::room?room:courtyard;
    }
    explicit ArtScene(Look::Layout which):layout(which),kind(find(which)){}
    bool init(ID3D11Device* device,ID3D11DeviceContext* with,ID3D11Texture2D* into,
        const unsigned* back,const unsigned* shapes,const unsigned char* strength){
        context=with;
        CHECK(device->CreateRenderTargetView(into,nullptr,&output));
        if(!PortraitScene::picture(device,DXGI_FORMAT_B8G8R8A8_UNORM,width,height,1,back,4,nullptr,&still))return false;
        if(!PortraitScene::picture(device,DXGI_FORMAT_R32_UINT,kind.tableWidth,kind.tableHeight,1,shapes,4,nullptr,&table))return false;
        // Autumn has no soft edges.
        if(layout==Look::room&&!PortraitScene::picture(device,DXGI_FORMAT_R8_UINT,width,height,1,strength,1,nullptr,&mask))return false;
        if(!PortraitScene::canvas(device,DXGI_FORMAT_B8G8R8A8_UNORM,width,height,&scene,&sceneOutput,&sceneInput))return false;
        const CD3D11_BUFFER_DESC numbers(kind.rows*16,D3D11_BIND_CONSTANT_BUFFER,D3D11_USAGE_DYNAMIC,D3D11_CPU_ACCESS_WRITE);
        CHECK(device->CreateBuffer(&numbers,nullptr,&constants));
        CHECK(device->CreateVertexShader(FullVertex,sizeof FullVertex,nullptr,&fullVertex));
        CHECK(device->CreateVertexShader(kind.vertex.data,kind.vertex.size,nullptr,&partVertex));
        CHECK(device->CreatePixelShader(kind.first.data,kind.first.size,nullptr,&firstPixel));
        CHECK(device->CreatePixelShader(kind.pixel.data,kind.pixel.size,nullptr,&partPixel));
        CHECK(device->CreatePixelShader(kind.last.data,kind.last.size,nullptr,&lastPixel));
        CD3D11_BLEND_DESC over{CD3D11_DEFAULT()};
        auto& state=over.RenderTarget[0];
        state.BlendEnable=TRUE;
        state.SrcBlend=state.SrcBlendAlpha=D3D11_BLEND_ONE;
        state.DestBlend=state.DestBlendAlpha=kind.under;
        CHECK(device->CreateBlendState(&over,&blend));
        return true;
    }
    void pass(ID3D11RenderTargetView* to,ID3D11VertexShader* vertex,ID3D11PixelShader* pixel,ID3D11BlendState* state,int count=1){
        context->OMSetRenderTargets(1,&to,nullptr);
        context->VSSetShader(vertex,nullptr,0);
        context->PSSetShader(pixel,nullptr,0);
        context->OMSetBlendState(state,nullptr,~0u);
        context->DrawInstanced(4,count,0,0);
    }
    bool draw(const unsigned* placed,int count,int alpha){
        D3D11_MAPPED_SUBRESOURCE data;
        CHECK(context->Map(constants.Get(),0,D3D11_MAP_WRITE_DISCARD,0,&data));
        std::memcpy(data.pData,placed,kind.rows*16);
        *static_cast<unsigned*>(data.pData)=unsigned(alpha);
        context->Unmap(constants.Get(),0);
        const CD3D11_VIEWPORT screen(0.f,0.f,float(width),float(height));
        // The scene stays out until it is drawn: nothing can be input and target at once.
        ID3D11ShaderResourceView* inputs[]={still.Get(),table.Get(),mask.Get(),nullptr};
        context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP);
        context->VSSetConstantBuffers(0,1,constants.GetAddressOf());
        context->PSSetConstantBuffers(0,1,constants.GetAddressOf());
        context->PSSetShaderResources(0,4,inputs);
        context->RSSetViewports(1,&screen);
        pass(sceneOutput.Get(),fullVertex.Get(),firstPixel.Get(),nullptr);
        pass(sceneOutput.Get(),partVertex.Get(),partPixel.Get(),blend.Get(),std::clamp(count,0,kind.most));
        // Presenting unbinds the back buffer, so every frame binds it again. It also has to replace the scene as the target before that is an input.
        context->OMSetRenderTargets(1,output.GetAddressOf(),nullptr);
        context->PSSetShaderResources(3,1,sceneInput.GetAddressOf());
        pass(output.Get(),fullVertex.Get(),lastPixel.Get(),nullptr);
        return true;
    }
};
struct Surface {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<IDXGISwapChain1> swap;
    ComPtr<IDCompositionDevice> composition;
    ComPtr<IDCompositionTarget> target;
    ComPtr<IDCompositionVisual> visual;
    ComPtr<ID3D11Texture2D> buffer,upload,previewCopy;
    bool previewPending=false;
    unsigned char mask[height*width];
    unsigned char portraitMask[height*width];
    int w=0,h=0;
    LONGLONG presentTicks=0;
    std::unique_ptr<PortraitScene> scene;
    std::unique_ptr<SnowScene> snow;
    std::unique_ptr<ArtScene> art;
    bool init(HWND window){
        CHECK(D3D11CreateDevice(nullptr,HEARTH_DRIVER,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr,0,D3D11_SDK_VERSION,&device,nullptr,&context));
        ComPtr<IDXGIDevice1> dx;
        ComPtr<IDXGIAdapter> adapter;
        ComPtr<IDXGIFactory2> factory;
        CHECK(device.As(&dx));
        CHECK(dx->GetAdapter(&adapter));
        CHECK(adapter->GetParent(IID_PPV_ARGS(&factory)));
        dx->SetMaximumFrameLatency(2);
        DXGI_SWAP_CHAIN_DESC1 desc={};
        desc.Width=width;desc.Height=height;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;
        desc.SampleDesc.Count=1;desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;
        desc.BufferCount=3;desc.SwapEffect=DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
        desc.Scaling=DXGI_SCALING_STRETCH;desc.AlphaMode=DXGI_ALPHA_MODE_PREMULTIPLIED;
        CHECK(factory->CreateSwapChainForComposition(device.Get(),&desc,nullptr,&swap));
        CHECK(swap->GetBuffer(0,IID_PPV_ARGS(&buffer)));
        CHECK(DCompositionCreateDevice(dx.Get(),IID_PPV_ARGS(&composition)));
        CHECK(composition->CreateTargetForHwnd(window,TRUE,&target));
        CHECK(composition->CreateVisual(&visual));
        CHECK(visual->SetContent(swap.Get()));
        CHECK(target->SetRoot(visual.Get()));
        for(int y=0;y<height;y++)for(int x=0;x<width;x++){
            double r=std::hypot((x/double(width)-.5)/.41,(y/double(height)-.5)/.59);
            double edge=std::clamp((x/double(width)-.44)/.27,0.,1.);
            portraitMask[y*width+x]=(unsigned char)(32+223*edge*edge*(3-2*edge));
            mask[y*width+x]=(unsigned char)(255*std::clamp(r<.53?r*.089:.047+(r-.53)*2.028,0.,1.));
        }
        return true;
    }
    static D2D_MATRIX_3X2_F placement(int cx,int cy,Look::Layout layout){
        // The size of a window that is just being minimized. Dividing by it gives no number.
        if(cx<=0||cy<=0)return D2D_MATRIX_3X2_F{1,0,0,1,0,0};
        // Keep the torii in view on compact and portrait windows.
        float zoom=layout==Look::portrait?1.f:std::clamp((std::max)(1.65f*cy/cx,640.f/cx),1.f,1.72f);
        D2D_MATRIX_3X2_F scale={float(cx)*zoom/width,0,0,float(cy)/height,cx*(1-zoom),0};
        if(layout==Look::room){
            float s=(std::max)(float(cx)/width,float(cy)/height);
            scale={s,0,0,s,(cx-width*s)*.57f,(cy-height*s)*.39f};
        }
        if(layout==Look::courtyard){
            // Cover the client area with one pixel of bleed and keep the roof in frame.
            float s=(std::max)(float(cx+2)/width,float(cy+2)/height);
            scale={s,0,0,s,(cx-width*s)*.43f,(cy-height*s)*.22f};
        }
        return scale;
    }
    bool place(int cx,int cy,Look::Layout layout){
        if(cx==w&&cy==h||cx<=0||cy<=0)return true;
        CHECK(visual->SetTransform(placement(cx,cy,layout)));
        CHECK(composition->Commit());
        w=cx;h=cy;
        return true;
    }
    // Copies a finished frame to the back buffer.
    bool copy(const unsigned* src,Look look){
        const unsigned alpha=unsigned(look.alpha);
        const auto opacity=look.layout==Look::portrait?portraitMask:mask;
        // Made on first use: a scene that the GPU draws never needs it.
        if(!upload){
            CD3D11_TEXTURE2D_DESC desc(DXGI_FORMAT_B8G8R8A8_UNORM,width,height,1,1,D3D11_BIND_SHADER_RESOURCE,D3D11_USAGE_DYNAMIC,D3D11_CPU_ACCESS_WRITE);
            CHECK(device->CreateTexture2D(&desc,nullptr,&upload));
        }
        // Write straight into driver memory. This saves one copy of the whole frame.
        D3D11_MAPPED_SUBRESOURCE frame;
        CHECK(context->Map(upload.Get(),0,D3D11_MAP_WRITE_DISCARD,0,&frame));
        // One loop per kind of edge, so that the compiler can use vector instructions in each.
        auto fill=[&](auto at){
            for(int y=0;y<height;y++){
                auto row=(unsigned*)((char*)frame.pData+y*size_t(frame.RowPitch));
                const unsigned* from=src+y*width;
                const unsigned char* strength=opacity+y*width;
                for(int x=0;x<width;x++){
                    unsigned c=from[x],a=at(strength[x]);
                    unsigned rb=(((c&0xff00ff)*a)>>8)&0xff00ff;
                    unsigned ga=((((c>>8)&0xff00ff)*a))&0xff00ff00;
                    row[x]=rb|ga;
                }
            }
        };
        if(look.layout==Look::courtyard)fill([=](unsigned){return alpha;});
        else if(look.layout==Look::room)fill([=](unsigned edge){return ((164+edge*91/255)*alpha)>>8;});
        else fill([=](unsigned edge){return (edge*alpha)>>8;});
        context->Unmap(upload.Get(),0);
        context->CopyResource(buffer.Get(),upload.Get());
        return true;
    }
    bool show(){
        LARGE_INTEGER before,after;
        QueryPerformanceCounter(&before);
        const HRESULT result=swap->Present(0,0);
        QueryPerformanceCounter(&after);
        presentTicks=after.QuadPart-before.QuadPart;
        return !failed(result,"swap->Present");
    }
    bool present(const unsigned* src,int cx,int cy,int alpha){
        const Look look(alpha);
        return place(cx,cy,look.layout)&&copy(src,look)&&show();
    }
    // Windows offers a software device on PCs without a graphics driver, for example in virtual machines.
    // As the main adapter, Microsoft Basic Render Driver can lack the flag, so its fixed numbers count as well.
    bool software(){
        ComPtr<IDXGIDevice> dx;
        ComPtr<IDXGIAdapter> adapter;
        ComPtr<IDXGIAdapter1> known;
        DXGI_ADAPTER_DESC1 desc={};
        return FAILED(device.As(&dx))||FAILED(dx->GetAdapter(&adapter))||FAILED(adapter.As(&known))
            ||FAILED(known->GetDesc1(&desc))||(desc.Flags&DXGI_ADAPTER_FLAG_SOFTWARE)
            ||(desc.VendorId==0x1414&&desc.DeviceId==0x8c);
    }
    bool load(const unsigned* cutout,const unsigned* back,const float* waves){
        // The C# scene needs less than half the CPU time of the shaders there.
        if(!HEARTH_ALLOW_SOFTWARE&&software())return refused("only a software device");
        std::unique_ptr<PortraitScene> next(new(std::nothrow)PortraitScene);
        if(!next)return refused("no memory");
        if(!next->init(device.Get(),context.Get(),buffer.Get(),cutout,back,waves,portraitMask))return false;
        scene=std::move(next);art.reset();
        return true;
    }
    bool loadSnow(const unsigned* back,const unsigned* sheet,int count){
        if(!HEARTH_ALLOW_SOFTWARE&&software())return refused("only a software device");
        std::unique_ptr<SnowScene> next(new(std::nothrow)SnowScene);
        if(!next)return refused("no memory");
        if(!next->init(device.Get(),context.Get(),buffer.Get(),back,sheet,count,mask))return false;
        snow=std::move(next);
        return true;
    }
    bool presentSnow(const unsigned* cells,int count,int cx,int cy,int alpha){
        if(!snow)return refused("this scene is not loaded");
        return place(cx,cy,Look::gate)&&snow->draw(cells,count,alpha)&&show();
    }
    bool loadArt(int number,const unsigned* back,const unsigned* shapes){
        if(!HEARTH_ALLOW_SOFTWARE&&software())return refused("only a software device");
        if(number!=4&&number!=5)return refused("unknown scene");
        // Where a picture is clear, light also changes the alpha, and not by adding up. C# draws such a picture.
        if(!std::all_of(back,back+width*height,[](unsigned c){return c>>24==255;}))return refused("a picture with clear places");
        std::unique_ptr<ArtScene> next(new(std::nothrow)ArtScene(number==4?Look::room:Look::courtyard));
        if(!next)return refused("no memory");
        if(!next->init(device.Get(),context.Get(),buffer.Get(),back,shapes,mask))return false;
        art=std::move(next);scene.reset();
        return true;
    }
    bool drawArt(const unsigned* placed,int count,Look look){
        if(!art||art->layout!=look.layout)return refused("this scene is not loaded");
        return art->draw(placed,count,look.alpha);
    }
    bool presentArt(const unsigned* placed,int count,int cx,int cy,int alpha){
        const Look look(alpha);
        // C# may have drawn on this surface before.
        upload.Reset();
        return place(cx,cy,look.layout)&&drawArt(placed,count,look)&&show();
    }
    bool presentPortrait(const float* frame,int cx,int cy,int alpha){
        // Finished frames came through this one while the controller was visible.
        upload.Reset();
        if(!scene)return refused("this scene is not loaded");
        return place(cx,cy,Look::portrait)&&scene->draw(frame,std::abs(alpha))&&show();
    }
    // The finished scene before mask and opacity. Yukimi has none.
    ID3D11Texture2D* finished()const{return scene?scene->scene.Get():art?art->scene.Get():nullptr;}
    // The controller preview: the finished scene. Returns 1 when target was filled, -1 when that cannot work.
    // Without wait it returns 0 until the graphics card has finished its copy, so that a busy one cannot hold up the window thread.
    int preview(unsigned char* target,int stride,bool wait){
        if(!finished()){refused("no finished scene to copy");return -1;}
        if(!previewCopy){
            CD3D11_TEXTURE2D_DESC desc(DXGI_FORMAT_B8G8R8A8_UNORM,width,height,1,1,0,D3D11_USAGE_STAGING,D3D11_CPU_ACCESS_READ);
            if(failed(device->CreateTexture2D(&desc,nullptr,&previewCopy),"CreateTexture2D for the preview"))return -1;
        }
        if(wait||!previewPending){
            context->CopyResource(previewCopy.Get(),finished());
            previewPending=true;
            // Without this, the driver keeps the copy back until the next frame, which then comes too early to read it.
            if(!wait)context->Flush();
        }
        D3D11_MAPPED_SUBRESOURCE data;
        const HRESULT result=context->Map(previewCopy.Get(),0,D3D11_MAP_READ,wait?0:D3D11_MAP_FLAG_DO_NOT_WAIT,&data);
        if(result==DXGI_ERROR_WAS_STILL_DRAWING)return 0;
        previewPending=false;
        if(failed(result,"Map for the preview"))return -1;
        for(int y=0;y<height;y++)std::memcpy(target+y*size_t(stride),(const char*)data.pData+y*size_t(data.RowPitch),width*4);
        context->Unmap(previewCopy.Get(),0);
        return 1;
    }
    bool capture(const unsigned* src,const float* frame,int alpha,unsigned* out){
        if(src?!copy(src,Look(alpha)):!scene||!scene->draw(frame,std::abs(alpha)))return false;
        // Zero opacity would only give an empty picture, so it asks for the scene before mask and opacity.
        return readBack(!src&&alpha==0?finished():buffer.Get(),out);
    }
    bool readBack(ID3D11Texture2D* from,unsigned* out){
        ComPtr<ID3D11Texture2D> read;
        CD3D11_TEXTURE2D_DESC desc(DXGI_FORMAT_B8G8R8A8_UNORM,width,height,1,1,0,D3D11_USAGE_STAGING,D3D11_CPU_ACCESS_READ);
        CHECK(device->CreateTexture2D(&desc,nullptr,&read));
        context->CopyResource(read.Get(),from);
        D3D11_MAPPED_SUBRESOURCE data;
        CHECK(context->Map(read.Get(),0,D3D11_MAP_READ,0,&data));
        for(int y=0;y<height;y++)std::memcpy(out+y*width,(const char*)data.pData+y*size_t(data.RowPitch),width*4);
        context->Unmap(read.Get(),0);
        return true;
    }
};
extern "C" __declspec(dllexport) Surface* OpenSurface(HWND hwnd){
    // No exception may leave this library: the caller is C#.
    failure={};
    auto s=new(std::nothrow)Surface;
    if(s&&s->init(hwnd))return s;
    if(!s)refused("no memory");
    // The device goes away together with the surface.
    else if(s->device){failure.device=s->device->GetDeviceRemovedReason();failure.known=1;}
    delete s;return nullptr;
}
// Fits the last frame to a new window size at once. The next frame would only come later.
extern "C" __declspec(dllexport) int PlaceSurface(Surface* s,int w,int h,int a){
    return s->place(w,h,Look(a).layout);
}
extern "C" __declspec(dllexport) int DrawSurface(Surface* s,unsigned* src,int w,int h,int a){
    return s->present(src,w,h,a);
}
// Prepares the GPU version of Yamada. Zero means that this device cannot draw it; DrawSurface still works then.
extern "C" __declspec(dllexport) int LoadPortrait(Surface* s,const unsigned* cutout,const unsigned* back,const float* waves){
    return s->load(cutout,back,waves);
}
extern "C" __declspec(dllexport) int DrawPortrait(Surface* s,const float* frame,int w,int h,int a){
    return s->presentPortrait(frame,w,h,a);
}
// The same for Yukimi: the still picture, all glyphs below each other, then per frame a list of four numbers per cell.
extern "C" __declspec(dllexport) int LoadSnow(Surface* s,const unsigned* back,const unsigned* glyphs,int count){
    return s->loadSnow(back,glyphs,count);
}
extern "C" __declspec(dllexport) int DrawSnow(Surface* s,const unsigned* cells,int count,int w,int h,int a){
    return s->presentSnow(cells,count,w,h,a);
}
// The same for Noel, scene 4, and Autumn, scene 5: the still picture and a table of shapes, then per frame the numbers of Noel.hlsl or Autumn.hlsl.
extern "C" __declspec(dllexport) int LoadArt(Surface* s,int scene,const unsigned* back,const unsigned* shapes){
    return s->loadArt(scene,back,shapes);
}
extern "C" __declspec(dllexport) int DrawArt(Surface* s,const unsigned* placed,int count,int w,int h,int a){
    return s->presentArt(placed,count,w,h,a);
}
extern "C" __declspec(dllexport) int CopyPreview(Surface* s,unsigned char* target,int stride,int wait){
    return s->preview(target,stride,wait!=0);
}
// Zero after the graphics device was lost, for example through a driver restart. A still scene draws nothing that would notice it.
extern "C" __declspec(dllexport) int SurfaceAlive(Surface* s){
    BOOL valid=FALSE;
    if(failed(s->device->GetDeviceRemovedReason(),"graphics device")||failed(s->composition->CheckDeviceState(&valid),"composition->CheckDeviceState"))return 0;
    return valid||refused("the connection to the compositor is no longer valid");
}
// For "--measure": what failed since the last question. Without a surface, why it did not open.
extern "C" __declspec(dllexport) void SurfaceFailure(Surface* s,Failure* out){
    *out=failure;
    if(s){out->device=s->device->GetDeviceRemovedReason();out->known=1;}
    failure={};
}
// For "--measure": milliseconds inside the last Present, zero if there was none since the last call. Then the newest frame that reached the display, and the refresh that showed it.
extern "C" __declspec(dllexport) double SurfaceTimes(Surface* s,unsigned* shown,unsigned* refresh){
    DXGI_FRAME_STATISTICS statistics={};
    if(FAILED(s->swap->GetFrameStatistics(&statistics)))statistics={};
    *shown=statistics.PresentCount;*refresh=statistics.PresentRefreshCount;
    LARGE_INTEGER second;
    QueryPerformanceFrequency(&second);
    const double spent=s->presentTicks*1000./second.QuadPart;
    s->presentTicks=0;
    return spent;
}
// For tests: draws one frame without showing it and copies the result to out. Pixels select the upload path.
extern "C" __declspec(dllexport) int CaptureSurface(Surface* s,const unsigned* pixels,const float* frame,int a,unsigned* out){
    return s->capture(pixels,frame,a,out);
}
extern "C" __declspec(dllexport) int CaptureSnow(Surface* s,const unsigned* cells,int count,int a,unsigned* out){
    return s->snow&&s->snow->draw(cells,count,a)&&s->readBack(s->buffer.Get(),out);
}
// Zero opacity asks for the scene before edges and opacity, as in CaptureSurface.
extern "C" __declspec(dllexport) int CaptureArt(Surface* s,const unsigned* placed,int count,int a,unsigned* out){
    const Look look(a);
    return s->drawArt(placed,count,look)&&s->readBack(look.alpha==0?s->finished():s->buffer.Get(),out);
}
extern "C" __declspec(dllexport) void SurfacePlacement(int w,int h,int a,D2D_MATRIX_3X2_F* out){
    *out=Surface::placement(w,h,Look(a).layout);
}
extern "C" __declspec(dllexport) void CloseSurface(Surface* s){delete s;}
