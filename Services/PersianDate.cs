using System;
using System.Globalization;

namespace VoiceDiary.Services;

public static class PersianDate
{
    private static readonly PersianCalendar Calendar = new();

    private static readonly string[] Months =
    {
        "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور",
        "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند",
    };

    // اندیس = (int)DayOfWeek ؛ یکشنبه = 0
    private static readonly string[] Weekdays =
        { "یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنجشنبه", "جمعه", "شنبه" };

    public static string Format(DateTime dt) => AppSettings.Options.Gregorian
        ? dt.ToString("dddd, dd MMMM yyyy",CultureInfo.InvariantCulture) + " ساعت " + dt.ToString("HH:mm",CultureInfo.InvariantCulture)
        :
        $"{Weekdays[(int)dt.DayOfWeek]} {Calendar.GetDayOfMonth(dt)} {Months[Calendar.GetMonth(dt) - 1]} " +
        $"{Calendar.GetYear(dt)} ساعت {dt.ToString("HH:mm", CultureInfo.InvariantCulture)}";
}
