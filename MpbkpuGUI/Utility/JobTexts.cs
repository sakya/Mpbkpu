using System;
using System.Globalization;
using System.Linq;

namespace MpbkpuGUI.Utility;

/// <summary>
/// Texts of the jobs in the language of the GUI
/// </summary>
public static class JobTexts
{
    /// <summary>
    /// "source → destination", with the number of the other destinations
    /// </summary>
    public static string GetPathsText(this Job job)
    {
        var res = $"{job.Source?.FullPath}  →  {job.Destination?.FullPath}";
        if (job.Destinations.Count > 1)
            res += $"  {string.Format(Localizer.Localizer.Instance["MoreDestinationsCount"], job.Destinations.Count - 1)}";
        return res;
    }

    /// <summary>
    /// "Every day 21:00", "Mon, Wed, Fri 21:00"
    /// </summary>
    public static string Describe(this JobSchedule schedule, CultureInfo culture)
    {
        var time = DateTime.Today.Add(schedule.Time).ToString("t", culture);
        if (schedule.Days.Count == 7)
            return $"{Localizer.Localizer.Instance["EveryDay"]} {time}";
        var days = JobSchedule.WeekDays.Where(schedule.Days.Contains).Select(d => culture.DateTimeFormat.GetAbbreviatedDayName(d));
        return $"{string.Join(", ", days)} {time}";
    }
}
