#include <windows.h>
#include <d3d11.h>
#include <dcomp.h>
#include <dxgi1_3.h>
#include <wrl/client.h>
#include <cmath>
#include <algorithm>
using Microsoft::WRL::ComPtr;
constexpr int width=1280,height=720;
#define CHECK(call) if(FAILED(call))return false
struct Surface {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<IDXGISwapChain1> swap;
    ComPtr<IDCompositionDevice> composition;
    ComPtr<IDCompositionTarget> target;
    ComPtr<IDCompositionVisual> visual;
    ComPtr<ID3D11Texture2D> buffer;
    unsigned pixels[height*width];
    unsigned char mask[height*width];
    unsigned char portraitMask[height*width];
    int w=0,h=0;
    bool init(HWND window){
        CHECK(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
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
    bool present(const unsigned* src,int cx,int cy,int alpha){
        bool portrait=alpha<0;
        if(portrait)alpha=-alpha;
        const auto opacity=portrait?portraitMask:mask;
        if(cx!=w||cy!=h){
            // Keep the torii in view on compact and portrait windows.
            float zoom=portrait?1.f:std::clamp((std::max)(1.65f*cy/cx,640.f/cx),1.f,1.72f);
            D2D_MATRIX_3X2_F scale={float(cx)*zoom/width,0,0,float(cy)/height,cx*(1-zoom),0};
            CHECK(visual->SetTransform(scale));
            CHECK(composition->Commit());
            w=cx;h=cy;
        }
        for(int i=0;i<width*height;i++){
            unsigned c=src[i],a=(opacity[i]*alpha)>>8;
            unsigned rb=(((c&0xff00ff)*a)>>8)&0xff00ff;
            unsigned ga=((((c>>8)&0xff00ff)*a))&0xff00ff00;
            pixels[i]=rb|ga;
        }
        context->UpdateSubresource(buffer.Get(),0,nullptr,pixels,width*4,0);
        CHECK(swap->Present(0,0));
        return true;
    }
};
extern "C" __declspec(dllexport) Surface* OpenSurface(HWND hwnd){
    auto s=new Surface;
    if(s->init(hwnd))return s;
    delete s;return nullptr;
}
extern "C" __declspec(dllexport) int DrawSurface(Surface* s,unsigned* src,int w,int h,int a){
    return s->present(src,w,h,a);
}
extern "C" __declspec(dllexport) void CloseSurface(Surface* s){delete s;}
