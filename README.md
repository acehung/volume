# VolumeControlApp

Ứng dụng Windows điều khiển âm lượng bằng núm xoay ảo, phát nhạc từ máy và chỉnh EQ.

## Tải và cài đặt

1. Tải [VolumeControlApp-Setup-win-x64.exe](https://github.com/acehung/volume/releases/latest/download/VolumeControlApp-Setup-win-x64.exe).
2. Mở tệp vừa tải và làm theo trình cài đặt. Sau đó mở **VolumeControlApp** từ menu Start.

Bản cài dành cho Windows 10 phiên bản 2004 trở lên và Windows 11 trên máy x64. Bộ cài chứa ứng dụng, .NET, Windows App SDK, thư viện Visual C++ và bộ cài ngoại tuyến WebView2. Có thể xác minh tệp tải về bằng mã SHA-256 đính kèm trong [GitHub Releases](https://github.com/acehung/volume/releases).

### Tính năng EQ tùy chọn

- **EQ nhạc trong ứng dụng** có sẵn sau khi cài.
- **EQ cho tab Chrome hoặc Edge** dùng tiện ích trong thư mục `%LOCALAPPDATA%\Programs\VolumeControlApp\BrowserExtension`. Mở `chrome://extensions` hoặc `edge://extensions`, bật chế độ nhà phát triển rồi chọn **Load unpacked** và trỏ đến thư mục đó. Trong VolumeControlApp, bật EQ web, sao chép mã kết nối và dán vào phần tùy chọn của tiện ích. Bấm biểu tượng tiện ích trên tab cần chỉnh.
- **EQ toàn hệ thống** dùng Equalizer APO. Tính năng này cần cài [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) và bật nó cho thiết bị đầu ra bằng Device Selector.

## Dữ liệu

Nhạc nhập và cài đặt được lưu trên máy người dùng. Khi bật EQ web, tiện ích xử lý âm thanh ngay trong tab được chọn và chỉ nhận hệ số EQ qua `127.0.0.1` bằng mã kết nối riêng. GitHub chứa mã nguồn, tài nguyên đi kèm dự án và các bản cài đặt phát hành.

## Tạo bộ cài

Trên Windows x64, cài .NET 10 SDK, workload `maui-windows`, Inno Setup 6 và bộ công cụ C++ của Visual Studio. Chạy từ thư mục gốc của kho, dùng đường dẫn `x64\Microsoft.VC143.CRT` trong thư mục `VC\Redist\MSVC` của bản Visual Studio đã cài.

```powershell
dotnet workload install maui-windows
.\installer\Build-Installer.ps1 -InnoCompiler 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' `
    -VCRedistDirectory 'C:\path\to\VC\Redist\MSVC\14.44.35112\x64\Microsoft.VC143.CRT'
```

Bộ cài và tệp SHA-256 nằm trong `artifacts\release`. Có thể truyền `-WebViewInstaller` để dùng bộ cài WebView2 Evergreen Standalone x64 đã tải trước từ Microsoft.
