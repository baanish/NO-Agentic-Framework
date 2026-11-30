using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The video step: its arguments, its frame count, the ffmpeg command, the check before the raw frames go, and its speed.</summary>
internal static class VideoRulesTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("video's arguments: a file name, seconds that make whole frames, a whole fps up to 120, an even resolution up to 8K, an optional crf up to 51; lint names each", Args),
        ("the raw frames are deleted only when the game wrote every frame, the raw file is that long and the MP4 holds them all", FrameCount),
        ("ffmpeg encodes the raw RGB at exactly the fps, flipped, H.264 preset slow at the step's crf (21 by default), yuv420p with faststart", Encode),
        ("a scenario with a video plays at 1x unless it names its own speed or time steps", Speed),
    };

    static Dictionary<string, string> Video(string seconds = "10", string fps = "60", string resolution = "3840x2160", string name = "flyby") => new()
    {
        [CommandArgs.Name] = name, [CommandArgs.Seconds] = seconds, [CommandArgs.Fps] = fps, [CommandArgs.Resolution] = resolution,
    };

    const string Step = "{ \"video\": { \"name\": \"flyby\", \"seconds\": 10, \"fps\": 60, \"resolution\": \"3840x2160\" } }";

    static void Args()
    {
        Expect(VideoRules.ArgsError(Video()) is null && VideoRules.ArgsError(Video("2.5", "24", "1280x720")) is null, "10 s at 60 fps in 4K, 2.5 s at 24 fps in 720p");
        ExpectText(VideoRules.ArgsError(Video(name: "fly by"))!, "name=fly by names a file: letters, digits, _ and - only");
        ExpectText(VideoRules.ArgsError(Video(seconds: "0"))!, "seconds=0: seconds of game time above 0, up to 600");
        ExpectText(VideoRules.ArgsError(Video(fps: "29.97"))!, "fps=29.97: a whole number of frames a second from 1 to 120");
        ExpectText(VideoRules.ArgsError(Video(fps: "121"))!, "fps=121: a whole number of frames a second from 1 to 120");
        ExpectText(VideoRules.ArgsError(Video(seconds: "0.51", fps: "30"))!, "seconds=0.51 at fps=30 is 15.3 frames; pick seconds that make a whole number");
        foreach (var bad in new[] { "1921x1080", "3840 x 2160", "8000x4320", "8x8", "4K" })
        {
            ExpectText(VideoRules.ArgsError(Video(resolution: bad))!, $"resolution={bad}: <width>x<height>, each even (H.264's 4:2:0 halves both), from 16 up to 7680x4320");
        }

        var noFps = Video();
        noFps.Remove(CommandArgs.Fps);
        ExpectText(VideoRules.ArgsError(noFps)!, "video takes name, seconds, fps, resolution, and optionally crf");
        var withCrf = Video();
        withCrf[CommandArgs.Crf] = "18";
        Expect(VideoRules.ArgsError(withCrf) is null && VideoRules.Crf(withCrf) == 18 && VideoRules.Crf(Video()) == 21, "crf is optional, 21 by default");
        foreach (var bad in new[] { "52", "-1", "18.5", "high" })
        {
            withCrf[CommandArgs.Crf] = bad;
            ExpectText(VideoRules.ArgsError(withCrf)!, $"crf={bad}: x264's quality, a whole number from 0 (lossless) to 51; lower is bigger and sharper, 21 by default");
        }

        Expect(VideoRules.Frames(10, 60) == 600 && VideoRules.Frames(2.5, 24) == 60, "seconds times fps frames");

        Expect(ScenarioFileTests.Parse(Step + ", " + ScenarioFileTests.Check).Steps[0].Label == "name=flyby seconds=10 fps=60 resolution=3840x2160", "a video step lints");
        Expect(ScenarioFileTests.Parse(Step.Replace("\"3840x2160\"", "\"3840x2160\", \"crf\": 18") + ", " + ScenarioFileTests.Check).Steps[0].Label.EndsWith(" crf=18", StringComparison.Ordinal), "a video step takes a crf");
        ExpectText(ScenarioFileTests.Errors(Step.Replace("\"fps\": 60", "\"fps\": 0") + ", " + ScenarioFileTests.Check)[0], "steps[0].video: fps=0: a whole number of frames a second from 1 to 120");
        ExpectText(ScenarioFileTests.Errors(Step + ", " + Step.Replace("flyby", "FlyBy") + ", " + ScenarioFileTests.Check)[0],
            "steps[1].video.name: an earlier video step is already named \"flyby\" (Windows file names ignore case)");
    }

    static void FrameCount()
    {
        long raw = VideoRules.RawBytes(600, 3840, 2160);
        Expect(raw == 14_929_920_000L, $"600 frames of 4K RGB are {raw} bytes");
        Expect(VideoRules.CountProblem(600, 600, raw, 3840, 2160, 600) is null, "every frame written, on disk and encoded");
        ExpectText(VideoRules.CountProblem(600, 597, raw, 3840, 2160, 600)!, "the game wrote 597 of 600 frames");
        ExpectText(VideoRules.CountProblem(600, 600, raw - 1, 3840, 2160, 600)!, "the raw file holds 14929919999 bytes, not the 14929920000 of 600 frames");
        ExpectText(VideoRules.CountProblem(600, 600, raw, 3840, 2160, 599)!, "the MP4 holds 599 frames, not 600");
        ExpectText(VideoRules.CountProblem(600, 600, raw, 3840, 2160, null)!, "the MP4 holds no readable count of frames, not 600");
    }

    static void Encode()
    {
        ExpectText(string.Join(" ", VideoRules.EncodeArgs("in.rgb", "out.mp4", 3840, 2160, 60, VideoRules.DefaultCrf)),
            "-hide_banner -loglevel error -y -f rawvideo -pix_fmt rgb24 -s 3840x2160 -framerate 60 -i in.rgb -vf vflip -c:v libx264 -preset slow -crf 21 -pix_fmt yuv420p -r 60 -movflags +faststart out.mp4");
        ExpectText(string.Join(" ", VideoRules.CountArgs("out.mp4")), "-v error -select_streams v:0 -count_packets -show_entries stream=nb_read_packets -of csv=p=0 out.mp4");
    }

    static void Speed()
    {
        var chosen = SpeedPlan.Choose(ScenarioFileTests.Parse(Step + ", " + ScenarioFileTests.Check), null);
        Expect(chosen.Speed == 1 && chosen.Why == "1x by default: a video records at the time scale", $"{chosen.Speed} {chosen.Why}");
        Expect(SpeedPlan.Choose(ScenarioFileTests.Parse(Step + ", " + ScenarioFileTests.Check, ScenarioFileTests.Top + " \"speed\": 4,"), null).Speed == 4,
            "a scenario that names its speed records at it, a time-lapse");
    }
}
