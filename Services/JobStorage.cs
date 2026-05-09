using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using TaskSchedulerApp.Models;

namespace TaskSchedulerApp.Services;

public class JobStorage
{
    private readonly string _filePath;
    private static readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public JobStorage(string filePath)
    {
        _filePath = filePath;
    }

    public List<Job> Load()
    {
        if (!File.Exists(_filePath))
            return new List<Job>();

        try
        {
            var json = File.ReadAllText(_filePath);
            if (string.IsNullOrWhiteSpace(json))
                return new List<Job>();

            var jobs = JsonSerializer.Deserialize<List<Job>>(json, _options);
            if (jobs == null) return new List<Job>();

            foreach (var j in jobs)
            {
                j.Status = JobStatus.Idle;
                j.NextRun = null;
                j.ScheduleConfig ??= new ScheduleConfig();
            }
            return jobs;
        }
        catch
        {
            return new List<Job>();
        }
    }

    public void Save(IEnumerable<Job> jobs)
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(jobs, _options);
        File.WriteAllText(_filePath, json);
    }
}
