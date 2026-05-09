Tạo một ứng dụng Windows Forms (C#, .NET 8) tên "Task Scheduler" để quản lý 
và chạy các script/chương trình theo lịch.

## Yêu cầu chính

### Giao diện
- Cửa sổ chính gồm:
  - Toolbar: Add, Edit, Delete, Start, Stop All
  - DataGridView hiển thị danh sách Jobs với các cột:
    Name | Type | Schedule | Status | Next Run | Last Run | Last Result
  - Log Panel ở dưới: hiển thị output realtime của job đang được chọn
- Double-click vào job để mở form Edit

### Loại file hỗ trợ (Job Type)
Dropdown chọn loại, mỗi loại có cách thực thi khác nhau:

| Type       | Cách chạy                                      |
|------------|------------------------------------------------|
| JavaScript | node.exe <script_path> <args>                  |
| Batch      | cmd.exe /c <script_path> <args>                |
| PowerShell | powershell.exe -File <script_path> <args>      |
| Executable | <exe_path> <args>                              |
| Python     | python.exe <script_path> <args>                |
| Command    | Chạy thẳng chuỗi command (không cần file)      |

- Với mỗi loại, tự động detect runtime (node, python, powershell) có trong PATH
- Nếu không tìm thấy runtime, hiển thị cảnh báo khi Save job

### Thông tin mỗi Job
- Name: tên hiển thị
- Type: loại file (dropdown)
- File Path / Command: đường dẫn file hoặc chuỗi lệnh (có nút Browse)
- Arguments: tham số thêm vào (optional)
- Working Directory: thư mục làm việc khi chạy (mặc định là thư mục chứa file)
- Schedule Type: Once | Interval | Daily | Weekly
  - Once: chọn DateTime cụ thể
  - Interval: mỗi X phút (nhập số phút)
  - Daily: chọn giờ:phút chạy mỗi ngày
  - Weekly: chọn các thứ trong tuần + giờ:phút
- Enabled: checkbox bật/tắt job
- Notes: ghi chú tùy ý

### Hành vi
- Nhấn Start trên job: bắt đầu lên lịch, đếm ngược Next Run realtime
- Nhấn Stop: dừng job, Status về Idle
- Nhiều job có thể chạy đồng thời
- Khi đến giờ: chạy process tương ứng với loại file
- Capture stdout + stderr của process
- Timeout: nếu process chạy quá X giây (configurable), tự kill

### Log & Output
- Mỗi lần chạy ghi log vào file: logs/<JobName>_yyyyMMdd.log
- Folder logs/ tự tạo nếu chưa có
- Log Panel ở UI hiển thị 500 dòng gần nhất của job đang chọn
- Format log: [HH:mm:ss] <nội dung>

### Lưu trữ JSON
- File: jobs.json tại thư mục app
- Tự động load khi khởi động, hiển thị toàn bộ jobs đã lưu
- Tự động save sau mỗi thao tác Add/Edit/Delete
- Không tự Start jobs khi load, giữ nguyên Status = Idle
- Cấu trúc JSON mỗi job:
{
  "Id": "guid",
  "Name": "string",
  "Type": "JavaScript|Batch|PowerShell|Executable|Python|Command",
  "FilePath": "string",
  "Arguments": "string",
  "WorkingDirectory": "string",
  "ScheduleType": "Once|Interval|Daily|Weekly",
  "ScheduleConfig": {
    "RunAt": "2025-01-01T08:00:00",   // Once, Daily
    "IntervalMinutes": 30,             // Interval
    "WeekDays": [1,3,5],              // Weekly (0=Sun)
    "TimeOfDay": "08:00"              // Daily, Weekly
  },
  "TimeoutSeconds": 60,
  "Enabled": true,
  "Notes": "string",
  "LastRun": "datetime|null",
  "LastResult": "Success|Failed|Timeout|null"
}

### Kỹ thuật
- System.Text.Json để đọc/ghi jobs.json
- System.Timers.Timer hoặc PeriodicTimer để tick mỗi giây, kiểm tra next run
- System.Diagnostics.Process để chạy script
- BeginInvoke để update UI từ background thread an toàn
- Không dùng thư viện ngoài

## Cấu trúc project
TaskSchedulerApp/
├── MainForm.cs
├── AddEditJobForm.cs
├── Models/
│   ├── Job.cs
│   └── ScheduleConfig.cs
├── Services/
│   ├── JobManager.cs     // quản lý timer, chạy process
│   ├── JobStorage.cs     // đọc/ghi jobs.json
│   └── RuntimeDetector.cs // kiểm tra node/python/... trong PATH
└── logs/

Hãy code toàn bộ các file trên với đầy đủ chức năng, không bỏ sót logic nào.
