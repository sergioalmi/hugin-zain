@echo off
REM Compila GestorCamaras.exe con el compilador de C# que ya trae Windows (.NET Framework 4).
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /nowarn:420 /target:winexe /platform:x64 /optimize+ /codepage:65001 /win32icon:app.ico ^
  /out:..\GestorCamaras.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll ^
  GestorCamaras.cs Pose.cs Ui.cs Onnx.cs Faces.cs Geo.cs Map.cs Drone.cs Tracks.cs Actions.cs Enrol.cs
if errorlevel 1 (echo. & echo ERROR al compilar & pause) else (echo Compilado: ..\GestorCamaras.exe)
