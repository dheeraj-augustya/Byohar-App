using System.Globalization;
using Byohar.Domain.Entities.Invitations;

namespace Byohar.Application.Features.Invitations;

/// <summary>Dates and times as printed on cards. Hindi keeps ordinary digits: "शनिवार, 6 फ़रवरी 2027", "शाम 7:00 बजे".</summary>
public static class CardDates
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-IN");

    // Our own words, so cards read the same whatever language data the server has.
    private static readonly string[] Weekdays = ["रविवार", "सोमवार", "मंगलवार", "बुधवार", "गुरुवार", "शुक्रवार", "शनिवार"];
    private static readonly string[] Months =
        ["जनवरी", "फ़रवरी", "मार्च", "अप्रैल", "मई", "जून", "जुलाई", "अगस्त", "सितंबर", "अक्टूबर", "नवंबर", "दिसंबर"];
    private static readonly string[] ShortMonths =
        ["जन.", "फ़र.", "मार्च", "अप्रैल", "मई", "जून", "जुलाई", "अग.", "सित.", "अक्टू.", "नव.", "दिस."];

    public static string Weekday(DateTime day, CardLanguage language) =>
        language == CardLanguage.Hindi ? Weekdays[(int)day.DayOfWeek] : day.ToString("dddd", English);

    public static string Month(DateTime day, CardLanguage language) =>
        language == CardLanguage.Hindi ? Months[day.Month - 1] : day.ToString("MMMM", English);

    public static string MonthShort(DateTime day, CardLanguage language) =>
        language == CardLanguage.Hindi ? ShortMonths[day.Month - 1] : day.ToString("MMM", English);

    public static string Full(DateTime day, CardLanguage language) =>
        $"{Weekday(day, language)}, {day.Day} {Month(day, language)} {day.Year}";

    public static string Time(TimeOnly time, CardLanguage language)
    {
        if (language != CardLanguage.Hindi) return time.ToString("h:mm tt", CultureInfo.InvariantCulture);
        var part = time.Hour switch
        {
            >= 4 and <= 11 => "सुबह",
            >= 12 and <= 15 => "दोपहर",
            >= 16 and <= 19 => "शाम",
            _ => "रात",
        };
        return $"{part} {time.ToString("h:mm", CultureInfo.InvariantCulture)} बजे";
    }
}
