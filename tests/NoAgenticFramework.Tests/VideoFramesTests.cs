using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The video step's frames from the GPU readbacks to the raw file.</summary>
internal static class VideoFramesTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a render out of slots hands over the readbacks it waited for, so frames whose readbacks finish only under that wait still reach the file, in order", SlowReadbacks),
    };

    sealed class Readback
    {
        public required byte Index;
        public bool Done;
    }

    /// <summary>
    /// Every readback stays in flight until the render waits on all of them, as when the GPU falls a few frames behind: the
    /// render must not then wait on the writer for a frame nobody hands over.
    /// </summary>
    static void SlowReadbacks()
    {
        const int Width = 4, Height = 2, Frames = 20;
        string path = Path.Combine(Path.GetTempPath(), $"video-frames-{Guid.NewGuid():N}.rgb");
        VideoFrames<Readback>? queue = null;
        try
        {
            var asked = new List<Readback>();
            queue = new VideoFrames<Readback>(path, Width, Height, r => r.Done, r => false, (r, rgba) => Array.Fill(rgba, r.Index),
                () => asked.ForEach(r => r.Done = true));
            var render = Task.Run(() =>
            {
                for (int i = 0; i < Frames; i++)
                {
                    queue.Collect();
                    queue.Reserve();
                    var readback = new Readback { Index = (byte)i };
                    asked.Add(readback);
                    queue.Add(readback);
                }

                queue.Finish();
            });
            Expect(render.Wait(TimeSpan.FromSeconds(10)), $"the render reserved all {Frames} frames without waiting forever");
            Expect(SpinWait.SpinUntil(() => !queue.Writing, TimeSpan.FromSeconds(10)), "the writer finished");
            var raw = File.ReadAllBytes(path);
            int frameBytes = Width * Height * VideoRules.BytesPerPixel;
            Expect(queue.Written == Frames && raw.Length == Frames * frameBytes && queue.Problem is null, $"{queue.Written} frames written, {raw.Length} bytes, problem {queue.Problem ?? "none"}");
            Expect(Enumerable.Range(0, Frames).All(f => raw.Skip(f * frameBytes).Take(frameBytes).All(b => b == f)), "each frame in the file is the one asked for at its place");
        }
        finally
        {
            if (queue?.Writing != true)
            {
                File.Delete(path);
            }
        }
    }
}
