#!/bin/bash
# Builds AlienRig Companion on Linux: same sources and options as build.ps1.
# Usage: build.sh <project dir> <reference assemblies dir (v4.8)> <out.exe> [demo]
set -e
src="$1/src"; ref="$2"; man=app.manifest; def=()
[ "$4" = demo ] && { man=demo.manifest; def=(/define:DEMO); }
csc=$(ls /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll | tail -1)
refs=(); for r in mscorlib System System.Core System.Xaml System.Management System.Drawing System.Windows.Forms System.Runtime.Serialization System.Xml WindowsBase PresentationCore PresentationFramework Microsoft.CSharp UIAutomationTypes UIAutomationProvider; do refs+=("/reference:$ref/$r.dll"); done
dotnet "$csc" /noconfig /nostdlib+ /nologo /langversion:5 /target:winexe /platform:x64 /optimize+ /warn:4 /codepage:65001 /debug- "/out:$3" "/win32icon:$src/app.ico" "/win32manifest:$src/$man" "/resource:$src/Window.xaml,Window.xaml" "/resource:$src/Optimize.xaml,Optimize.xaml" "/resource:$src/app.ico,app.ico" "${def[@]}" "${refs[@]}" "$src"/*.cs
