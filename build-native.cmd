@echo off
setlocal
if not defined VSCMD_VER (
  for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do call "%%i\Common7\Tools\VsDevCmd.bat" -arch=x64 -no_logo
)
if not exist obj\shaders mkdir obj\shaders
for %%s in (FullVertex PortraitVertex PetalVertex) do fxc /nologo /T vs_4_0 /O3 /WX /Qstrip_debug /Qstrip_reflect /E %%s /Vn %%s /Fh obj\shaders\%%s.h Yamada.hlsl >nul || exit /b 1
for %%s in (GridPixel PortraitPixel PetalPixel FinishPixel) do fxc /nologo /T ps_4_0 /O3 /WX /Qstrip_debug /Qstrip_reflect /E %%s /Vn %%s /Fh obj\shaders\%%s.h Yamada.hlsl >nul || exit /b 1
cl /nologo /O2 /std:c++17 /EHsc /MT /LD /I obj\shaders Surface.cpp /link d3d11.lib dcomp.lib dxgi.lib /OUT:HearthSurface.dll
