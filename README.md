# VolumeControlApp

Ứng dụng Windows điều khiển âm lượng bằng núm xoay ảo, phát nhạc từ máy và chỉnh EQ.

## Tải và cài đặt

1. Tải [VolumeControlApp-Setup-win-x64.exe](https://github.com/acehung/volume/releases/latest/download/VolumeControlApp-Setup-win-x64.exe).
2. Mở tệp vừa tải và làm theo trình cài đặt. Sau đó mở **VolumeControlApp** từ menu Start.

Bộ cài chưa có chữ ký số nên Windows SmartScreen có thể cảnh báo. Kiểm tra mã SHA-256 bên dưới, rồi chọn **More info** > **Run anyway** nếu mã khớp. Khi cập nhật, chạy bộ cài mới đè lên bản cũ; cài đặt được giữ nguyên.

Bản cài dành cho Windows 10 phiên bản 2004 trở lên và Windows 11 trên máy x64. Bộ cài chứa ứng dụng, .NET, Windows App SDK và thư viện Visual C++. Nếu máy chưa có WebView2 (Windows 11 có sẵn), bộ cài tải thêm từ Microsoft nên cần Internet. Có thể xác minh tệp tải về bằng mã SHA-256 đính kèm trong [GitHub Releases](https://github.com/acehung/volume/releases).

### Âm lượng riêng từng ứng dụng và trang web

Trong **Bộ trộn âm thanh**, kéo núm lên/xuống hoặc lăn chuột để chỉnh, giữ Shift để tinh chỉnh, nhấp đúp để về mặc định, nhấp vào con số để nhập.

Trong cửa sổ mini, chọn mục cần chỉnh ở **Đối tượng âm lượng** rồi xoay núm hoặc kéo thanh trượt. Danh sách gồm các ứng dụng đang mở và từng tab của trình duyệt.

Windows chỉ chỉnh được âm lượng của cả trình duyệt, nên chỉnh riêng từng trang cần tiện ích đi kèm (Chrome, Edge, Brave và trình duyệt nhân Chromium khác). Chỉ cài một lần:

1. Mở `chrome://extensions`, `edge://extensions` hoặc `brave://extensions` và bật chế độ nhà phát triển.
2. Chọn **Load unpacked** và trỏ đến `%LOCALAPPDATA%\Programs\VolumeControlApp\BrowserExtension`.

Tiện ích tự kết nối, không cần mã. Sau khi cập nhật ứng dụng, bấm **Reload** cho tiện ích.

### Điều khiển từ điện thoại Android (đang thử nghiệm)

Điện thoại chỉnh laptop qua Bluetooth: 5 núm của bộ trộn, tắt tiếng, giảm 20 dB, Equalizer, và từng ứng dụng hoặc trang web đang mở. Đặt ngón tay lên núm rồi xoay tròn để chỉnh.

1. Trên điện thoại (Android 5 trở lên, 64-bit ARM), tải [VolumeControlApp-android.apk](https://github.com/acehung/volume/releases/latest/download/VolumeControlApp-android.apk) và cài. Android sẽ hỏi quyền cài ứng dụng từ trình duyệt.
1. Ghép đôi điện thoại với laptop trong cài đặt Bluetooth.
1. Trên laptop, vào **Cài đặt > Điều khiển**, bật **Cho phép điện thoại điều khiển** rồi bấm **Thêm điện thoại**.
1. Trên điện thoại, mở ứng dụng, bấm **Laptop**, chọn tên laptop và nhập mã 6 số.

Laptop phải đang thức và ứng dụng đang chạy, kể cả khi thu xuống khay hệ thống. Bấm **Thu hồi quyền** để chặn một điện thoại. Hai bên nên dùng cùng phiên bản.

Khi có bản mới, màn hình điều khiển laptop hiện nút **Cập nhật app**. Ứng dụng tải tệp từ GitHub Releases của kho này, kiểm tra mã SHA-256 rồi mở trình cài đặt của Android để bạn xác nhận.

### Tính năng EQ tùy chọn

- **EQ nhạc trong ứng dụng** có sẵn sau khi cài.
- **EQ cho tab Chrome hoặc Edge** dùng tiện ích trong thư mục `%LOCALAPPDATA%\Programs\VolumeControlApp\BrowserExtension`. Mở `chrome://extensions` hoặc `edge://extensions`, bật chế độ nhà phát triển rồi chọn **Load unpacked** và trỏ đến thư mục đó. Trong VolumeControlApp, bật EQ web, sao chép mã kết nối và dán vào phần tùy chọn của tiện ích. Bấm biểu tượng tiện ích một lần trên mỗi tab cần EQ; nhiều tab có thể bật cùng lúc và dùng chung một bộ EQ.
- **EQ toàn hệ thống** dùng Equalizer APO. Tính năng này cần cài [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) và bật nó cho thiết bị đầu ra bằng Device Selector.

### EQ web trong mã nguồn hiện tại

Ứng dụng tạo mã kết nối mới mỗi lần chạy và mỗi lần bật lại EQ web. Bấm **Lấy mã kết nối** để sao chép, dán vào tùy chọn của tiện ích và bấm **Kết nối**. Mã chỉ dùng cho phiên hiện tại; không chia sẻ mã này.

Bấm **Đổi mã kết nối** để thu hồi mã cũ rồi ghép lại tiện ích bằng mã mới. **Thu hồi / Tắt EQ web** đóng kết nối; tiện ích trở về âm thanh gốc khi không còn nhận được cấu hình hợp lệ. Mã của phiên trước không còn sử dụng được.

Khi cập nhật từ mã nguồn, dùng thư mục `VolumeControlApp/BrowserExtension` cùng phiên bản với ứng dụng. Trên `chrome://extensions` hoặc `edge://extensions`, chọn **Reload** cho tiện ích rồi ghép lại mã. Cơ chế ghép mã mới không tương thích với tiện ích cũ. Hướng dẫn này mô tả mã nguồn hiện tại; bộ cài trong Releases chỉ thay đổi khi có bản phát hành mới.

Âm thanh tab được capture và xử lý cục bộ trong trình duyệt. Cầu nối `127.0.0.1` trao đổi cấu hình EQ và trạng thái áp dụng, không gửi dữ liệu âm thanh PCM đến ứng dụng hoặc máy chủ bên ngoài.

## Dữ liệu

Nhạc nhập và cài đặt được lưu trên máy người dùng. Khi bật EQ web, tiện ích xử lý âm thanh ngay trong tab được chọn và chỉ nhận hệ số EQ qua `127.0.0.1` bằng mã kết nối riêng. Để chỉnh âm lượng tab, tiện ích cần quyền trên các trang web. Nó chỉ gửi tên tab, trạng thái phát và mức âm lượng đến ứng dụng qua `127.0.0.1:38963`; ứng dụng chỉ nhận yêu cầu từ đúng ID của tiện ích, không lưu danh sách này và không gửi lên Internet.

Điều khiển từ điện thoại mặc định tắt. Khi bật, laptop chỉ nhận thiết bị đã ghép đôi qua kết nối Bluetooth có mã hóa và đã nhập đúng mã. Điện thoại được phép sẽ nhận mức âm lượng, tên các ứng dụng đang mở và tên các tab mà tiện ích quản lý; tên những tab khác không được gửi. Điện thoại chỉ gửi được lệnh âm thanh.

Khi mở màn hình điều khiển laptop, ứng dụng Android hỏi GitHub về phiên bản mới, tối đa một lần mỗi ngày. Yêu cầu này không kèm dữ liệu cá nhân; GitHub thấy địa chỉ IP như khi mở một trang web.

GitHub chứa mã nguồn, tài nguyên đi kèm dự án và các bản cài đặt phát hành.

## Tạo bộ cài

Khi đẩy một tag dạng `v1.2.3`, GitHub Actions tự tạo bộ cài, cài thử rồi đăng lên Releases cùng tệp APK. APK được ký trên máy của người phát hành, đẩy lên `refs/apk/v1.2.3` và phải khớp `installer/android.sha256`. Để tạo bộ cài trên máy:

Trên Windows x64, cài .NET 10 SDK, workload `maui-windows`, Inno Setup 6 và bộ công cụ C++ của Visual Studio. Chạy từ thư mục gốc của kho, dùng đường dẫn `x64\Microsoft.VC143.CRT` trong thư mục `VC\Redist\MSVC` của bản Visual Studio đã cài.

```powershell
dotnet workload install maui-windows
.\installer\Build-Installer.ps1 -InnoCompiler 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' `
    -VCRedistDirectory 'C:\path\to\VC\Redist\MSVC\14.44.35112\x64\Microsoft.VC143.CRT'
```

Bộ cài và tệp SHA-256 nằm trong `artifacts\release`. Có thể truyền `-WebViewInstaller` để dùng bộ cài WebView2 của Microsoft đã tải trước.
