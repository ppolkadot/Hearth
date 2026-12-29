@echo off
setlocal
if not defined VSCMD_VER (
  for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do call "%%i\Common7\Tools\VsDevCmd.bat" -arch=x64 -no_logo
)
cl /nologo /O2 /std:c++17 /EHsc /MT /LD Surface.cpp /link d3d11.lib dcomp.lib dxgi.lib /OUT:HearthSurface.dll
