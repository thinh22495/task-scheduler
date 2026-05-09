using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TaskSchedulerApp.Models;

namespace TaskSchedulerApp.Services;

public class JobLogEventArgs : EventArgs
{
    public string JobId { get; }
    public string Line { get; }
    public JobLogEventArgs(string jobId, string line)
    {
        JobId = jobId;
        Line = line;
    }
}

public class JobChangedEventArgs : EventArgs
{
    public Job Job { get; }
    public JobChangedEventArgs(Job job) { Job = job; }
}

public class JobManager : IDisposable
{
    private readonly Dictionary<string, Job> _jobs = new();
    private readonly Dictionary<string, RunningProcess> _running = new();
    private readonly System.Threading.Timer _tick;
    private readonly string _logsDir;
    private readonly object _lock = new();
    private bool _disposed;

    public event EventHandler<JobChangedEventArgs>? JobChanged;
    public event EventHandler<JobLogEventArgs>? LogReceived;

    public JobManager(string logsDir)
    {
        _logsDir = logsDir;
        Directory.CreateDirectory(_logsDir);
        _tick = new System.Threading.Timer(OnTick, null, 1000, 1000);
    }

    public IReadOnlyCollection<Job> Jobs
    {
        get { lock (_lock) return _jobs.Values.ToList(); }
    }

    public void LoadJobs(IEnumerable<Job> jobs)
    {
        lock (_lock)
        {
            _jobs.Clear();
            foreach (var j in jobs)
            {
                j.Status = JobStatus.Idle;
                j.NextRun = null;
                _jobs[j.Id] = j;
            }
        }
    }

    public void AddOrUpdate(Job job)
    {
        lock (_lock)
        {
            _jobs[job.Id] = job;
        }
        RaiseChanged(job);
    }

    public void Remove(string id)
    {
        Stop(id);
        Job? removed = null;
        lock (_lock)
        {
            if (_jobs.TryGetValue(id, out removed))
                _jobs.Remove(id);
        }
        if (removed != null)
            RaiseChanged(removed);
    }

    public Job? Get(string id)
    {
        lock (_lock) return _jobs.TryGetValue(id, out var j) ? j : null;
    }

    public void Start(string id)
    {
        Job? job;
        lock (_lock)
        {
            if (!_jobs.TryGetValue(id, out job)) return;
        }
        if (!job.Enabled) return;

        var next = ComputeNextRun(job, DateTime.Now);
        job.NextRun = next;
        job.Status = next.HasValue ? JobStatus.Scheduled : JobStatus.Idle;
        RaiseChanged(job);
    }

    public void Stop(string id)
    {
        Job? job;
        RunningProcess? rp = null;
        lock (_lock)
        {
            _jobs.TryGetValue(id, out job);
            if (_running.TryGetValue(id, out rp))
                _running.Remove(id);
        }
        if (rp != null)
        {
            try { rp.Cancel(); } catch { }
        }
        if (job != null)
        {
            job.NextRun = null;
            job.Status = JobStatus.Idle;
            RaiseChanged(job);
        }
    }

    public void StopAll()
    {
        List<string> ids;
        lock (_lock) ids = _jobs.Keys.ToList();
        foreach (var id in ids) Stop(id);
    }

    public bool IsRunning(string id)
    {
        lock (_lock) return _running.ContainsKey(id);
    }

    private void OnTick(object? state)
    {
        if (_disposed) return;
        var now = DateTime.Now;
        List<Job> toRun = new();
        lock (_lock)
        {
            foreach (var job in _jobs.Values)
            {
                if (job.Status != JobStatus.Scheduled) continue;
                if (!job.NextRun.HasValue) continue;
                if (_running.ContainsKey(job.Id)) continue;
                if (job.NextRun.Value <= now)
                {
                    toRun.Add(job);
                }
            }
        }

        foreach (var job in toRun)
        {
            _ = ExecuteJobAsync(job);
        }
    }

    private async Task ExecuteJobAsync(Job job)
    {
        var cts = new CancellationTokenSource();
        var rp = new RunningProcess(cts);
        lock (_lock)
        {
            _running[job.Id] = rp;
        }

        job.Status = JobStatus.Running;
        RaiseChanged(job);

        var startedAt = DateTime.Now;
        AppendLog(job, $"=== Job '{job.Name}' started at {startedAt:yyyy-MM-dd HH:mm:ss} ===");

        JobResult result = JobResult.Failed;
        Process? process = null;

        try
        {
            var psi = BuildStartInfo(job);
            if (psi == null)
            {
                AppendLog(job, "[ERROR] Failed to build process start info (missing runtime or invalid configuration)");
                result = JobResult.Failed;
            }
            else
            {
                process = new Process { StartInfo = psi, EnableRaisingEvents = true };
                rp.Process = process;

                process.OutputDataReceived += (_, e) =>
                {
                    if (e.Data != null) AppendLog(job, e.Data);
                };
                process.ErrorDataReceived += (_, e) =>
                {
                    if (e.Data != null) AppendLog(job, "[ERR] " + e.Data);
                };

                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                int timeoutMs = job.TimeoutSeconds > 0 ? job.TimeoutSeconds * 1000 : -1;
                using var timeoutCts = new CancellationTokenSource();
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, timeoutCts.Token);

                if (timeoutMs > 0)
                    timeoutCts.CancelAfter(timeoutMs);

                bool exited;
                try
                {
                    await process.WaitForExitAsync(linked.Token);
                    exited = true;
                }
                catch (OperationCanceledException)
                {
                    exited = false;
                }

                if (!exited)
                {
                    bool wasTimeout = timeoutCts.IsCancellationRequested && !cts.IsCancellationRequested;
                    try { if (!process.HasExited) process.Kill(true); } catch { }
                    try { process.WaitForExit(2000); } catch { }
                    result = wasTimeout ? JobResult.Timeout : JobResult.Failed;
                    AppendLog(job, wasTimeout
                        ? $"[TIMEOUT] Process exceeded {job.TimeoutSeconds}s and was killed"
                        : "[STOPPED] Process was cancelled");
                }
                else
                {
                    int exitCode = process.ExitCode;
                    AppendLog(job, $"[EXIT] Code = {exitCode}");
                    result = exitCode == 0 ? JobResult.Success : JobResult.Failed;
                }
            }
        }
        catch (Exception ex)
        {
            AppendLog(job, "[EXCEPTION] " + ex.Message);
            result = JobResult.Failed;
        }
        finally
        {
            try { process?.Dispose(); } catch { }
            lock (_lock)
            {
                _running.Remove(job.Id);
            }
        }

        job.LastRun = startedAt;
        job.LastResult = result;

        AppendLog(job, $"=== Job '{job.Name}' finished: {result} ===");
        AppendLog(job, "");

        // Re-schedule
        var next = ComputeNextRun(job, DateTime.Now);
        if (next.HasValue && job.Enabled && job.ScheduleType != ScheduleType.Once)
        {
            job.NextRun = next;
            job.Status = JobStatus.Scheduled;
        }
        else if (next.HasValue && job.Enabled && job.ScheduleType == ScheduleType.Once)
        {
            // Once already executed
            job.NextRun = null;
            job.Status = JobStatus.Idle;
        }
        else
        {
            job.NextRun = null;
            job.Status = JobStatus.Idle;
        }
        RaiseChanged(job);
    }

    private ProcessStartInfo? BuildStartInfo(Job job)
    {
        var args = job.Arguments ?? string.Empty;
        var filePath = job.FilePath ?? string.Empty;
        var workDir = !string.IsNullOrWhiteSpace(job.WorkingDirectory)
            ? job.WorkingDirectory
            : (!string.IsNullOrWhiteSpace(filePath) ? (Path.GetDirectoryName(filePath) ?? "") : Environment.CurrentDirectory);

        ProcessStartInfo? psi = null;
        switch (job.Type)
        {
            case JobType.JavaScript:
            {
                var node = RuntimeDetector.FindInPath("node");
                if (node == null) { AppendLog(job, "[ERROR] node.exe not found in PATH"); return null; }
                psi = new ProcessStartInfo
                {
                    FileName = node,
                    Arguments = $"\"{filePath}\" {args}".Trim()
                };
                break;
            }
            case JobType.Python:
            {
                var python = RuntimeDetector.FindInPath("python");
                if (python == null) { AppendLog(job, "[ERROR] python.exe not found in PATH"); return null; }
                psi = new ProcessStartInfo
                {
                    FileName = python,
                    Arguments = $"\"{filePath}\" {args}".Trim()
                };
                break;
            }
            case JobType.PowerShell:
            {
                var ps = RuntimeDetector.FindInPath("powershell") ?? "powershell.exe";
                psi = new ProcessStartInfo
                {
                    FileName = ps,
                    Arguments = $"-ExecutionPolicy Bypass -NoProfile -File \"{filePath}\" {args}".Trim()
                };
                break;
            }
            case JobType.Batch:
            {
                psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c \"\"{filePath}\" {args}\"".Trim()
                };
                break;
            }
            case JobType.Executable:
            {
                psi = new ProcessStartInfo
                {
                    FileName = filePath,
                    Arguments = args
                };
                break;
            }
            case JobType.Command:
            {
                // Run via cmd.exe so user can write any command line
                psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c {filePath} {args}".Trim()
                };
                break;
            }
        }

        if (psi == null) return null;

        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;
        if (!string.IsNullOrWhiteSpace(workDir) && Directory.Exists(workDir))
            psi.WorkingDirectory = workDir;
        return psi;
    }

    public DateTime? ComputeNextRun(Job job, DateTime fromTime)
    {
        if (!job.Enabled) return null;
        switch (job.ScheduleType)
        {
            case ScheduleType.Once:
            {
                var at = job.ScheduleConfig.RunAt;
                if (!at.HasValue) return null;
                if (at.Value <= fromTime) return null;
                return at.Value;
            }
            case ScheduleType.Interval:
            {
                int min = Math.Max(1, job.ScheduleConfig.IntervalMinutes);
                return fromTime.AddMinutes(min);
            }
            case ScheduleType.Daily:
            {
                if (!TryParseTimeOfDay(job.ScheduleConfig.TimeOfDay, out var tod)) return null;
                var today = fromTime.Date.Add(tod);
                if (today > fromTime) return today;
                return today.AddDays(1);
            }
            case ScheduleType.Weekly:
            {
                if (!TryParseTimeOfDay(job.ScheduleConfig.TimeOfDay, out var tod)) return null;
                var days = job.ScheduleConfig.WeekDays;
                if (days == null || days.Count == 0) return null;
                for (int i = 0; i < 8; i++)
                {
                    var candidate = fromTime.Date.AddDays(i).Add(tod);
                    int dow = (int)candidate.DayOfWeek;
                    if (days.Contains(dow) && candidate > fromTime)
                        return candidate;
                }
                return null;
            }
        }
        return null;
    }

    private static bool TryParseTimeOfDay(string s, out TimeSpan tod)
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

    private void AppendLog(Job job, string line)
    {
        var stamped = $"[{DateTime.Now:HH:mm:ss}] {line}";
        try
        {
            var safeName = SafeFileName(job.Name);
            var path = Path.Combine(_logsDir, $"{safeName}_{DateTime.Now:yyyyMMdd}.log");
            File.AppendAllText(path, stamped + Environment.NewLine);
        }
        catch { }

        try { LogReceived?.Invoke(this, new JobLogEventArgs(job.Id, stamped)); } catch { }
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(invalid.Contains(c) ? '_' : c);
        var s = sb.ToString().Trim();
        return string.IsNullOrEmpty(s) ? "job" : s;
    }

    private void RaiseChanged(Job job)
    {
        try { JobChanged?.Invoke(this, new JobChangedEventArgs(job)); } catch { }
    }

    public void Dispose()
    {
        _disposed = true;
        try { _tick.Dispose(); } catch { }
        StopAll();
    }

    private class RunningProcess
    {
        public Process? Process;
        public CancellationTokenSource Cts;
        public RunningProcess(CancellationTokenSource cts) { Cts = cts; }
        public void Cancel()
        {
            try { Cts.Cancel(); } catch { }
            try
            {
                if (Process != null && !Process.HasExited)
                    Process.Kill(true);
            }
            catch { }
        }
    }
}
