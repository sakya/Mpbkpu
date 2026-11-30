using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;

namespace MpbkpuLib.Settings;

/// <summary>
/// When a job runs by itself (the scheduler of the operating system, see the JobScheduler of the GUI)
/// </summary>
public class JobSchedule
{
    /// <summary>
    /// Days of the week, Monday first
    /// </summary>
    public static readonly DayOfWeek[] WeekDays =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday,
        DayOfWeek.Saturday, DayOfWeek.Sunday
    ];

    public bool Enabled { get; set; }
    /// <summary>
    /// Time of the day (local time)
    /// </summary>
    public TimeSpan Time { get; set; } = new(21, 0, 0);
    // Replace: Newtonsoft would add the saved days to the default ones
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<DayOfWeek> Days { get; set; } = WeekDays.ToList();

    /// <summary>
    /// The next run after a moment, null when there is none
    /// </summary>
    public DateTime? NextRun(DateTime after)
    {
        if (!Enabled || Days.Count == 0)
            return null;
        for (var i = 0; i <= 7; i++) {
            var run = after.Date.AddDays(i) + Time;
            if (run > after && Days.Contains(run.DayOfWeek))
                return run;
        }
        return null;
    }
}
