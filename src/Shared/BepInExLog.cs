using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace NoAgenticFramework.Shared;

/// <summary>Reads BepInEx's LogOutput.log, which holds every source's lines from the game's start.</summary>
public static class BepInExLog
{
    static readonly Regex RecordStart = new(@"^\[(Fatal|Error|Warning|Message|Info|Debug)\s*:\s*([^\]]*?)\] ?(.*)$");

    /// <summary>The log as (level, source, text) records; a record's continuation lines (a stack trace) stay in its text.</summary>
    public static List<(string Level, string Source, string Text)> Parse(string log)
    {
        var records = new List<(string Level, string Source, string Text)>();
        foreach (var line in log.Split('\n'))
        {
            var m = RecordStart.Match(line.TrimEnd('\r'));
            if (m.Success)
            {
                records.Add((m.Groups[1].Value, m.Groups[2].Value.Trim(), m.Groups[3].Value));
            }
            else if (records.Count > 0)
            {
                var last = records[^1];
                records[^1] = (last.Level, last.Source, last.Text + "\n" + line.TrimEnd('\r'));
            }
        }

        return records;
    }

    /// <summary>
    /// What this game's plugins logged so far: the records after the last "Chainloader started", since with AppendLog on the
    /// file opens with earlier sessions. Unity's lines are kept from Error up, as the trace keeps them.
    /// </summary>
    public static List<(string Level, string Source, string Text)> SincePluginsLoad(string log)
    {
        var records = Parse(log.TrimEnd('\r', '\n'));
        records.RemoveRange(0, records.FindLastIndex(r => r.Source == "BepInEx" && r.Text == "Chainloader started") + 1);
        records.RemoveAll(r => r.Source == "Unity Log" && r.Level is not ("Error" or "Fatal"));
        return records;
    }
}
