using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

internal static class NavigationChecks
{
    public static void Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), "WDImageViewer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            AddFile(directory, "photo2.PNG", 20, 2);
            AddFile(directory, "photo10.png", 1, 3);
            AddFile(directory, "shot.jpg", 20, 1);
            AddFile(directory, "frame.jpeg", 5, 2);
            AddFile(directory, "clip.GIF", 40, 4);
            AddFile(directory, "ignored.txt", 1, 1);
            string start = Path.Combine(directory, "photo2.png");

            CheckOrder(start, ImageSort.Name, false, "clip.GIF", "frame.jpeg", "photo2.PNG", "photo10.png", "shot.jpg");
            CheckOrder(start, ImageSort.Name, true, "shot.jpg", "photo10.png", "photo2.PNG", "frame.jpeg", "clip.GIF");
            CheckOrder(start, ImageSort.Modified, false, "shot.jpg", "frame.jpeg", "photo2.PNG", "photo10.png", "clip.GIF");
            CheckOrder(start, ImageSort.Modified, true, "clip.GIF", "photo10.png", "frame.jpeg", "photo2.PNG", "shot.jpg");
            CheckOrder(start, ImageSort.Size, false, "photo10.png", "frame.jpeg", "photo2.PNG", "shot.jpg", "clip.GIF");
            CheckOrder(start, ImageSort.Size, true, "clip.GIF", "photo2.PNG", "shot.jpg", "frame.jpeg", "photo10.png");
            CheckOrder(start, ImageSort.Format, false, "clip.GIF", "frame.jpeg", "shot.jpg", "photo2.PNG", "photo10.png");
            CheckOrder(start, ImageSort.Format, true, "photo2.PNG", "photo10.png", "frame.jpeg", "shot.jpg", "clip.GIF");

            var ordered = new ImageSequence(ImageFiles.ListFolder(start, ImageSort.Size, true, CancellationToken.None), start, null);
            Check(Path.GetFileName(ordered.Move(-1, false)) == "clip.GIF", "previous by size");
            Check(Path.GetFileName(ordered.Move(1, false)) == "photo2.PNG", "forward by size");
            Check(Path.GetFileName(ordered.Move(1, true)) == "shot.jpg", "slideshow uses size order");
            Check(Path.GetFileName(ordered.RemoveCurrent()) == "frame.jpeg", "deletion advances in sort order");
            Check(Path.GetFileName(ordered.Move(-1, false)) == "photo2.PNG", "deleted image skipped when going back");

            var paths = ImageFiles.ListFolder(start, null, false, CancellationToken.None);
            var shuffled = new ImageSequence(paths, start, new Random(73));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { start };
            string first = shuffled.Move(1, false);
            Check(first != null && seen.Add(first), "first shuffled image");
            Check(StringComparer.OrdinalIgnoreCase.Equals(shuffled.Move(-1, false), start), "back in shuffled order");
            Check(shuffled.Move(1, true) == first, "slideshow and manual navigation share the sequence");
            for (int i = 2; i < paths.Count; i++)
                Check(seen.Add(shuffled.Move(1, false)) && !seen.Contains(null), "shuffle visits every image once");
            Check(shuffled.Move(1, false) == null, "end without repeat");
            Check(StringComparer.OrdinalIgnoreCase.Equals(shuffled.Move(1, true), start), "repeat wraps to start");
            Check(shuffled.RemoveCurrent() == first, "deletion continues same shuffled order");

            var last = new ImageSequence(new List<string> { first, start }, start, null);
            Check(last.RemoveCurrent() == first, "deletion at the end returns to the preceding file");
            Check(last.Move(1, true) == null, "single image");
            Check(last.RemoveCurrent() == null, "deleting the only remaining file");
            Check(new ShellFiles.RecycleProgress().PreDeleteItem(0, IntPtr.Zero) < 0,
                "reject permanent deletion");
            Console.WriteLine("Sorting, shared shuffle order, and navigation after deletion passed.");
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(directory))
                File.Delete(file);
            Directory.Delete(directory);
        }
    }

    private static void AddFile(string directory, string name, int size, int day)
    {
        string path = Path.Combine(directory, name);
        File.WriteAllBytes(path, new byte[size]);
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, day, 0, 0, 0, DateTimeKind.Utc));
    }

    private static void CheckOrder(string start, ImageSort sort, bool descending, params string[] expected)
    {
        var files = ImageFiles.ListFolder(start, sort, descending, CancellationToken.None);
        Check(files.Select(Path.GetFileName).SequenceEqual(expected), sort + (descending ? " descending" : " ascending"));
    }

    private static void Check(bool success, string label)
    {
        if (!success)
            throw new InvalidOperationException(label);
    }
}
