# OpenTabletDriver4A1201

[English](README_ENGLISH.md)

A1201専用に軽量化・機能拡張した [OpenTabletDriver](https://github.com/OpenTabletDriver/OpenTabletDriver) の改変版．

## 対応環境

- **OS**: Windows 10 (1809 以降) / Windows 11 (x64)
- **デバイス**: Artisul A1201 (`VID: 0x256C`, `PID: 0x006D` / `0x0064`)
- **ランタイム**: [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)（ソースからビルドする場合は .NET 10 SDK）

## インストール・起動

### リリース版を使う場合
1. [Releases](https://github.com/akky1023/OpenTabletDriver4A1201/releases) から `OpenTabletDriver.A1201.exe` をダウンロードして実行

※既存の公式ドライバや通常の OpenTabletDriver が起動している場合は終了すること (シンプルに競合するので)

### ソースからビルドする場合
```powershell
dotnet build OpenTabletDriver.A1201.slnf
dotnet build OpenTabletDriver.A1201.UI/OpenTabletDriver.A1201.UI.csproj
.\OpenTabletDriver.A1201.UI\bin\Debug\net10.0-windows\OpenTabletDriver.A1201.exe
```

## ライセンス・クレジット

[OpenTabletDriver](https://github.com/OpenTabletDriver/OpenTabletDriver) と同じ．
**LGPL-3.0-or-later**

本文は [LICENSE](LICENSE) を参照のこと．
