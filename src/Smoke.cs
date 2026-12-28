using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Khiffa
{
    // Khiffa.exe --smoke <folder>: opens every page, saves a picture of each and exits 0, or 1 if anything broke.
    // The build runs this on a real Windows before a release goes out. It changes nothing.
    static class Smoke
    {
        public static string Folder;
        public static Exception Error;
        public static async void Walk(MainWindow w)
        {
            try
            {
                foreach (var id in new[] { "home", "goal0", "goal1", "goal2", "goal3", "goal4", "health", "play", "startup", "clean", "undo", "myths" })
                { w.Go(id); await Task.Delay(id == "health" ? 9000 : id == "clean" || id == "play" ? 3000 : 600); Shot(w, id); }
                w.PickGoals(Goal.Fps, Goal.Light, Goal.Input); await Task.Delay(700); Shot(w, "plan");
                var ask = w.AskRestorePoint(); await Task.Delay(500); Shot(w, "restore");
            }
            catch (Exception x) { Error = x; }
            if (Error != null) File.WriteAllText(Path.Combine(Folder, "error.txt"), Error.ToString());
            Application.Current.Shutdown(Error == null ? 0 : 1);
        }
        static void Shot(MainWindow w, string name)
        {
            w.UpdateLayout(); int W = (int)w.ActualWidth, H = (int)w.ActualHeight; var v = new DrawingVisual();
            var raw = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32); raw.Render((Visual)w.Content);
            // a right-to-left window renders mirrored off screen, so flip it back
            using (var c = v.RenderOpen()) { c.DrawRectangle(w.Background, null, new Rect(0, 0, W, H)); c.PushTransform(new ScaleTransform(-1, 1, W / 2.0, 0)); c.DrawImage(raw, new Rect(0, 0, W, H)); }
            var b = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32); b.Render(v);
            var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(Path.Combine(Folder, name + ".png"))) p.Save(f);
        }
    }
}
