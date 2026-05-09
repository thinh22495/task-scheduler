using System;
using System.Collections.Generic;

namespace TaskSchedulerApp.Models;

public class ScheduleConfig
{
    public DateTime? RunAt { get; set; }

    public int IntervalMinutes { get; set; }

    public List<int> WeekDays { get; set; } = new();

    public string TimeOfDay { get; set; } = "08:00";
}
