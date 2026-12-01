using Bitmap = Android.Graphics.Bitmap;
using BitmapFactory = Android.Graphics.BitmapFactory;

namespace SurfPlay;

public static class BrowserBackground
{
    public const string ModeKey = "browser_bg_mode";
    public const string ColorKey = "browser_bg_color";
    public const string FileKey = "browser_bg_file";
    public const string WallpaperKey = "browser_bg_wallpaper";
    const string LegacyFile = "browser_bg.jpg";

    public static readonly (string Name, string Asset, string Hint)[] BuiltInWallpapers =
    {
        ("Aurora", "wallpaper_aurora", "Soft violet and blue light"),
        ("Peach", "wallpaper_peach", "Warm peach and cream"),
        ("Ocean", "wallpaper_ocean", "Calm blue gradients"),
        ("Mist", "wallpaper_mist", "Quiet grey and sky tones"),
        ("Prism", "wallpaper_prism", "Soft violet, teal and rose light"),
        ("Botanical", "wallpaper_botanical", "Calm green and warm natural tones"),
        ("Ember", "wallpaper_ember", "Warm coral and sunset gradients")
    };
    const int MaxEdge = 1440;

    public static string ImagePath
    {
        get
        {
            var name = Preferences.Get(FileKey, "");
            if (string.IsNullOrEmpty(name)) name = LegacyFile;
            return Path.Combine(FileSystem.AppDataDirectory, name);
        }
    }

    static readonly (string Name, string Hex, string About)[] Presets =
    {
        ("Soft blue", "#DCE8FF", "Light sky blue"), ("Mint", "#D8F3EA", "Light fresh green"), ("Peach", "#FFE6D5", "Light orange-pink"),
        ("Lavender", "#E6DEFF", "Light purple"), ("Rose", "#FFDDE6", "Light pink"), ("Sand", "#F3EBD9", "Light beige"),
        ("Slate", "#2B3245", "Dark blue-grey"), ("Midnight", "#10111A", "Almost black navy"), ("Forest", "#1F3A2E", "Dark green")
    };

    public static async Task ChooseAsync(Page page)
    {
        var options = new[] { "Default", "Built-in wallpapers", "Choose a colour", "Choose a picture", "Cancel" };
        var k = await PremiumDialog.ChooseAsync(page, "Start screen appearance", "Choose a background for your browser start screen.", options, 4);
        if (k < 0 || k >= 4) return;
        switch (options[k])
        {
            case "Default":
                Preferences.Set(ModeKey, 0);
                break;
            case "Built-in wallpapers":
                if (!await ChooseWallpaperAsync(page)) return;
                break;
            case "Choose a colour":
                if (!await ChooseColorAsync(page)) return;
                break;
            case "Choose a picture":
                if (!await ChoosePictureAsync()) return;
                break;
        }
        Apply();
        AppToast.Show("Start screen appearance updated.", ToastKind.Success);
    }

    static async Task<bool> ChooseWallpaperAsync(Page page)
    {
        string? selected = null;
        try
        {
            await Sheet.Show(page, "Choose a wallpaper", close =>
            {
                var list = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(4, 2) };
                foreach (var item in BuiltInWallpapers)
                {
                    var asset = item.Asset + (ThemePalette.IsDark ? "_dark" : "_light");
                    var preview = new Image { Source = asset, Aspect = Aspect.AspectFill, HeightRequest = 104 };
                    var imageFrame = new Border { StrokeThickness = 0, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 15 }, Content = preview };
                    var name = new Label { Text = item.Name, FontSize = 14, FontAttributes = FontAttributes.Bold };
                    Tokens.Themed(name, Label.TextColorProperty, "TextLight", "TextDark");
                    var hint = new Label { Text = item.Hint, FontSize = 11, TextColor = Tokens.Get("MutedLight") };
                    var card = new Border { Padding = 8, StrokeThickness = 1, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 19 }, Content = new VerticalStackLayout { Spacing = 6, Children = { imageFrame, name, hint } } };
                    Tokens.Themed(card, Border.BackgroundColorProperty, "SurfaceLight", "SurfaceDark");
                    Tokens.ThemedBrush(card, Border.StrokeProperty, "BorderLight", "BorderDark");
                    var tap = new TapGestureRecognizer();
                    tap.Tapped += async (_, _) => { if (selected != null) return; selected = item.Asset; await close(); };
                    card.GestureRecognizers.Add(tap);
                    list.Add(card);
                }
                return list;
            }, subtitle: "A few calm, lightweight wallpapers designed for SurfPlay.");
        }
        catch { return false; }
        if (selected == null) return false;
        Preferences.Set(WallpaperKey, selected);
        Preferences.Set(ModeKey, 3);
        return true;
    }

    public static void Apply() => MainThread.BeginInvokeOnMainThread(() =>
    {
        App.BrowserPage?.ApplyGradient(force: true);
        App.Home?.ApplyBackground();
    });

    static async Task<bool> ChooseColorAsync(Page page)
    {
        string? chosenHex = null;
        await Task.Delay(250);
        try
        {
        await Sheet.Show(page, "Browser background colour", close =>
        {
            var list = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(6, 2) };
            foreach (var preset in Presets)
            {
                var swatchColor = Color.FromArgb(preset.Hex);
                var swatch = new Border
                {
                    WidthRequest = 38, HeightRequest = 38,
                    Stroke = Color.FromArgb("#33000000"), StrokeThickness = 1,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 13 },
                    BackgroundColor = swatchColor,
                    VerticalOptions = LayoutOptions.Center
                };
                var name = new Label { Text = preset.Name, FontSize = 14, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
                Tokens.Themed(name, Label.TextColorProperty, "TextLight", "TextDark");
                var hint = new Label { Text = preset.About + "  ·  " + preset.Hex, FontSize = 11, VerticalOptions = LayoutOptions.Center };
                Tokens.Themed(hint, Label.TextColorProperty, "MutedLight", "MutedDark");
                var labels = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { name, hint } };
                var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(10, 8), ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
                row.Add(swatch, 0, 0);
                row.Add(labels, 1, 0);
                row.Add(new Label { Text = "›", FontSize = 24, VerticalOptions = LayoutOptions.Center, TextColor = Tokens.Get("MutedLight") }, 2, 0);
                var card = new Border
                {
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 17 },
                    Stroke = Colors.Transparent,
                    BackgroundColor = ThemePalette.IsDark ? Tokens.Get("SurfaceDark") : Tokens.Get("SurfaceLight"),
                    Content = row
                };
                var tap = new TapGestureRecognizer();
                tap.Tapped += async (_, _) =>
                {
                    if (chosenHex != null) return;
                    chosenHex = preset.Hex;
                    await close();
                };
                card.GestureRecognizers.Add(tap);
                list.Add(card);
            }
            return list;
        }, subtitle: "Choose a visible colour sample; no colour names to memorize.");
        }
        catch (Exception) { return false; }
        if (chosenHex == null) return false;

        await Task.Delay(150);
        Preferences.Set(ColorKey, chosenHex);
        Preferences.Set(ModeKey, 1);
        try { ThemePalette.Accent = Color.FromArgb(chosenHex); } catch { }
        return true;
    }

    static async Task<bool> ChoosePictureAsync()
    {
        try
        {
            var photo = await MediaPicker.Default.PickPhotoAsync(new MediaPickerOptions { Title = "Choose a background" });
            if (photo == null) return false;
            var name = "browser_bg_" + DateTime.UtcNow.Ticks.ToString("x") + ".jpg";
            var target = Path.Combine(FileSystem.AppDataDirectory, name);
            await using (var input = await photo.OpenReadAsync())
            {
                var ok = await Task.Run(() => SaveScaled(input, target));
                if (!ok) { AppToast.Show("Could not load that picture.", ToastKind.Error); return false; }
            }
            var previous = Preferences.Get(FileKey, "");
            Preferences.Set(FileKey, name);
            Preferences.Set(ModeKey, 2);
            ThemePalette.SetFromImageFile(target);
            DeleteOldPictures(keep: name);
            _ = previous;
            return true;
        }
        catch (Exception)
        {
            AppToast.Show("Could not load that picture.", ToastKind.Error);
            return false;
        }
    }

    static bool SaveScaled(Stream input, string target)
    {
        Bitmap? bmp = null, scaled = null;
        try
        {
            using var ms = new MemoryStream();
            input.CopyTo(ms);
            var data = ms.ToArray();
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeByteArray(data, 0, data.Length, bounds);
            if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) return false;
            var sample = 1;
            while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= MaxEdge) sample *= 2;
            bmp = BitmapFactory.DecodeByteArray(data, 0, data.Length, new BitmapFactory.Options { InSampleSize = sample });
            if (bmp == null) return false;
            var big = Math.Max(bmp.Width, bmp.Height);
            if (big > MaxEdge)
            {
                var f = (float)MaxEdge / big;
                scaled = Bitmap.CreateScaledBitmap(bmp, Math.Max(1, (int)(bmp.Width * f)), Math.Max(1, (int)(bmp.Height * f)), true);
            }
            var tmp = target + ".tmp";
            using (var fs = File.Create(tmp)) (scaled ?? bmp).Compress(Bitmap.CompressFormat.Jpeg!, 90, fs);
            File.Move(tmp, target, true);
            return true;
        }
        catch { return false; }
        finally { scaled?.Dispose(); bmp?.Dispose(); }
    }

    static void DeleteOldPictures(string keep)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(FileSystem.AppDataDirectory, "browser_bg*.jpg"))
                if (!string.Equals(Path.GetFileName(f), keep, StringComparison.Ordinal)) { try { File.Delete(f); } catch { } }
        }
        catch { }
    }

    public readonly record struct Backdrop(double Luminance, bool Busy);

    const double Crossover = 0.205;

    public static bool UsesLightText(Backdrop b) => b.Luminance < Crossover;

    public static double RelativeLuminance(Color c)
    {
        static double Lin(float v) => v <= 0.03928f ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(c.Red) + 0.7152 * Lin(c.Green) + 0.0722 * Lin(c.Blue);
    }

    static (string Path, long Stamp, double Lum)? _pictureCache;

    public static double PictureLuminance(string path)
    {
        try
        {
            var stamp = new FileInfo(path).LastWriteTimeUtc.Ticks;
            if (_pictureCache is { } c && c.Path == path && c.Stamp == stamp) return c.Lum;
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFile(path, bounds);
            var sample = 1;
            while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= 96) sample *= 2;
            using var bmp = BitmapFactory.DecodeFile(path, new BitmapFactory.Options { InSampleSize = sample });
            if (bmp == null) return 0.4;
            double sum = 0; var n = 0;
            var step = Math.Max(1, Math.Min(bmp.Width, bmp.Height) / 24);
            for (var y = 0; y < bmp.Height; y += step)
                for (var x = 0; x < bmp.Width; x += step)
                {
                    var p = bmp.GetPixel(x, y);
                    sum += RelativeLuminance(Color.FromRgb(Android.Graphics.Color.GetRedComponent(p), Android.Graphics.Color.GetGreenComponent(p), Android.Graphics.Color.GetBlueComponent(p)));
                    n++;
                }
            var lum = n == 0 ? 0.4 : sum / n;
            _pictureCache = (path, stamp, lum);
            return lum;
        }
        catch { return 0.4; }
    }
}
