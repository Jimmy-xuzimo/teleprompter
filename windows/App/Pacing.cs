using System.Text;

namespace Teleprompter;

public static class Pacing
{
    public static int CountUnits(string text)
    {
        var count = 0;
        var inWord = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF
                or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x323AF
                or >= 0x3041 and <= 0x30FA or >= 0xAC00 and <= 0xD7A3)
            {
                count++;
                inWord = false;
            }
            else if (Rune.IsLetterOrDigit(rune))
            {
                if (!inWord) count++;
                inWord = true;
            }
            else inWord = false;
        }
        return count;
    }

    public static double UnitsPerMinuteToPixels(double distance, int units, int unitsPerMinute) =>
        distance > 0 && units > 0 ? distance * unitsPerMinute / (units * 60d) : 0;
}
