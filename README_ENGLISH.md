# OpenTabletDriver4A1201

[日本語](README.md)

A modded fork of [OpenTabletDriver](https://github.com/OpenTabletDriver/OpenTabletDriver) for A1201.

## Requirements

- **OS**: Windows 10 (1809 or later) / Windows 11 (x64)
- **Device**: Artisul A1201 (`VID: 0x256C`, `PID: 0x006D` / `0x0064`)
- **Runtime**: [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) (.NET 10 SDK if you want to build from source)

## How to Use

### From Releases
1. Download `OpenTabletDriver.A1201.exe` from [Releases](https://github.com/akky1023/OpenTabletDriver4A1201/releases) and run it.

Please close other drivers (official one or original OTD) to avoid conflicts.

### Building from Source
```powershell
dotnet build OpenTabletDriver.A1201.slnf
dotnet build OpenTabletDriver.A1201.UI/OpenTabletDriver.A1201.UI.csproj
.\OpenTabletDriver.A1201.UI\bin\Debug\net10.0-windows\OpenTabletDriver.A1201.exe
```

## License

Same as [OpenTabletDriver](https://github.com/OpenTabletDriver/OpenTabletDriver).
**LGPL-3.0-or-later**

See [LICENSE](LICENSE) for details.
