using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NoAgenticFramework.Shared;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using UnityEngine.Rendering;
using A = NoAgenticFramework.Shared.CommandArgs;

namespace NoAgenticFramework;

/// <summary>
/// <c>video</c> (<see cref="VideoRules"/>): records the game's main camera into a render target of the asked size, so neither the
/// window's size nor its being minimized matters, and no screen-space UI is in it: not the 2D HUD, not the game's messages, so not
/// the player's Steam name in a "joined the game" notice. Overlay cameras stacked on it (URP) render into the same target,
/// the game's post-processing among them, so the video is graded as the screen is. The 3D HUD comes along, upright (<see cref="FlipHud"/>).
/// Game time is locked to the frame rate with Time.captureFramerate, so each frame advances 1/fps of game time (times the time
/// scale, which the runner holds at 1x around a video) however long saving takes; physics keeps its own fixed step, and the
/// game interpolates aircraft between steps. The frame rate is capped at fps with vsync off while it records, since a game
/// drawing faster ran game time ahead of wall time (about 3.3 times at 200 fps for a 60 fps video), and anything the game
/// animates on wall time, a VideoPlayer among them, fell behind in the video. Below fps the game time runs slower than wall
/// time, as before. The cap and vsync are put back as they were when the recording stops (GameManager.LimitFrameRate and
/// GraphicsHelper.SetVSync set them again only on a game state change or a settings apply). Each frame is read back from the
/// GPU asynchronously, its callback copying it into a pooled buffer, and a writer thread puts the frames back in order, turns
/// them into RGB and appends them to one raw file; the render waits only when <see cref="Buffers"/> frames are between the
/// GPU and the disk. The steps after the command run meanwhile, so a camera step during the recording is what it records. One
/// recording at a time.
/// </summary>
internal sealed class VideoRecorder : MonoBehaviour
{
    /// <summary>Frames in flight between the GPU and the disk: the most memory a recording holds (a 4K frame is 33 MB).</summary>
    const int Buffers = 6;

    bool recording;
    string? stop;

    /// <summary>A recording runs: frames are capped at its fps, so no frame-time window may span it.</summary>
    public bool Recording => recording;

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
        int previousCapture = Time.captureFramerate, previousCap = Application.targetFrameRate, previousVSync = QualitySettings.vSyncCount;
        var hudFlip = new CommandBuffer { name = "agentic video HUD flip" };
        RenderTexture? flippedHud = null;
        void OnEndCamera(ScriptableRenderContext context, Camera rendered)
        {
            if (cam != null && cam.targetTexture == target)
            {
                flippedHud = FlipHud(context, rendered, hudFlip, flippedHud);
            }
        }

        RenderPipelineManager.endCameraRendering += OnEndCamera;
        cam.targetTexture = target;
        cam.ResetAspect();
        Time.captureFramerate = fps;
        Application.targetFrameRate = fps;
        QualitySettings.vSyncCount = 0;

        // At most Buffers frames between asking the GPU and finishing on disk: a slot is taken before each request and given
        // back once its frame is written. Each readback's data lives only in the frame it completes, so its callback copies it
        // then, into a pooled buffer tagged with its index, and the writer puts frames back in order.
        var slots = new SemaphoreSlim(Buffers, Buffers);
        var pool = new ConcurrentBag<byte[]>();
        var full = new BlockingCollection<(int Index, byte[]? Rgba)>();
        int written = 0;
        bool readbackFailed = false;
        Exception? failed = null;
        var writer = new Thread(() =>
        {
            var waiting = new Dictionary<int, byte[]?>();
            int next = 0;
            try
            {
                var rgb = new byte[width * height * VideoRules.BytesPerPixel];
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 20);
                foreach (var (index, frame) in full.GetConsumingEnumerable())
                {
                    waiting[index] = frame;
                    while (waiting.TryGetValue(next, out var rgba))
                    {
                        waiting.Remove(next++);
                        if (rgba != null)
                        {
                            for (int p = 0, q = 0; p < rgba.Length; p += 4, q += 3)
                            {
                                rgb[q] = rgba[p];
                                rgb[q + 1] = rgba[p + 1];
                                rgb[q + 2] = rgba[p + 2];
                            }

                            pool.Add(rgba);
                            stream.Write(rgb, 0, rgb.Length);
                            Interlocked.Increment(ref written);
                        }

                        slots.Release();
                    }
                }
            }
            catch (Exception e)
            {
                failed = e;
            }

            // A writer that failed gives every slot back, now and as each late frame arrives, so the render never waits forever.
            do
            {
                while (slots.CurrentCount < Buffers)
                {
                    slots.Release();
                }
            }
            while (full.TryTake(out _, Timeout.Infinite));
        }) { IsBackground = true, Name = "agentic video writer" };
        writer.Start();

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

            stop ??= failed != null ? "writing the frames failed: " + failed.Message : readbackFailed ? "a GPU readback failed" : null;
            if (stop != null)
            {
                break;
            }

            // The render waits here only when every slot is taken: first for the readbacks in flight, whose callbacks hand
            // their frames over, then for the writer.
            if (!slots.Wait(0))
            {
                AsyncGPUReadback.WaitAllRequests();
                slots.Wait();
            }

            int index = requested++;
            Graphics.Blit(target, output);
            AsyncGPUReadback.Request(output, 0, TextureFormat.RGBA32, request =>
            {
                byte[]? rgba = null;
                if (request.hasError)
                {
                    readbackFailed = true;
                }
                else
                {
                    rgba = pool.TryTake(out var buffer) ? buffer : new byte[width * height * 4];
                    request.GetData<byte>().CopyTo(rgba);
                }

                full.Add((index, rgba));
            });
        }

        if (cam != null)
        {
            cam.targetTexture = previousTarget;
            cam.ResetAspect();
        }

        RenderPipelineManager.endCameraRendering -= OnEndCamera;

        Time.captureFramerate = previousCapture;
        Application.targetFrameRate = previousCap;
        QualitySettings.vSyncCount = previousVSync;
        AsyncGPUReadback.WaitAllRequests();
        full.CompleteAdding();
        while (writer.IsAlive)
        {
            yield return null;
        }

        target.Release();
        Destroy(target);
        output.Release();
        Destroy(output);
        hudFlip.Release();
        if (flippedHud != null)
        {
            flippedHud.Release();
            Destroy(flippedHud);
        }

        recording = false;
        stop ??= failed != null ? "writing the frames failed: " + failed.Message : readbackFailed ? "a GPU readback failed" : null;
        double wall = Math.Round(Time.realtimeSinceStartup - started, 2);
        Plugin.Log.LogInfo($"Recorded {file}: {written} of {frames} frames in {wall} s{(stop != null ? "; stopped: " + stop : "")}.");
        trace.Event(EventNames.Video, (EventFields.File, file), (EventFields.Frames, written), (EventFields.WPx, width), (EventFields.HPx, height),
            (EventFields.Fps, fps), (EventFields.WallS, wall), (EventFields.Stopped, stop ?? ""));
    }

    /// <summary>
    /// Turns the 3D HUD's texture upside down once its camera has drawn it, while a video records. The game's HUD composite
    /// (HUDUnifiedGlowFeature) draws that texture over the scene with a full-screen triangle that never flips, which comes out
    /// upright only on the screen's back buffer, whose rows run top down. A camera rendering into a texture has its rows bottom
    /// up (URP imports it with a bottom-left UV origin), so the composite lands upside down in the video while the scene does
    /// not. The HUD camera draws before the main camera (one lower depth) and clears its texture every frame, so each frame's
    /// composite reads the flipped HUD, and the first frame after the recording reads an upright one again.
    /// </summary>
    static RenderTexture? FlipHud(ScriptableRenderContext context, Camera rendered, CommandBuffer flip, RenderTexture? flipped)
    {
        var root = SceneSingleton<PhysicalHUDRoot>.i;
        if (root == null || rendered != root.HUDOverlayCamera || root.HUDRenderTexture is not { } hud)
        {
            return flipped;
        }

        if (flipped == null || flipped.width != hud.width || flipped.height != hud.height)
        {
            if (flipped != null)
            {
                flipped.Release();
                Destroy(flipped);
            }

            var descriptor = hud.descriptor;
            descriptor.depthBufferBits = 0;
            flipped = new RenderTexture(descriptor);
            flipped.Create();
        }

        flip.Clear();
        flip.Blit(hud, flipped, new Vector2(1, -1), new Vector2(0, 1));
        flip.Blit(flipped, hud);
        context.ExecuteCommandBuffer(flip);
        context.Submit();
        return flipped;
    }
}
