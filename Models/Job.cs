using System;
using System.Text.Json.Serialization;

namespace TaskSchedulerApp.Models;

public enum JobType
{
    JavaScript,
    Batch,
    PowerShell,
    Executable,
    Python,
    Command
}

public enum ScheduleType
{
    Once,
    Interval,
    Daily,
    Weekly
}

public enum JobResult
{
    Success,
    Failed,
    Timeout
}

public enum JobStatus
{
    Idle,
    Scheduled,
    Running,
    Stopped
}

public class Job
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    public string Name { get; set; } = string.Empty;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public JobType Type { get; set; } = JobType.Batch;

    public string FilePath { get; set; } = string.Empty;

    public string Arguments { get; set; } = string.Empty;

    public string WorkingDirectory { get; set; } = string.Empty;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ScheduleType ScheduleType { get; set; } = ScheduleType.Once;

    public ScheduleConfig ScheduleConfig { get; set; } = new();

    public int TimeoutSeconds { get; set; } = 60;

    public bool Enabled { get; set; } = true;

    public string Notes { get; set; } = string.Empty;

    public DateTime? LastRun { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public JobResult? LastResult { get; set; }

    [JsonIgnore]
    public JobStatus Status { get; set; } = JobStatus.Idle;

    [JsonIgnore]
    public DateTime? NextRun { get; set; }
}
