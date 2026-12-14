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

    private static readonly string[] EnglishMonths = "Farvardin Ordibehesht Khordad Tir Mordad Shahrivar Mehr Aban Azar Dey Bahman Esfand".Split();
    private static readonly string[] GregorianMonths = "ژانویه فوریه مارس آوریل مه ژوئن ژوئیه اوت سپتامبر اکتبر نوامبر دسامبر".Split();
    public static string MonthYear(DateTime dt)
    {
        if (AppSettings.Options.Gregorian)
            return AppSettings.UseEnglish ? dt.ToString("MMMM yyyy",CultureInfo.InvariantCulture) : $"{GregorianMonths[dt.Month-1]} {dt.Year}";
        var months = AppSettings.UseEnglish ? EnglishMonths : Months;
        return $"{months[Calendar.GetMonth(dt)-1]} {Calendar.GetYear(dt)}";
    }

    public static string Date(DateTime dt)
    {
        var day = AppSettings.Options.Gregorian ? dt.Day : Calendar.GetDayOfMonth(dt);
        var weekday = AppSettings.UseEnglish ? dt.DayOfWeek + "," : Weekdays[(int)dt.DayOfWeek];
        return $"{weekday} {day} {MonthYear(dt)}";
    }

    public static string Format(DateTime dt) => Date(dt) + (AppSettings.UseEnglish ? " at " : " ساعت ") +
        dt.ToString("HH:mm",CultureInfo.InvariantCulture);
}
