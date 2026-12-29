# OpenTabletDriver4A1201

**Artisul A1201** 専用に軽量化・機能拡張した [OpenTabletDriver](https://github.com/OpenTabletDriver/OpenTabletDriver) 派生版です。

- Artisul A1201 専用構成（他機種設定・パーサーを削除して軽量化）
- 上部タッチバー（16 ソフトキー）対応
- 外部ドライバ不要のネイティブ **Windows Ink**（筆圧・傾き）出力モード内蔵
- 筆圧カーブフィルタ ＆ A1201 専用モダン WPF UI

## 対応環境

- **OS**: Windows 10 (1809 以降) / Windows 11 (x64)
- **デバイス**: Artisul A1201 (`VID: 0x256C`, `PID: 0x006D` / `0x0064`)
- **ランタイム**: [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)（ソースからビルドする場合は .NET 10 SDK）

## インストール・起動

### リリース版を使う場合
1. [Releases](https://github.com/akky1023/OpenTabletDriver4A1201/releases) から `OpenTabletDriver4A1201-win-x64.zip` をダウンロードして展開します。
2. 既存の公式ドライバや通常の OpenTabletDriver が起動している場合は終了します。
3. `OpenTabletDriver.A1201.exe` を実行します（バックグラウンドの `OpenTabletDriver.Daemon.exe` も自動起動します）。

### ソースからビルドする場合
```powershell
dotnet build OpenTabletDriver.A1201.slnf
dotnet build OpenTabletDriver.A1201.UI/OpenTabletDriver.A1201.UI.csproj
.\OpenTabletDriver.A1201.UI\bin\Debug\net10.0-windows\OpenTabletDriver.A1201.exe
```

## ライセンス・クレジット

本ソフトウェアは [OpenTabletDriver](https://github.com/OpenTabletDriver/OpenTabletDriver) をベースに改変した派生版であり、同じく **LGPL-3.0-or-later** ライセンスの下で公開されます。詳細は [LICENSE](LICENSE) を参照してください。
