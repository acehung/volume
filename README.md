# VolumeControlApp

Ứng dụng Windows chỉnh âm lượng từng ứng dụng và từng tab trình duyệt bằng núm xoay, có phát nhạc, EQ và điều khiển từ điện thoại Android.

## Tải và cài đặt

- **Windows** 10 (2004 trở lên) hoặc 11, x64: [VolumeControlApp-Setup-win-x64.exe](https://github.com/acehung/volume/releases/latest/download/VolumeControlApp-Setup-win-x64.exe)
- **Android** 5 trở lên, ARM 64-bit: [VolumeControlApp-android.apk](https://github.com/acehung/volume/releases/latest/download/VolumeControlApp-android.apk)

Bộ cài Windows chưa có chữ ký số nên SmartScreen có thể cảnh báo. Đối chiếu mã SHA-256 trong [Releases](https://github.com/acehung/volume/releases), nếu khớp thì chọn **More info** > **Run anyway**. Khi có bản mới, app hiện nút **Cập nhật**: bấm một lần là app tự tải, cài và mở lại, cài đặt được giữ nguyên. Bản 1.4.0 trở xuống chưa có nút này, hãy chạy bộ cài mới đè lên.

## Chỉnh âm lượng từng tab

Cần cài tiện ích đi kèm một lần (Chrome, Edge, Brave):

1. Mở `chrome://extensions`, `edge://extensions` hoặc `brave://extensions` và bật chế độ nhà phát triển.
2. Chọn **Load unpacked** và trỏ đến `%LOCALAPPDATA%\Programs\VolumeControlApp\BrowserExtension`.

Sau đó chọn tab ở **Đối tượng âm lượng** trong cửa sổ mini rồi xoay núm. Mỗi lần cập nhật ứng dụng, bấm **Reload** cho tiện ích.

## Điều khiển từ điện thoại (thử nghiệm)

1. Ghép đôi điện thoại với laptop trong cài đặt Bluetooth.
2. Trên laptop, vào **Cài đặt > Điều khiển**, bật **Cho phép điện thoại điều khiển** rồi bấm **Thêm điện thoại**.
3. Trên điện thoại, mở ứng dụng, bấm **Laptop**, chọn tên laptop và nhập mã 6 số.

Ứng dụng trên laptop phải đang chạy. Khi có bản mới, điện thoại hiện nút **Cập nhật app**. Trang **Thiết bị** trên điện thoại hiện loa, mic của cả điện thoại và laptop. Hai phím âm lượng của điện thoại chỉnh âm lượng điện thoại, hoặc laptop khi đang mở trang điều khiển.

## EQ

- **Nhạc trong ứng dụng:** dùng được ngay.
- **Tab trình duyệt:** bật EQ web, bấm **Lấy mã kết nối** và dán vào phần tùy chọn của tiện ích, rồi bấm biểu tượng tiện ích trên mỗi tab cần EQ. Mã thay đổi mỗi lần mở ứng dụng; không chia sẻ mã này.
- **Toàn hệ thống:** cài [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) và bật cho thiết bị đầu ra bằng Device Selector.

## Quyền riêng tư

- Nhạc, cài đặt và âm thanh các tab chỉ được xử lý trên máy của bạn.
- Tiện ích cần quyền trên các trang web để chỉnh âm lượng. Nó chỉ gửi tên tab, trạng thái phát và mức âm lượng đến ứng dụng trên cùng máy.
- Điều khiển từ điện thoại mặc định tắt. Điện thoại được phép sẽ thấy mức âm lượng, tên ứng dụng đang mở, tên tab mà tiện ích quản lý và tên các loa, mic của laptop. Bấm **Thu hồi quyền** để chặn.
- Visualizer trên Android cần quyền micrô vì Android bảo vệ âm thanh đang phát bằng quyền này. Ứng dụng không ghi âm, không dùng micrô và chỉ hỏi quyền khi bạn bấm nút.
- Ứng dụng hỏi GitHub về bản mới tối đa một lần mỗi ngày, không kèm dữ liệu cá nhân.
