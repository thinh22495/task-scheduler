using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using TaskSchedulerApp.Models;
using TaskSchedulerApp.Services;

namespace TaskSchedulerApp;

public class AddEditJobForm : Form
{
    private readonly Job _job;

    private TextBox _txtName = null!;
    private ComboBox _cbType = null!;
    private TextBox _txtPath = null!;
    private Button _btnBrowse = null!;
    private TextBox _txtArgs = null!;
    private TextBox _txtWorkDir = null!;
    private Button _btnBrowseWork = null!;
    private NumericUpDown _numTimeout = null!;
    private CheckBox _chkEnabled = null!;
    private TextBox _txtNotes = null!;
    private Label _lblPath = null!;

    private ComboBox _cbSchedule = null!;

    private Panel _panelOnce = null!;
    private DateTimePicker _dtOnceDate = null!;
    private DateTimePicker _dtOnceTime = null!;

    private Panel _panelInterval = null!;
    private NumericUpDown _numInterval = null!;

    private Panel _panelDaily = null!;
    private DateTimePicker _dtDailyTime = null!;

    private Panel _panelWeekly = null!;
    private CheckBox[] _chkDays = null!;
    private DateTimePicker _dtWeeklyTime = null!;

    private Button _btnOk = null!, _btnCancel = null!;

    private bool _loaded;

    public AddEditJobForm(Job job, bool isNew)
    {
        _job = job;
        Text = isNew ? "Thêm tác vụ" : "Sửa tác vụ";
        BuildUI();
        LoadFromJob();
        _loaded = true;
    }

    private static string GetExamplePath(JobType type) => type switch
    {
        JobType.JavaScript => @"C:\scripts\example.js",
        JobType.Batch => @"C:\scripts\example.bat",
        JobType.PowerShell => @"C:\scripts\example.ps1",
        JobType.Executable => @"C:\Program Files\App\app.exe",
        JobType.Python => @"C:\scripts\example.py",
        JobType.Command => "echo Xin chao && dir",
        _ => string.Empty
    };

    private static bool IsExamplePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;
        foreach (var t in Enum.GetValues<JobType>())
        {
            if (string.Equals(path, GetExamplePath(t), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void BuildUI()
    {
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(620, 600);
        AutoScroll = true;

        int y = 12;
        const int labelW = 130;
        const int leftCol = 12;
        const int valueCol = leftCol + labelW + 6;

        Label MakeLabel(string text, int yy)
        {
            var l = new Label { Text = text, Left = leftCol, Top = yy + 4, Width = labelW, TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(l);
            return l;
        }

        MakeLabel("Tên:", y);
        _txtName = new TextBox { Left = valueCol, Top = y, Width = 460 };
        Controls.Add(_txtName);
        y += 28;

        MakeLabel("Loại:", y);
        _cbType = new ComboBox { Left = valueCol, Top = y, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var t in Enum.GetValues<JobType>()) _cbType.Items.Add(new TypeItem(t));
        _cbType.SelectedIndexChanged += (_, _) => OnTypeChanged();
        Controls.Add(_cbType);
        y += 28;

        _lblPath = MakeLabel("Đường dẫn:", y);
        _txtPath = new TextBox { Left = valueCol, Top = y, Width = 380 };
        _btnBrowse = new Button { Text = "Chọn…", Left = valueCol + 384, Top = y - 1, Width = 76 };
        _btnBrowse.Click += (_, _) => Browse();
        Controls.Add(_txtPath);
        Controls.Add(_btnBrowse);
        y += 28;

        MakeLabel("Tham số:", y);
        _txtArgs = new TextBox { Left = valueCol, Top = y, Width = 460 };
        Controls.Add(_txtArgs);
        y += 28;

        MakeLabel("Thư mục làm việc:", y);
        _txtWorkDir = new TextBox { Left = valueCol, Top = y, Width = 380 };
        _btnBrowseWork = new Button { Text = "Chọn…", Left = valueCol + 384, Top = y - 1, Width = 76 };
        _btnBrowseWork.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog();
            if (!string.IsNullOrWhiteSpace(_txtWorkDir.Text) && Directory.Exists(_txtWorkDir.Text))
                fbd.SelectedPath = _txtWorkDir.Text;
            if (fbd.ShowDialog(this) == DialogResult.OK)
                _txtWorkDir.Text = fbd.SelectedPath;
        };
        Controls.Add(_txtWorkDir);
        Controls.Add(_btnBrowseWork);
        y += 28;

        MakeLabel("Thời gian chờ (giây):", y);
        _numTimeout = new NumericUpDown { Left = valueCol, Top = y, Width = 100, Minimum = 0, Maximum = 86400, Value = 60 };
        Controls.Add(_numTimeout);
        var lblTimeoutNote = new Label
        {
            Text = "(0 = không giới hạn)",
            Left = valueCol + 110,
            Top = y + 4,
            Width = 200,
            ForeColor = Color.Gray
        };
        Controls.Add(lblTimeoutNote);
        y += 28;

        MakeLabel("Bật:", y);
        _chkEnabled = new CheckBox { Left = valueCol, Top = y, Width = 100, Text = "" };
        Controls.Add(_chkEnabled);
        y += 28;

        MakeLabel("Loại lịch:", y);
        _cbSchedule = new ComboBox { Left = valueCol, Top = y, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var s in Enum.GetValues<ScheduleType>())
            _cbSchedule.Items.Add(new ScheduleItem(s));
        _cbSchedule.SelectedIndexChanged += (_, _) => OnScheduleChanged();
        Controls.Add(_cbSchedule);
        y += 28;

        // Schedule sub-panels
        var scheduleHost = new Panel
        {
            Left = leftCol,
            Top = y,
            Width = ClientSize.Width - leftCol - 12,
            Height = 90,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(scheduleHost);

        _panelOnce = new Panel { Dock = DockStyle.Fill };
        _panelInterval = new Panel { Dock = DockStyle.Fill };
        _panelDaily = new Panel { Dock = DockStyle.Fill };
        _panelWeekly = new Panel { Dock = DockStyle.Fill };

        // Once
        var lOnce = new Label { Text = "Chạy lúc:", Left = 8, Top = 12, Width = 80 };
        _dtOnceDate = new DateTimePicker { Left = 90, Top = 8, Width = 130, Format = DateTimePickerFormat.Short };
        _dtOnceTime = new DateTimePicker { Left = 226, Top = 8, Width = 100, Format = DateTimePickerFormat.Time, ShowUpDown = true };
        _panelOnce.Controls.Add(lOnce);
        _panelOnce.Controls.Add(_dtOnceDate);
        _panelOnce.Controls.Add(_dtOnceTime);

        // Interval
        var lInt = new Label { Text = "Mỗi", Left = 8, Top = 12, Width = 40 };
        _numInterval = new NumericUpDown { Left = 50, Top = 8, Width = 80, Minimum = 1, Maximum = 100000, Value = 30 };
        var lIntMin = new Label { Text = "phút", Left = 135, Top = 12, Width = 60 };
        _panelInterval.Controls.Add(lInt);
        _panelInterval.Controls.Add(_numInterval);
        _panelInterval.Controls.Add(lIntMin);

        // Daily
        var lDaily = new Label { Text = "Giờ chạy:", Left = 8, Top = 12, Width = 90 };
        _dtDailyTime = new DateTimePicker { Left = 100, Top = 8, Width = 100, Format = DateTimePickerFormat.Time, ShowUpDown = true };
        _panelDaily.Controls.Add(lDaily);
        _panelDaily.Controls.Add(_dtDailyTime);

        // Weekly
        string[] dayNames = { "CN", "T2", "T3", "T4", "T5", "T6", "T7" };
        _chkDays = new CheckBox[7];
        for (int i = 0; i < 7; i++)
        {
            _chkDays[i] = new CheckBox { Text = dayNames[i], Left = 8 + i * 60, Top = 8, Width = 56 };
            _panelWeekly.Controls.Add(_chkDays[i]);
        }
        var lWeeklyTime = new Label { Text = "Giờ:", Left = 8, Top = 40, Width = 50 };
        _dtWeeklyTime = new DateTimePicker { Left = 60, Top = 36, Width = 100, Format = DateTimePickerFormat.Time, ShowUpDown = true };
        _panelWeekly.Controls.Add(lWeeklyTime);
        _panelWeekly.Controls.Add(_dtWeeklyTime);

        scheduleHost.Controls.Add(_panelOnce);
        scheduleHost.Controls.Add(_panelInterval);
        scheduleHost.Controls.Add(_panelDaily);
        scheduleHost.Controls.Add(_panelWeekly);
        _panelOnce.Visible = _panelInterval.Visible = _panelDaily.Visible = _panelWeekly.Visible = false;

        y += scheduleHost.Height + 6;

        MakeLabel("Ghi chú:", y);
        _txtNotes = new TextBox { Left = valueCol, Top = y, Width = 460, Multiline = true, Height = 70, ScrollBars = ScrollBars.Vertical };
        Controls.Add(_txtNotes);
        y += 80;

        _btnOk = new Button { Text = "Lưu", Left = ClientSize.Width - 180, Top = y, Width = 80, DialogResult = DialogResult.None };
        _btnCancel = new Button { Text = "Huỷ", Left = ClientSize.Width - 92, Top = y, Width = 80, DialogResult = DialogResult.Cancel };
        _btnOk.Click += (_, _) => OnOk();
        Controls.Add(_btnOk);
        Controls.Add(_btnCancel);

        AcceptButton = _btnOk;
        CancelButton = _btnCancel;

        ClientSize = new Size(620, y + 40);
    }

    private JobType SelectedType => ((TypeItem)_cbType.SelectedItem!).Value;
    private ScheduleType SelectedSchedule => ((ScheduleItem)_cbSchedule.SelectedItem!).Value;

    private void Browse()
    {
        var type = SelectedType;
        if (type == JobType.Command)
        {
            MessageBox.Show(this, "Loại 'Command' không cần chọn file. Hãy nhập trực tiếp lệnh vào ô.",
                "Thông tin", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var ofd = new OpenFileDialog();
        ofd.Filter = type switch
        {
            JobType.JavaScript => "JavaScript (*.js;*.mjs;*.cjs)|*.js;*.mjs;*.cjs|Tất cả (*.*)|*.*",
            JobType.Batch => "Batch (*.bat;*.cmd)|*.bat;*.cmd|Tất cả (*.*)|*.*",
            JobType.PowerShell => "PowerShell (*.ps1)|*.ps1|Tất cả (*.*)|*.*",
            JobType.Python => "Python (*.py;*.pyw)|*.py;*.pyw|Tất cả (*.*)|*.*",
            JobType.Executable => "Tệp thực thi (*.exe)|*.exe|Tất cả (*.*)|*.*",
            _ => "Tất cả (*.*)|*.*"
        };
        if (!string.IsNullOrWhiteSpace(_txtPath.Text))
        {
            try
            {
                var dir = Path.GetDirectoryName(_txtPath.Text);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    ofd.InitialDirectory = dir;
                ofd.FileName = Path.GetFileName(_txtPath.Text);
            }
            catch { }
        }
        if (ofd.ShowDialog(this) == DialogResult.OK)
        {
            _txtPath.Text = ofd.FileName;
            if (string.IsNullOrWhiteSpace(_txtWorkDir.Text))
                _txtWorkDir.Text = Path.GetDirectoryName(ofd.FileName) ?? "";
        }
    }

    private void OnTypeChanged()
    {
        if (_cbType.SelectedItem is not TypeItem item) return;
        var type = item.Value;
        if (type == JobType.Command)
        {
            _lblPath.Text = "Lệnh:";
            _btnBrowse.Enabled = false;
        }
        else
        {
            _lblPath.Text = "Đường dẫn:";
            _btnBrowse.Enabled = true;
        }

        // Auto-fill ví dụ vào ô đường dẫn nếu trống hoặc đang là ví dụ của loại khác
        if (_loaded && IsExamplePath(_txtPath.Text))
        {
            _txtPath.Text = GetExamplePath(type);
        }
    }

    private void OnScheduleChanged()
    {
        if (_cbSchedule.SelectedItem is not ScheduleItem item) return;
        var st = item.Value;
        _panelOnce.Visible = st == ScheduleType.Once;
        _panelInterval.Visible = st == ScheduleType.Interval;
        _panelDaily.Visible = st == ScheduleType.Daily;
        _panelWeekly.Visible = st == ScheduleType.Weekly;
    }

    private void LoadFromJob()
    {
        _txtName.Text = _job.Name;
        SelectType(_job.Type);
        _txtPath.Text = string.IsNullOrEmpty(_job.FilePath) ? GetExamplePath(_job.Type) : _job.FilePath;
        _txtArgs.Text = _job.Arguments;
        _txtWorkDir.Text = _job.WorkingDirectory;
        _numTimeout.Value = Math.Max(0, Math.Min(_numTimeout.Maximum, _job.TimeoutSeconds));
        _chkEnabled.Checked = _job.Enabled;
        _txtNotes.Text = _job.Notes;
        SelectSchedule(_job.ScheduleType);

        // Schedule values
        var cfg = _job.ScheduleConfig ?? new ScheduleConfig();
        var runAt = cfg.RunAt ?? DateTime.Now.AddMinutes(5);
        _dtOnceDate.Value = runAt.Date;
        _dtOnceTime.Value = DateTime.Today.Add(runAt.TimeOfDay);

        _numInterval.Value = Math.Max(1, Math.Min((int)_numInterval.Maximum, cfg.IntervalMinutes <= 0 ? 30 : cfg.IntervalMinutes));

        if (TryParseTime(cfg.TimeOfDay, out var tod))
        {
            _dtDailyTime.Value = DateTime.Today.Add(tod);
            _dtWeeklyTime.Value = DateTime.Today.Add(tod);
        }
        else
        {
            _dtDailyTime.Value = DateTime.Today.AddHours(8);
            _dtWeeklyTime.Value = DateTime.Today.AddHours(8);
        }

        for (int i = 0; i < 7; i++)
            _chkDays[i].Checked = cfg.WeekDays?.Contains(i) == true;

        OnTypeChanged();
        OnScheduleChanged();
    }

    private static bool TryParseTime(string s, out TimeSpan tod)
    {
        tod = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(s)) return false;
        if (TimeSpan.TryParse(s, out tod)) return true;
        var parts = s.Split(':');
        if (parts.Length >= 2 && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m))
        {
            if (h is >= 0 and < 24 && m is >= 0 and < 60)
            {
                tod = new TimeSpan(h, m, 0);
                return true;
            }
        }
        return false;
    }

    private void OnOk()
    {
        // Validate
        var name = _txtName.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            MessageBox.Show(this, "Vui lòng nhập tên tác vụ.", "Thiếu thông tin",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var type = SelectedType;
        var path = _txtPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            MessageBox.Show(this,
                type == JobType.Command ? "Vui lòng nhập lệnh." : "Vui lòng nhập đường dẫn file.",
                "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (type != JobType.Command && !File.Exists(path))
        {
            var r = MessageBox.Show(this, $"File '{path}' không tồn tại. Vẫn lưu?",
                "Không tìm thấy file", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r != DialogResult.Yes) return;
        }

        // Runtime check
        if (!RuntimeDetector.IsRuntimeAvailable(type, out var rt))
        {
            var r = MessageBox.Show(this,
                $"Không tìm thấy '{rt}' trong PATH. Tác vụ có thể không chạy được. Vẫn lưu?",
                "Thiếu runtime", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r != DialogResult.Yes) return;
        }

        var st = SelectedSchedule;
        var cfg = new ScheduleConfig();
        switch (st)
        {
            case ScheduleType.Once:
            {
                var dt = _dtOnceDate.Value.Date.Add(_dtOnceTime.Value.TimeOfDay);
                if (dt <= DateTime.Now)
                {
                    var r = MessageBox.Show(this, "Thời điểm đã chọn ở quá khứ. Vẫn lưu?",
                        "Thời gian quá khứ", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes) return;
                }
                cfg.RunAt = dt;
                break;
            }
            case ScheduleType.Interval:
            {
                cfg.IntervalMinutes = (int)_numInterval.Value;
                break;
            }
            case ScheduleType.Daily:
            {
                cfg.TimeOfDay = _dtDailyTime.Value.ToString("HH:mm");
                break;
            }
            case ScheduleType.Weekly:
            {
                cfg.TimeOfDay = _dtWeeklyTime.Value.ToString("HH:mm");
                cfg.WeekDays = new List<int>();
                for (int i = 0; i < 7; i++)
                    if (_chkDays[i].Checked) cfg.WeekDays.Add(i);
                if (cfg.WeekDays.Count == 0)
                {
                    MessageBox.Show(this, "Hãy chọn ít nhất một ngày trong tuần.", "Thiếu thông tin",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                break;
            }
        }

        _job.Name = name;
        _job.Type = type;
        _job.FilePath = path;
        _job.Arguments = _txtArgs.Text;
        _job.WorkingDirectory = _txtWorkDir.Text;
        _job.TimeoutSeconds = (int)_numTimeout.Value;
        _job.Enabled = _chkEnabled.Checked;
        _job.Notes = _txtNotes.Text;
        _job.ScheduleType = st;
        _job.ScheduleConfig = cfg;

        DialogResult = DialogResult.OK;
        Close();
    }

    private void SelectType(JobType t)
    {
        for (int i = 0; i < _cbType.Items.Count; i++)
            if (_cbType.Items[i] is TypeItem it && it.Value == t) { _cbType.SelectedIndex = i; return; }
        if (_cbType.Items.Count > 0) _cbType.SelectedIndex = 0;
    }

    private void SelectSchedule(ScheduleType s)
    {
        for (int i = 0; i < _cbSchedule.Items.Count; i++)
            if (_cbSchedule.Items[i] is ScheduleItem it && it.Value == s) { _cbSchedule.SelectedIndex = i; return; }
        if (_cbSchedule.Items.Count > 0) _cbSchedule.SelectedIndex = 0;
    }

    private sealed class TypeItem
    {
        public JobType Value { get; }
        public TypeItem(JobType v) { Value = v; }
        public override string ToString() => Value switch
        {
            JobType.JavaScript => "JavaScript (Node.js)",
            JobType.Batch => "Batch (.bat/.cmd)",
            JobType.PowerShell => "PowerShell (.ps1)",
            JobType.Executable => "Tệp thực thi (.exe)",
            JobType.Python => "Python",
            JobType.Command => "Lệnh (Command)",
            _ => Value.ToString()
        };
    }

    private sealed class ScheduleItem
    {
        public ScheduleType Value { get; }
        public ScheduleItem(ScheduleType v) { Value = v; }
        public override string ToString() => Value switch
        {
            ScheduleType.Once => "Một lần",
            ScheduleType.Interval => "Theo chu kỳ",
            ScheduleType.Daily => "Hằng ngày",
            ScheduleType.Weekly => "Hằng tuần",
            _ => Value.ToString()
        };
    }
}
