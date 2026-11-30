using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rules of <c>video</c> (<see cref="CommandNames.Video"/>): its arguments, how many frames it records, how big their raw
/// file is, the ffmpeg command that encodes it, and the check that the MP4 holds every frame. The plugin applies the arguments in
/// game, lint before launch, and the runner the rest after the recording.
/// </summary>
public static class VideoRules
{
    public const double MaxSeconds = 600;
    public const int MaxFps = 120, MaxWidth = 7680, MaxHeight = 4320;

    /// <summary>The raw file holds each frame as 8-bit RGB, rows bottom to top as the GPU read them back, frames one after another.</summary>
    public const int BytesPerPixel = 3;

    public const string RawExtension = ".rgb", Mp4Extension = ".mp4";

    /// <summary>x264's quality at preset slow when the step names no <c>crf</c>: a 30 s 4K 60 fps clip came out about 65 MB, against 114 MB at 18.</summary>
    public const int DefaultCrf = 21, MaxCrf = 51;

    /// <summary>The arguments a video must have; <see cref="CommandArgs.Crf"/> is the one it may leave out.</summary>
    static readonly string[] Required = CommandNames.StepArgs[CommandNames.Video].Where(a => a != CommandArgs.Crf).ToArray();

    /// <summary>Why <paramref name="args"/> are not a whole video, or null when they are.</summary>
    public static string? ArgsError(IReadOnlyDictionary<string, string> args)
    {
        if (!Required.All(args.ContainsKey) || args.Keys.Any(k => !CommandNames.StepArgs[CommandNames.Video].Contains(k)))
        {
            return $"video takes {string.Join(", ", Required)}, and optionally {CommandArgs.Crf}";
        }

        return !Regex.IsMatch(args[CommandArgs.Name], "^[A-Za-z0-9_-]+$") ? $"{CommandArgs.Name}={args[CommandArgs.Name]} names a file: letters, digits, _ and - only"
            : !double.TryParse(args[CommandArgs.Seconds], NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) || !(seconds > 0 && seconds <= MaxSeconds)
                ? $"{CommandArgs.Seconds}={args[CommandArgs.Seconds]}: seconds of game time above 0, up to {MaxSeconds}"
            : !int.TryParse(args[CommandArgs.Fps], NumberStyles.None, CultureInfo.InvariantCulture, out int fps) || fps < 1 || fps > MaxFps
                ? $"{CommandArgs.Fps}={args[CommandArgs.Fps]}: a whole number of frames a second from 1 to {MaxFps}"
            : Math.Abs(seconds * fps - Math.Round(seconds * fps)) > 1e-6
                ? $"{CommandArgs.Seconds}={args[CommandArgs.Seconds]} at {CommandArgs.Fps}={fps} is {(seconds * fps).ToString("0.###", CultureInfo.InvariantCulture)} frames; pick seconds that make a whole number"
            : !TryResolution(args[CommandArgs.Resolution], out _, out _)
                ? $"{CommandArgs.Resolution}={args[CommandArgs.Resolution]}: <width>x<height>, each even (H.264's 4:2:0 halves both), from 16 up to {MaxWidth}x{MaxHeight}"
            : Crf(args) is null
                ? $"{CommandArgs.Crf}={args[CommandArgs.Crf]}: x264's quality, a whole number from 0 (lossless) to {MaxCrf}; lower is bigger and sharper, {DefaultCrf} by default"
            : null;
    }

    /// <summary>The step's <c>crf</c>, <see cref="DefaultCrf"/> when it names none, null when it names one out of range.</summary>
    public static int? Crf(IReadOnlyDictionary<string, string> args) =>
        !args.TryGetValue(CommandArgs.Crf, out var text) ? DefaultCrf
        : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int crf) && crf <= MaxCrf ? crf : null;

    public static bool TryResolution(string text, out int width, out int height)
    {
        var m = Regex.Match(text, "^([0-9]{2,4})x([0-9]{2,4})$");
        width = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        height = m.Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        return m.Success && width >= 16 && height >= 16 && width <= MaxWidth && height <= MaxHeight && width % 2 == 0 && height % 2 == 0;
    }

    /// <summary>The frames a video of <paramref name="seconds"/> of game time at <paramref name="fps"/> holds; <see cref="ArgsError"/> has made it whole.</summary>
    public static int Frames(double seconds, int fps) => (int)Math.Round(seconds * fps);

    /// <summary>The raw file's size for <paramref name="frames"/> frames of <paramref name="width"/> by <paramref name="height"/>.</summary>
    public static long RawBytes(int frames, int width, int height) => (long)frames * width * height * BytesPerPixel;

    /// <summary>
    /// ffmpeg's arguments for the MP4: the raw frames at exactly <paramref name="fps"/>, flipped right way up, H.264 at preset slow
    /// and <paramref name="crf"/> in yuv420p, which every player takes, with the index at the front so it plays as it downloads.
    /// </summary>
    public static string[] EncodeArgs(string raw, string mp4, int width, int height, int fps, int crf) => new[]
    {
        "-hide_banner", "-loglevel", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", $"{width}x{height}",
        "-framerate", fps.ToString(CultureInfo.InvariantCulture), "-i", raw, "-vf", "vflip", "-c:v", "libx264", "-preset", "slow", "-crf", crf.ToString(CultureInfo.InvariantCulture),
        "-pix_fmt", "yuv420p", "-r", fps.ToString(CultureInfo.InvariantCulture), "-movflags", "+faststart", mp4,
    };

    /// <summary>ffprobe's arguments that count the MP4's video frames, printing the count alone.</summary>
    public static string[] CountArgs(string mp4) => new[]
    {
        "-v", "error", "-select_streams", "v:0", "-count_packets", "-show_entries", "stream=nb_read_packets", "-of", "csv=p=0", mp4,
    };

    /// <summary>
    /// Why a video doesn't hold every frame its step asked for, or null when the plugin wrote <paramref name="expected"/> frames, the
    /// raw file is that long, and the MP4 holds that many; the raw file is deleted only then.
    /// </summary>
    public static string? CountProblem(int expected, int written, long rawBytes, int width, int height, int? encoded) =>
        written != expected ? $"the game wrote {written} of {expected} frames"
        : rawBytes != RawBytes(expected, width, height) ? $"the raw file holds {rawBytes} bytes, not the {RawBytes(expected, width, height)} of {expected} frames"
        : encoded != expected ? $"the MP4 holds {(encoded is { } n ? n.ToString(CultureInfo.InvariantCulture) : "no readable count of")} frames, not {expected}"
        : null;
}
