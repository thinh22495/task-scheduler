using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using TaskSchedulerApp.Models;
using TaskSchedulerApp.Services;

namespace TaskSchedulerApp;

public class MainForm : Form
{
    private readonly JobManager _manager;
    private readonly JobStorage _storage;
    private readonly string _jobsFile;
    private readonly string _logsDir;

    private ToolStrip _toolbar = null!;
    private ToolStripButton _btnAdd = null!, _btnEdit = null!, _btnDelete = null!, _btnStart = null!, _btnStop = null!, _btnStopAll = null!;
    private DataGridView _grid = null!;
    private TextBox _logBox = null!;
    private SplitContainer _split = null!;
    private System.Windows.Forms.Timer _uiTimer = null!;
    private Label _logHeader = null!;

    private readonly Dictionary<string, LinkedList<string>> _logBuffers = new();
    private const int MaxLogLines = 500;

    public MainForm()
    {
        var baseDir = AppContext.BaseDirectory;
        _jobsFile = Path.Combine(baseDir, "jobs.json");
        _logsDir = Path.Combine(baseDir, "logs");
        _storage = new JobStorage(_jobsFile);
        _manager = new JobManager(_logsDir);

        BuildUI();

        _manager.JobChanged += OnJobChanged;
        _manager.LogReceived += OnLogReceived;

        var jobs = _storage.Load();
        _manager.LoadJobs(jobs);
        RefreshGrid();

        FormClosing += (_, _) =>
        {
            _manager.StopAll();
            _manager.Dispose();
        };
    }

    private void BuildUI()
    {
        Text = "Trình lập lịch tác vụ";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1100, 650);
        MinimumSize = new Size(900, 500);

        _toolbar = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, ImageScalingSize = new Size(20, 20) };
        _btnAdd = new ToolStripButton("Thêm") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _btnEdit = new ToolStripButton("Sửa") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _btnDelete = new ToolStripButton("Xoá") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _btnStart = new ToolStripButton("Bắt đầu") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _btnStop = new ToolStripButton("Dừng") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _btnStopAll = new ToolStripButton("Dừng tất cả") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _toolbar.Items.AddRange(new ToolStripItem[]
        {
            _btnAdd, _btnEdit, _btnDelete,
            new ToolStripSeparator(),
            _btnStart, _btnStop, _btnStopAll
        });

        _btnAdd.Click += (_, _) => AddJob();
        _btnEdit.Click += (_, _) => EditSelected();
        _btnDelete.Click += (_, _) => DeleteSelected();
        _btnStart.Click += (_, _) => StartSelected();
        _btnStop.Click += (_, _) => StopSelected();
        _btnStopAll.Click += (_, _) => _manager.StopAll();

        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterDistance = 380,
            FixedPanel = FixedPanel.Panel2
        };

        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            BackgroundColor = SystemColors.Window
        };
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "Tên", FillWeight = 18 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Type", HeaderText = "Loại", FillWeight = 10 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Schedule", HeaderText = "Lịch chạy", FillWeight = 18 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Trạng thái", FillWeight = 12 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "NextRun", HeaderText = "Lần chạy kế", FillWeight = 16 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LastRun", HeaderText = "Lần chạy gần nhất", FillWeight = 14 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LastResult", HeaderText = "Kết quả gần nhất", FillWeight = 12 });

        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0) EditSelected();
        };
        _grid.SelectionChanged += (_, _) => RefreshLogPanel();

        var logPanel = new Panel { Dock = DockStyle.Fill };
        _logHeader = new Label
        {
            Dock = DockStyle.Top,
            Text = "Nhật ký: (chưa chọn tác vụ)",
            Padding = new Padding(6, 6, 6, 4),
            Font = new Font(Font, FontStyle.Bold),
            Height = 28
        };
        _logBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font(FontFamily.GenericMonospace, 9f),
            BackColor = Color.Black,
            ForeColor = Color.LightGray
        };
        logPanel.Controls.Add(_logBox);
        logPanel.Controls.Add(_logHeader);

        _split.Panel1.Controls.Add(_grid);
        _split.Panel2.Controls.Add(logPanel);

        Controls.Add(_split);
        Controls.Add(_toolbar);

        _uiTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _uiTimer.Tick += (_, _) => UpdateGridDynamicColumns();
        _uiTimer.Start();
    }

    private Job? GetSelectedJob()
    {
        if (_grid.SelectedRows.Count == 0) return null;
        var row = _grid.SelectedRows[0];
        if (row.Tag is string id) return _manager.Get(id);
        return null;
    }

    private void AddJob()
    {
        var job = new Job { Name = "Tác vụ mới" };
        using var dlg = new AddEditJobForm(job, isNew: true);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _manager.AddOrUpdate(job);
            SaveStorage();
            RefreshGrid();
            SelectJob(job.Id);
        }
    }

    private void EditSelected()
    {
        var job = GetSelectedJob();
        if (job == null) return;
        using var dlg = new AddEditJobForm(job, isNew: false);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _manager.AddOrUpdate(job);
            // If scheduled, recompute next run
            if (job.Status == JobStatus.Scheduled)
            {
                job.NextRun = _manager.ComputeNextRun(job, DateTime.Now);
                if (!job.NextRun.HasValue) job.Status = JobStatus.Idle;
            }
            SaveStorage();
            RefreshGrid();
            SelectJob(job.Id);
        }
    }

    private void DeleteSelected()
    {
        var job = GetSelectedJob();
        if (job == null) return;
        var r = MessageBox.Show(this, $"Xoá tác vụ '{job.Name}'?", "Xác nhận xoá",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (r != DialogResult.Yes) return;
        _manager.Remove(job.Id);
        SaveStorage();
        RefreshGrid();
    }

    private void StartSelected()
    {
        var job = GetSelectedJob();
        if (job == null) return;
        if (!job.Enabled)
        {
            MessageBox.Show(this, "Tác vụ đang bị tắt. Vui lòng bật trước khi chạy.", "Không thể bắt đầu",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _manager.Start(job.Id);
        if (job.Status == JobStatus.Idle && !job.NextRun.HasValue)
        {
            MessageBox.Show(this, "Không tính được thời điểm chạy kế tiếp. Hãy kiểm tra lại lịch.", "Không có lịch hợp lệ",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void StopSelected()
    {
        var job = GetSelectedJob();
        if (job == null) return;
        _manager.Stop(job.Id);
    }

    private void SaveStorage()
    {
        try
        {
            _storage.Save(_manager.Jobs);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Lưu jobs.json thất bại: " + ex.Message, "Lỗi lưu",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RefreshGrid()
    {
        var selectedId = (_grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as string : null);
        _grid.SuspendLayout();
        _grid.Rows.Clear();

        foreach (var j in _manager.Jobs.OrderBy(x => x.Name))
        {
            int idx = _grid.Rows.Add();
            var row = _grid.Rows[idx];
            row.Tag = j.Id;
            FillRow(row, j);
        }

        _grid.ResumeLayout();

        if (selectedId != null)
            SelectJob(selectedId);
    }

    private void SelectJob(string id)
    {
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Tag is string s && s == id)
            {
                row.Selected = true;
                if (row.Index >= 0) _grid.CurrentCell = row.Cells[0];
                break;
            }
        }
        RefreshLogPanel();
    }

    private void FillRow(DataGridViewRow row, Job j)
    {
        row.Cells["Name"].Value = j.Name + (j.Enabled ? "" : " (đã tắt)");
        row.Cells["Type"].Value = j.Type.ToString();
        row.Cells["Schedule"].Value = DescribeSchedule(j);
        row.Cells["Status"].Value = LocalizeStatus(j.Status);
        row.Cells["NextRun"].Value = FormatNextRun(j);
        row.Cells["LastRun"].Value = j.LastRun.HasValue ? j.LastRun.Value.ToString("yyyy-MM-dd HH:mm:ss") : "-";
        row.Cells["LastResult"].Value = LocalizeResult(j.LastResult);

        var statusCell = row.Cells["Status"];
        statusCell.Style.ForeColor = j.Status switch
        {
            JobStatus.Running => Color.DarkGreen,
            JobStatus.Scheduled => Color.DarkBlue,
            _ => Color.Black
        };

        var resultCell = row.Cells["LastResult"];
        resultCell.Style.ForeColor = j.LastResult switch
        {
            JobResult.Success => Color.DarkGreen,
            JobResult.Failed => Color.DarkRed,
            JobResult.Timeout => Color.DarkOrange,
            _ => Color.Black
        };
    }

    private static string DescribeSchedule(Job j)
    {
        return j.ScheduleType switch
        {
            ScheduleType.Once => "Một lần @ " + (j.ScheduleConfig.RunAt?.ToString("yyyy-MM-dd HH:mm") ?? "?"),
            ScheduleType.Interval => $"Mỗi {Math.Max(1, j.ScheduleConfig.IntervalMinutes)} phút",
            ScheduleType.Daily => "Hằng ngày " + j.ScheduleConfig.TimeOfDay,
            ScheduleType.Weekly => "Hằng tuần " + FormatWeekDays(j.ScheduleConfig.WeekDays) + " " + j.ScheduleConfig.TimeOfDay,
            _ => "?"
        };
    }

    private static string FormatWeekDays(List<int> days)
    {
        if (days == null || days.Count == 0) return "(chưa chọn)";
        string[] names = { "CN", "T2", "T3", "T4", "T5", "T6", "T7" };
        return string.Join(",", days.Where(d => d is >= 0 and <= 6).Select(d => names[d]));
    }

    private static string LocalizeStatus(JobStatus s) => s switch
    {
        JobStatus.Idle => "Chờ",
        JobStatus.Scheduled => "Đã lên lịch",
        JobStatus.Running => "Đang chạy",
        JobStatus.Stopped => "Đã dừng",
        _ => s.ToString()
    };

    private static string LocalizeResult(JobResult? r) => r switch
    {
        JobResult.Success => "Thành công",
        JobResult.Failed => "Thất bại",
        JobResult.Timeout => "Quá giờ",
        _ => "-"
    };

    private static string FormatNextRun(Job j)
    {
        if (!j.NextRun.HasValue) return "-";
        var diff = j.NextRun.Value - DateTime.Now;
        if (diff.TotalSeconds <= 0) return j.NextRun.Value.ToString("yyyy-MM-dd HH:mm:ss");
        string countdown;
        if (diff.TotalDays >= 1)
            countdown = $"{(int)diff.TotalDays}n {diff.Hours:D2}:{diff.Minutes:D2}:{diff.Seconds:D2}";
        else
            countdown = $"{(int)diff.TotalHours:D2}:{diff.Minutes:D2}:{diff.Seconds:D2}";
        return j.NextRun.Value.ToString("yyyy-MM-dd HH:mm:ss") + " (còn " + countdown + ")";
    }

    private void UpdateGridDynamicColumns()
    {
        // Only refresh NextRun cell to avoid full redraw
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Tag is not string id) continue;
            var j = _manager.Get(id);
            if (j == null) continue;
            row.Cells["NextRun"].Value = FormatNextRun(j);
            row.Cells["Status"].Value = LocalizeStatus(j.Status);
        }
    }

    private void OnJobChanged(object? sender, JobChangedEventArgs e)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => OnJobChanged(sender, e)));
            return;
        }
        // Find row, update if present, else refresh
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Tag is string id && id == e.Job.Id)
            {
                FillRow(row, e.Job);
                return;
            }
        }
        RefreshGrid();
    }

    private void OnLogReceived(object? sender, JobLogEventArgs e)
    {
        if (IsDisposed) return;
        // Append to buffer
        LinkedList<string>? buf;
        lock (_logBuffers)
        {
            if (!_logBuffers.TryGetValue(e.JobId, out buf))
            {
                buf = new LinkedList<string>();
                _logBuffers[e.JobId] = buf;
            }
            buf.AddLast(e.Line);
            while (buf.Count > MaxLogLines) buf.RemoveFirst();
        }

        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => AppendIfSelected(e.JobId, e.Line)));
        }
        else
        {
            AppendIfSelected(e.JobId, e.Line);
        }
    }

    private void AppendIfSelected(string jobId, string line)
    {
        var sel = GetSelectedJob();
        if (sel != null && sel.Id == jobId)
        {
            _logBox.AppendText(line + Environment.NewLine);
            // Keep within 500 lines visually
            if (_logBox.Lines.Length > MaxLogLines + 50)
            {
                var keep = _logBox.Lines.Skip(_logBox.Lines.Length - MaxLogLines).ToArray();
                _logBox.Lines = keep;
                _logBox.SelectionStart = _logBox.TextLength;
                _logBox.ScrollToCaret();
            }
        }
    }

    private void RefreshLogPanel()
    {
        var job = GetSelectedJob();
        if (job == null)
        {
            _logHeader.Text = "Nhật ký: (chưa chọn tác vụ)";
            _logBox.Clear();
            return;
        }
        _logHeader.Text = $"Nhật ký: {job.Name}";
        LinkedList<string>? buf;
        lock (_logBuffers)
        {
            _logBuffers.TryGetValue(job.Id, out buf);
        }
        if (buf == null || buf.Count == 0)
        {
            _logBox.Clear();
            return;
        }
        _logBox.Lines = buf.ToArray();
        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.ScrollToCaret();
    }
}
