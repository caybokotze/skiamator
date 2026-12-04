using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Skiamator.Timing;

/// <summary>
/// Subtitles (SRT) from the narration of the scenes that have a recording. The time of each caption is its
/// share of the characters in the voice line, so it is close to the voice but not exact to the word.
/// </summary>
public static class Subtitles
{
    private const int MaxChars = 80;

    /// <summary>The SRT text, or null when no scene has a recorded voice line.</summary>
    public static string? Build(Timeline tl)
    {
        var sb = new StringBuilder();
        var number = 0;
        foreach (var e in tl.Entries)
        {
            if (e.Voice is not { } voice || string.IsNullOrWhiteSpace(e.Spec.Narration)) continue;
            var captions = Split(e.Spec.Narration);
            double total = captions.Sum(c => c.Length), done = 0;
            foreach (var caption in captions)
            {
                var from = voice.Start + voice.Seconds * done / total;
                done += caption.Length;
                var to = voice.Start + voice.Seconds * done / total;
                sb.Append(CultureInfo.InvariantCulture, $"{++number}\n{Stamp(from)} --> {Stamp(to)}\n{caption}\n\n");
            }
        }
        return number == 0 ? null : sb.ToString();
    }

    /// <summary>Splits a voice line into captions at the ends of sentences, then at commas and spaces when a sentence is long.</summary>
    public static List<string> Split(string text)
    {
        var captions = new List<string>();
        foreach (var sentence in Regex.Split(Regex.Replace(text.Trim(), @"\s+", " "), @"(?<=[.!?]) "))
        {
            var rest = sentence;
            while (rest.Length > MaxChars)
            {
                // Two parts of about the same length read better than a full caption and one leftover word.
                var target = rest.Length <= MaxChars * 2 ? rest.Length / 2 : MaxChars - 10;
                var comma = Nearest(rest, ", ", target);
                var cut = comma > 0 && Math.Abs(comma - target) <= 20 ? comma + 1 : Nearest(rest, " ", target);
                if (cut <= 0) break;
                captions.Add(rest[..cut].Trim());
                rest = rest[cut..].Trim();
            }
            if (rest.Length > 0) captions.Add(rest);
        }
        return captions;
    }

    private static int Nearest(string text, string mark, int target)
    {
        int before = text.LastIndexOf(mark, target, StringComparison.Ordinal), after = text.IndexOf(mark, target, StringComparison.Ordinal);
        if (after > MaxChars) after = -1;
        if (before <= 0) return after;
        return after > 0 && after - target < target - before ? after : before;
    }

    private static string Stamp(double seconds) => TimeSpan.FromMilliseconds(Math.Round(seconds * 1000)).ToString(@"hh\:mm\:ss\,fff", CultureInfo.InvariantCulture);
}
