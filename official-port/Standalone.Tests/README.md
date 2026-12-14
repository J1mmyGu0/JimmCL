# Standalone packaging regression checks

This host references only .NET Framework and WPF. It does not reference PCL or the theme DLL at compile time, and it does not open a launcher window.

Build the launcher and this project, then place **only the launcher EXE** into a clean directory:

```powershell
dotnet build official-port/Standalone.Tests/Standalone.Tests.csproj -c Release
official-port/Standalone.Tests/bin/Release/net48/Standalone.Tests.exe 'C:\test\Plain Craft Launcher 2.exe'
```

Repeat with an arbitrary EXE name in another clean directory. Test an old `ThemePort.Runtime.dll` beside the EXE with the additional `--stale-sidecar` argument.

Each case verifies the embedded resource, palette hooks, settings controls, and WPF resource updates. It also checks that `PCL.ThemePort.Embedded.Runtime` is loaded from memory rather than an adjacent file. The assembly's distinct identity prevents an old sidecar from replacing the embedded implementation.
