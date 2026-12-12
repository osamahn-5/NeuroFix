using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using NeuroFix.Presentation;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace NeuroFix.Shell;

/// <summary>وضع مطوّر: يلتقط صورة لكل صفحة ثم يغلق التطبيق. لا يؤثر على التشغيل العادي.</summary>
internal static class DevScreenshots
{
    private const string Flag = "--screenshots";
    private const string WaitFlag = "--screenshots-wait";

    /// <summary>يرجع مجلد الإخراج إذا طُلب الوضع، وإلا null.</summary>
    public static string? TryGetOutputDir() => FindArg(Flag);

    /// <summary>وضع التصوير الخارجي: التطبيق يختار الصفحة ثم ينتظر أن تلتقطها سكربت خارجي.</summary>
    public static string? TryGetWaitDir() => FindArg(WaitFlag);

    private static string? FindArg(string flag)
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.Ordinal))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    public static async Task RunAsync(MainWindow window, string outputDir, bool externalCapture = false)
    {
        try
        {
            Directory.CreateDirectory(outputDir);
            if (externalCapture)
            {
                window.AppWindow.Move(new PointInt32(0, 0));
            }

            window.AppWindow.ResizeClient(new SizeInt32(1280, 800));
            await Task.Delay(1500);

            var frame = window.PageFrame;
            var nav = window.NavigationRoot;
            var index = 0;
            foreach (var item in NavigationCatalog.Items)
            {
                index++;
                var navigated = new TaskCompletionSource();
                void Handler(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e) => navigated.TrySetResult();
                frame.Navigated += Handler;
                try
                {
                    var target = nav.MenuItems[index - 1];
                    if (!ReferenceEquals(nav.SelectedItem, target))
                    {
                        nav.SelectedItem = target;
                        await navigated.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    }
                }
                finally
                {
                    frame.Navigated -= Handler;
                }

                await Task.Delay(1000);
                var name = string.Create(CultureInfo.InvariantCulture, $"{index:00}-{item.Key}.png");
                if (externalCapture)
                {
                    await WaitForExternalAsync(window, outputDir, name);
                }
                else
                {
                    await CaptureAsync(window, Path.Combine(outputDir, name));
                }
            }

            Environment.Exit(0);
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(outputDir);
                await File.WriteAllTextAsync(Path.Combine(outputDir, "error.txt"), ex.ToString());
            }
            catch (IOException)
            {
                // لا شيء آخر يمكن فعله
            }

            Environment.Exit(1);
        }
    }

    private static async Task WaitForExternalAsync(Window window, string dir, string pngName)
    {
        var baseName = Path.GetFileNameWithoutExtension(pngName);
        var pos = window.AppWindow.Position;
        var size = window.AppWindow.Size;
        var ready = Path.Combine(dir, baseName + ".ready");
        var done = Path.Combine(dir, baseName + ".done");
        await File.WriteAllTextAsync(ready, string.Create(CultureInfo.InvariantCulture, $"{pos.X},{pos.Y},{size.Width},{size.Height}"));
        for (var i = 0; i < 300 && !File.Exists(done); i++)
        {
            await Task.Delay(100);
        }

        if (!File.Exists(done))
        {
            throw new TimeoutException("لم تصل إشارة انتهاء التصوير الخارجي.");
        }
    }

    private static async Task CaptureAsync(Window window, string path)
    {
        var root = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(root);
        var pixels = await bitmap.GetPixelsAsync();
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth,
            (uint)bitmap.PixelHeight,
            96,
            96,
            pixels.ToArray());
        await encoder.FlushAsync();
        stream.Seek(0);
        var bytes = new byte[stream.Size];
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        await File.WriteAllBytesAsync(path, bytes);
    }
}
