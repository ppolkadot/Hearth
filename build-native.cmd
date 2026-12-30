@echo off
setlocal
if not defined VSCMD_VER (
  for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do call "%%i\Common7\Tools\VsDevCmd.bat" -arch=x64 -no_logo
)
rem "build-native.cmd warp" makes a library for tests on PCs without a graphics device. It draws with the software rasterizer.
set OUTPUT=HearthSurface.dll
set DRIVER=
if /i "%1"=="warp" set OUTPUT=obj\warp\HearthSurface.dll& set DRIVER=/DHEARTH_DRIVER=D3D_DRIVER_TYPE_WARP /DHEARTH_ALLOW_SOFTWARE=true /Foobj\warp\
if not exist obj\warp mkdir obj\warp
if not exist obj\shaders mkdir obj\shaders
rem Without this, a failed build would leave an old library that looks like a new one.
if exist %OUTPUT% del %OUTPUT%
for %%s in (FullVertex PortraitVertex PetalVertex) do fxc /nologo /T vs_4_0 /O3 /WX /Qstrip_debug /Qstrip_reflect /E %%s /Vn %%s /Fh obj\shaders\%%s.h Yamada.hlsl >nul || exit /b 1
for %%s in (GridPixel PortraitPixel PetalPixel FinishPixel) do fxc /nologo /T ps_4_0 /O3 /WX /Qstrip_debug /Qstrip_reflect /E %%s /Vn %%s /Fh obj\shaders\%%s.h Yamada.hlsl >nul || exit /b 1
fxc /nologo /T vs_4_0 /O3 /WX /Qstrip_debug /Qstrip_reflect /E CellVertex /Vn CellVertex /Fh obj\shaders\CellVertex.h Yukimi.hlsl >nul || exit /b 1
for %%s in (StillPixel CellPixel) do fxc /nologo /T ps_4_0 /O3 /WX /Qstrip_debug /Qstrip_reflect /E %%s /Vn %%s /Fh obj\shaders\%%s.h Yukimi.hlsl >nul || exit /b 1
fxc /nologo /T vs_4_0 /O3 /WX /Qstrip_debug /Qstrip_reflect /E LightVertex /Vn LightVertex /Fh obj\shaders\LightVertex.h Noel.hlsl >nul || exit /b 1
for %%s in (RoomPixel LightPixel RoomFinishPixel) do fxc /nologo /T ps_4_0 /O3 /WX /Qstrip_debug /Qstrip_reflect /E %%s /Vn %%s /Fh obj\shaders\%%s.h Noel.hlsl >nul || exit /b 1
fxc /nologo /T vs_4_0 /O3 /WX /Qstrip_debug /Qstrip_reflect /E PartVertex /Vn PartVertex /Fh obj\shaders\PartVertex.h Autumn.hlsl >nul || exit /b 1
for %%s in (CourtyardPixel PartPixel CourtyardFinishPixel) do fxc /nologo /T ps_4_0 /O3 /WX /Qstrip_debug /Qstrip_reflect /E %%s /Vn %%s /Fh obj\shaders\%%s.h Autumn.hlsl >nul || exit /b 1
cl /nologo /O2 /std:c++17 /EHsc /MT /LD /I obj\shaders %DRIVER% Surface.cpp /link d3d11.lib dcomp.lib dxgi.lib /OUT:%OUTPUT%
