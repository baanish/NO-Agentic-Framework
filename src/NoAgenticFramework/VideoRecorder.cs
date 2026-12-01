using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NoAgenticFramework.Shared;
using UnityEngine;
using UnityEngine.Rendering;
using A = NoAgenticFramework.Shared.CommandArgs;

namespace NoAgenticFramework;

/// <summary>
/// <c>video</c> (<see cref="VideoRules"/>): records the game's main camera into a render target of the asked size, so neither the
/// window's size nor its being minimized matters, and no screen-space UI is in it: not the HUD, not the game's messages, so not
/// the player's Steam name in a "joined the game" notice. Overlay cameras stacked on it (URP) render into the same target,
/// the game's post-processing among them, so the video is graded as the screen is.
/// Game time is locked to the frame rate with Time.captureFramerate, so each frame advances 1/fps of game time (times the time
/// scale, which the runner holds at 1x around a video) however long saving takes; physics keeps its own fixed step, and the
/// game interpolates aircraft between steps. Each frame is read back from the GPU asynchronously and <see cref="VideoFrames{TReadback}"/>
/// takes it to one raw file; the render waits only when <see cref="VideoFrames{TReadback}.Buffers"/> frames are between the GPU
/// and the disk. The
/// steps after the command run meanwhile, so a camera step during the recording is what it records. One recording at a time.
/// </summary>
internal sealed class VideoRecorder : MonoBehaviour
{
    bool recording;
    string? stop;

    /// <summary>The owner took over, or the run is quitting: the recording ends at the next frame with what it wrote.</summary>
    public void Stop(string why)
    {
        if (recording)
        {
            stop ??= why;
        }
    }

    public Dictionary<string, object?> Command(Dictionary<string, string> args, string runDir, Trace trace)
    {
        if (VideoRules.ArgsError(args) is { } wrong)
        {
            return Plugin.Refuse(wrong);
        }

        if (recording)
        {
            return Plugin.Refuse("a video is still recording; wait for its video event");
        }

        var manager = SceneSingleton<CameraStateManager>.i;
        if (manager == null || manager.mainCamera == null)
        {
            return Plugin.Refuse("the game's camera isn't up yet: wait for ready");
        }

        VideoRules.TryResolution(args[A.Resolution], out int width, out int height);
        int fps = int.Parse(args[A.Fps]), frames = VideoRules.Frames(double.Parse(args[A.Seconds], System.Globalization.CultureInfo.InvariantCulture), fps);
        string folder = Path.Combine(runDir, Protocol.VideosFolder), file = Protocol.VideosFolder + "/" + args[A.Name] + VideoRules.RawExtension;
        Directory.CreateDirectory(folder);
        long bytes = VideoRules.RawBytes(frames, width, height), free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))).AvailableFreeSpace;
        if (free < bytes + bytes / 10)
        {
            return Plugin.Refuse($"{frames} raw frames of {width}x{height} take {bytes / 1e9:0.0} GB and the run folder's drive has {free / 1e9:0.0} GB free; shorten it or lower the resolution");
        }

        if (File.Exists(Path.Combine(runDir, file)))
        {
            return Plugin.Refuse($"{file} already exists: name each video once");
        }

        recording = true;
        stop = null;
        StartCoroutine(Record(manager.mainCamera, Path.Combine(runDir, file), file, width, height, fps, frames, trace));
        return Plugin.Ok((ReplyFields.Accepted, true), (ReplyFields.File, file), (EventFields.Frames, frames));
    }

    IEnumerator Record(Camera cam, string path, string file, int width, int height, int fps, int frames, Trace trace)
    {
        // URP sizes and formats the camera stack's color buffer from its target, so the target is HDR: the game's grading runs on
        // the stack's last camera (postProcessingRenderer, ACES with exposure), and an 8-bit target clamped the scene before it,
        // which came out pale with flat highlights. Each frame is then blitted into an 8-bit sRGB texture, the GPU encoding it as
        // the screen's swap chain does, and that is what is read back.
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        target.Create();
        var output = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        output.Create();
        var previousTarget = cam.targetTexture;
        int previousCapture = Time.captureFramerate;
        cam.targetTexture = target;
        cam.ResetAspect();
        Time.captureFramerate = fps;

        var frameQueue = new VideoFrames<AsyncGPUReadbackRequest>(path, width, height, request => request.done, (request, rgba) =>
        {
            if (request.hasError)
            {
                return false;
            }

            request.GetData<byte>().CopyTo(rgba);
            return true;
        }, AsyncGPUReadback.WaitAllRequests);

        float started = Time.realtimeSinceStartup;
        int requested = 0;
        Plugin.Log.LogInfo($"Recording {file}: {frames} frames of {width}x{height} at {fps} fps of game time.");
        while (requested < frames && stop == null)
        {
            yield return new WaitForEndOfFrame();
            if (cam == null)
            {
                stop = "the game's camera went away (the mission ended or restarted)";
                break;
            }

            frameQueue.Collect();
            stop ??= frameQueue.Problem;
            if (stop != null)
            {
                break;
            }

            frameQueue.Reserve();
            requested++;
            Graphics.Blit(target, output);
            frameQueue.Add(AsyncGPUReadback.Request(output, 0, TextureFormat.RGBA32));
        }

        if (cam != null)
        {
            cam.targetTexture = previousTarget;
            cam.ResetAspect();
        }

        Time.captureFramerate = previousCapture;
        frameQueue.Finish();
        while (frameQueue.Writing)
        {
            yield return null;
        }

        target.Release();
        Destroy(target);
        output.Release();
        Destroy(output);
        recording = false;
        stop ??= frameQueue.Problem;
        double wall = Math.Round(Time.realtimeSinceStartup - started, 2);
        Plugin.Log.LogInfo($"Recorded {file}: {frameQueue.Written} of {frames} frames in {wall} s{(stop != null ? "; stopped: " + stop : "")}.");
        trace.Event(EventNames.Video, (EventFields.File, file), (EventFields.Frames, frameQueue.Written), (EventFields.WPx, width), (EventFields.HPx, height),
            (EventFields.Fps, fps), (EventFields.WallS, wall), (EventFields.Stopped, stop ?? ""));
    }
}
