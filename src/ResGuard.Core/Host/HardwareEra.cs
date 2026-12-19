namespace ResGuard.Core.Host;

/// <summary>Maps the GUI era selector to an inclusive hardware year range.</summary>
public static class HardwareEra
{
    public static (int? MinYear, int? MaxYear) Range(int index) => index switch
    {
        1 => (null, 2009),
        2 => (2010, 2014),
        3 => (2015, 2019),
        4 => (2020, null),
        _ => (null, null),
    };
}
