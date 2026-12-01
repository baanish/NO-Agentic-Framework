using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace NoAgenticFramework.Shared;

/// <summary>
/// A video's frames between the GPU and the raw file (<see cref="VideoRules"/>). The render reserves a slot, asks for the frame's
/// readback and <see cref="Add"/>s it; <see cref="Collect"/>, called every frame, copies each finished readback into a pooled
/// buffer in the frame it finishes, the one frame its data lives, and a writer thread puts the frames back in order, turns them
/// into RGB and appends them to the file. At most <see cref="Buffers"/> frames are between asking the GPU and finishing on disk:
/// <see cref="Reserve"/> takes a slot before each request and the writer gives it back once that frame is written.
/// Frames are handed over here, not in readback callbacks, because Unity runs those only in its per-frame update: a render
/// blocked for a slot while every slot was held by a readback in flight waited on a writer that waited on a callback that could
/// not run, and the game hung.
/// </summary>
public sealed class VideoFrames<TReadback>
{
    /// <summary>Frames in flight between the GPU and the disk: the most memory a recording holds (a 4K frame is 33 MB).</summary>
    public const int Buffers = 6;

    readonly Func<TReadback, bool> done, failed;
    readonly Action<TReadback, byte[]> copy;
    readonly Action waitAll;
    readonly int frameBytes;
    readonly SemaphoreSlim slots = new(Buffers, Buffers);
    readonly ConcurrentBag<byte[]> pool = new();
    readonly BlockingCollection<(int Index, byte[]? Rgba)> full = new();
    readonly List<(int Index, TReadback Readback)> inFlight = new();
    readonly Thread writer;
    int requested, written;
    bool readbackFailed;
    Exception? writeFailed;

    /// <param name="done">Whether a readback has finished, with or without an error.</param>
    /// <param name="failed">Whether a finished readback failed.</param>
    /// <param name="copy">Copies a finished readback's RGBA into the buffer.</param>
    /// <param name="waitAll">Blocks until every readback asked for has finished.</param>
    public VideoFrames(string path, int width, int height, Func<TReadback, bool> done, Func<TReadback, bool> failed, Action<TReadback, byte[]> copy, Action waitAll)
    {
        this.done = done;
        this.failed = failed;
        this.copy = copy;
        this.waitAll = waitAll;
        frameBytes = width * height * 4;
        writer = new Thread(() => Write(path, width * height * VideoRules.BytesPerPixel)) { IsBackground = true, Name = "agentic video writer" };
        writer.Start();
    }

    public int Written => Volatile.Read(ref written);

    /// <summary>Why the frames can't all reach the file, or null while they can.</summary>
    public string? Problem => writeFailed != null ? "writing the frames failed: " + writeFailed.Message : readbackFailed ? "a GPU readback failed" : null;

    /// <summary>The writer is still at work: after <see cref="Finish"/>, until every frame handed over is on disk.</summary>
    public bool Writing => writer.IsAlive;

    /// <summary>Takes a slot for the next frame. With every slot taken the render waits: first for the readbacks in flight, which are then handed over, then for the writer.</summary>
    public void Reserve()
    {
        if (slots.Wait(0))
        {
            return;
        }

        waitAll();
        Collect();
        slots.Wait();
    }

    /// <summary>The next frame's readback, asked for after <see cref="Reserve"/>.</summary>
    public void Add(TReadback readback) => inFlight.Add((requested++, readback));

    /// <summary>Hands every finished readback to the writer.</summary>
    public void Collect()
    {
        for (int i = 0; i < inFlight.Count;)
        {
            var (index, readback) = inFlight[i];
            if (!done(readback))
            {
                i++;
                continue;
            }

            inFlight.RemoveAt(i);
            byte[]? rgba = null;
            if (failed(readback))
            {
                readbackFailed = true;
            }
            else
            {
                rgba = pool.TryTake(out var buffer) ? buffer : new byte[frameBytes];
                copy(readback, rgba);
            }

            full.Add((index, rgba));
        }
    }

    /// <summary>No more frames: hands over the readbacks still in flight and lets the writer finish.</summary>
    public void Finish()
    {
        waitAll();
        Collect();
        full.CompleteAdding();
    }

    void Write(string path, int rgbBytes)
    {
        var waiting = new Dictionary<int, byte[]?>();
        int next = 0;
        try
        {
            var rgb = new byte[rgbBytes];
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
            writeFailed = e;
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
    }
}
