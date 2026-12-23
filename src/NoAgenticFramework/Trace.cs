using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx.Logging;
using Newtonsoft.Json;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// trace.jsonl, written with the game's own Newtonsoft.Json and flushed per line. Samples run on wall time while the gate is
/// active. Logs from the mods are kept at every level, the game's own ("Unity Log") from Error up. A log line identical to
/// the one before it is counted instead of written: the run of repeats becomes one record, stamped with the first repeat's
/// time and carrying the last's as <c>last_t</c>.
/// </summary>
internal sealed class Trace : ILogListener
{
    readonly StreamWriter writer;

    // Plugins may log from any thread, and Time is main-thread only, so log records wait here for the next frame.
    readonly ConcurrentQueue<(string Level, string Source, string Text)> logs = new();
    float nextSampleAt, lastScale;
    bool broken;

    /// <summary>
    /// How long a run of repeats waits before it is written anyway, and a new run starts, so a crash loses at most this much of
    /// the count while no other record is written.
    /// </summary>
    const float RepeatFlushS = 1f;

    (string Level, string Source, string Text)? lastLog;
    int repeats, firstRepeatFrame;
    float firstRepeatT, firstRepeatRt, lastRepeatT;

    /// <summary>
    /// Samples a second: <see cref="Protocol.TraceHz"/>, or a scenario's <c>sample_hz</c> capped at the physics rate, since a
    /// sample between two physics steps would repeat the last one. Samples run on frames, so a slower frame rate caps it too.
    /// </summary>
    readonly int hz;

    public Trace(string path, int hz)
    {
        writer = new StreamWriter(path, append: false, new UTF8Encoding(false)) { AutoFlush = true };
        lastScale = SeededRun.Speed;
        this.hz = Math.Max(1, Math.Min(hz, Mathf.RoundToInt(1f / Time.fixedDeltaTime)));
    }

    public void Header() => Record(RecordKinds.Header, (RecordFields.Version, Protocol.PluginVersion), (RecordFields.Hz, hz));

    /// <summary>A command with its reply; <paramref name="by"/> is <see cref="EventNames.ByHuman"/> for one the owner's panel sent.</summary>
    public void Command(string name, string[] args, string replyJson, string? by = null) => Write(RecordKinds.Command, w =>
    {
        w.WritePropertyName(RecordFields.Name);
        w.WriteValue(name);
        w.WritePropertyName(RecordFields.Args);
        w.WriteStartArray();
        foreach (var a in args)
        {
            w.WriteValue(a);
        }

        w.WriteEndArray();
        w.WritePropertyName(RecordFields.Reply);
        w.WriteRawValue(replyJson);
        if (by is not null)
        {
            w.WritePropertyName(RecordFields.By);
            w.WriteValue(by);
        }
    });

    /// <summary>The latest sample record, for <c>state</c>; null before the first.</summary>
    public string? LastSample { get; private set; }

    /// <summary>Each mod's state block as last written to the trace, by GUID, which a later sample's <c>mods_unchanged</c> refers to.</summary>
    readonly Dictionary<string, string> modsWritten = new();

    public IReadOnlyDictionary<string, string> ModsWritten => modsWritten;

    /// <summary>
    /// Once per frame, on the main thread; <paramref name="sample"/> writes a sample's groups when one is due, and
    /// <paramref name="truth"/>, when given, a truth record's right after it, from the same frame.
    /// </summary>
    public void Tick(bool sampling, Action<JsonTextWriter, Dictionary<string, string>?> sample, Action<JsonTextWriter>? truth)
    {
        if (focused != UnityEngine.Application.isFocused)
        {
            focused = UnityEngine.Application.isFocused;
            Event(EventNames.FocusChanged, (SampleFields.Focused, focused));
        }

        while (logs.TryDequeue(out var log))
        {
            if (log == lastLog)
            {
                if (repeats++ == 0)
                {
                    (firstRepeatT, firstRepeatRt, firstRepeatFrame) = (Time.time, Time.realtimeSinceStartup, Time.frameCount);
                }

                lastRepeatT = Time.time;
                continue;
            }

            WriteRepeats();
            lastLog = log;
            Record(RecordKinds.Log, (RecordFields.Level, log.Level), (RecordFields.Source, log.Source), (RecordFields.Text, log.Text));
        }

        if (repeats > 0 && Time.realtimeSinceStartup - firstRepeatRt >= RepeatFlushS)
        {
            WriteRepeats();
        }

        // The time command records its own writes through TimeScale, so any change seen here is the game's (a pause menu, say).
        if (SeededRun.Speed != lastScale)
        {
            TimeScale(lastScale, SeededRun.Speed, EventNames.ByGame);
        }

        float now = Time.realtimeSinceStartup;
        if (sampling && now >= nextSampleAt)
        {
            nextSampleAt = Math.Max(nextSampleAt + 1f / hz, now);
            LastSample = Write(RecordKinds.Sample, w => sample(w, modsWritten)) ?? LastSample;
            if (truth != null)
            {
                Write(RecordKinds.Truth, truth);
            }
        }
    }

    /// <summary>A time_scale event tagged with its writer; the per-frame check then sees the new scale as already reported.</summary>
    public void TimeScale(float from, float to, string by)
    {
        lastScale = to;
        Event(EventNames.TimeScale, (RecordFields.From, from), (RecordFields.To, to), (RecordFields.By, by));
    }

    public void Event(string name, params (string Field, object Value)[] fields) => Record(RecordKinds.Event, [(RecordFields.Name, name), .. fields]);

    /// <summary>A record of flat name and value pairs.</summary>
    void Record(string kind, params (string Field, object Value)[] fields) => Write(kind, Fields(fields));

    static Action<JsonTextWriter> Fields((string Field, object Value)[] fields) => w =>
    {
        foreach (var (field, value) in fields)
        {
            w.WritePropertyName(field);
            w.WriteValue(value);
        }
    };

    /// <summary>
    /// Queues what this game logged before the trace began to listen, since BepInEx loads some plugins before the framework
    /// and a <c>"since": "launch"</c> check reads their startup lines too. BepInEx still has the file open for writing.
    /// </summary>
    public void QueueEarlierLogs()
    {
        if (BepInEx.Logging.Logger.Listeners.OfType<DiskLogListener>().FirstOrDefault() is not { } disk)
        {
            return;
        }

        try
        {
            disk.LogWriter?.Flush();
            using var file = new FileStream(Path.Combine(BepInEx.Paths.BepInExRootPath, "LogOutput.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            foreach (var log in BepInExLog.SincePluginsLoad(new StreamReader(file).ReadToEnd()))
            {
                logs.Enqueue(log);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.LogWarning($"The trace lacks the lines logged before the framework loaded: {e.Message}");
        }
    }

    public void LogEvent(object sender, LogEventArgs e)
    {
        if (e.Source is UnityLogSource && (e.Level & (LogLevel.Error | LogLevel.Fatal)) == 0)
        {
            return;
        }

        logs.Enqueue((e.Level.ToString(), e.Source.SourceName, e.Data?.ToString() ?? ""));

        // BepInEx flushes LogOutput.log on a 2 s timer, which a crash or the quit cuts short, and the runner judges the mods
        // by the error lines in that file, so each one reaches disk as it is logged. The disk listener is registered before
        // any plugin, so it already holds this line.
        if ((e.Level & (LogLevel.Error | LogLevel.Fatal)) != 0)
        {
            foreach (var disk in BepInEx.Logging.Logger.Listeners.OfType<DiskLogListener>())
            {
                disk.LogWriter?.Flush();
            }
        }
    }

    /// <summary>The run of repeats of the last log line, if any, as one record at the first repeat's time.</summary>
    void WriteRepeats()
    {
        if (repeats > 0 && lastLog is { } log)
        {
            Write(RecordKinds.Log, Fields([(RecordFields.Level, log.Level), (RecordFields.Source, log.Source), (RecordFields.Text, log.Text),
                (RecordFields.Repeat, repeats), (RecordFields.LastSimTime, Math.Round(lastRepeatT, 3))]), (firstRepeatT, firstRepeatRt, firstRepeatFrame));
        }

        repeats = 0;
    }

    public void Dispose()
    {
        WriteRepeats();
        writer.Dispose();
    }

    bool focused = UnityEngine.Application.isFocused;

    /// <summary>One record as the trace would hold it, without writing it: a screenshot's sidecar is a sample from its frame.</summary>
    public static string Render(string kind, Action<JsonTextWriter> body) =>
        Render(kind, (Time.time, Time.realtimeSinceStartup, Time.frameCount), body);

    static string Render(string kind, (float T, float Rt, int Frame) at, Action<JsonTextWriter> body)
    {
        var text = new StringWriter(CultureInfo.InvariantCulture);
        using (var w = new JsonTextWriter(text))
        {
            w.WriteStartObject();
            w.WritePropertyName(RecordFields.Kind);
            w.WriteValue(kind);
            w.WritePropertyName(RecordFields.SimTime);
            w.WriteValue(Math.Round(at.T, 3));
            w.WritePropertyName(RecordFields.WallTime);
            w.WriteValue(Math.Round(at.Rt, 3));
            w.WritePropertyName(RecordFields.Frame);
            w.WriteValue(at.Frame);
            body(w);
            w.WriteEndObject();
        }

        return text.ToString();
    }

    /// <summary>Writes one record and returns its line, or null once the trace has broken.</summary>
    string? Write(string kind, Action<JsonTextWriter> body, (float T, float Rt, int Frame)? at = null)
    {
        if (broken)
        {
            return null;
        }

        // A check is decided on the records before a sample, and a mark bounds a window by file position, so every repeat
        // reaches the trace before the next record of another kind.
        if (kind != RecordKinds.Log)
        {
            WriteRepeats();
        }

        try
        {
            string line = at is { } stamp ? Render(kind, stamp, body) : Render(kind, body);
            writer.WriteLine(line);
            return line;
        }
        catch (Exception e)
        {
            // Logged once: the error comes back through LogEvent, and a broken trace must not log every frame.
            broken = true;
            Plugin.Log.LogError("The trace stopped after an error: " + e);
            return null;
        }
    }
}
