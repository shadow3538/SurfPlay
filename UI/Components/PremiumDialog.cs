using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public static class PremiumDialog
{
    static bool Dark => ThemePalette.IsDark;
    static Color Surface => Tokens.Get(Dark ? "SurfaceDark" : "SurfaceLight");
    static Color Text => Tokens.Get(Dark ? "TextDark" : "TextLight");
    static Color Muted => Tokens.Get(Dark ? "MutedDark" : "MutedLight");
    static Color Elevated => Tokens.Get(Dark ? "ElevatedDark" : "ElevatedLight");
    static Color BorderCol => Tokens.Get(Dark ? "BorderDark" : "BorderLight");

    public static async Task<bool> ConfirmAsync(Page host, string title, string message, string accept = "Continue", string cancel = "Cancel", bool destructive = false)
        => await ShowAsync(host, title, message, new[] { cancel, accept }, 0, destructive ? 1 : -1) == 1;

    public static async Task InfoAsync(Page host, string title, string message, string ok = "Got it")
    {
        await ShowAsync(host, title, message, new[] { ok }, 0, -1);
    }

    public static Task<int> ChooseAsync(Page host, string title, string message, IReadOnlyList<string> options, int cancelIndex = -1)
        => ShowAsync(host, title, message, options, cancelIndex, -1);

    public static async Task<string?> PromptAsync(Page host, string title, string message, string accept = "Save", string cancel = "Cancel",
        string placeholder = "", int maxLength = 256, Keyboard? keyboard = null, string? initialValue = null)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = false;
        var nav = host.Navigation;
        var entry = new Entry
        {
            Placeholder = placeholder, Text = initialValue ?? string.Empty, MaxLength = maxLength,
            Keyboard = keyboard ?? Keyboard.Default, ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
            TextColor = Text, PlaceholderColor = Muted, BackgroundColor = Elevated,
            Margin = new Thickness(0, 4)
        };
        var actions = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        var page = new ContentPage { BackgroundColor = Colors.Transparent };
        var root = new Grid { BackgroundColor = Color.FromArgb("#88090B14"), Opacity = 0 };
        var card = new Border
        {
            Stroke = BorderCol, StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 30 }, BackgroundColor = Surface,
            Padding = new Thickness(22, 20), Margin = new Thickness(22),
            VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Fill,
            Shadow = new Shadow { Brush = Brush.Black, Opacity = .22f, Radius = 24, Offset = new Point(0, 10) },
            Content = new VerticalStackLayout { Spacing = 12, Children =
            {
                new Label { Text = title, FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = Text },
                new Label { Text = message, FontSize = 14, TextColor = Muted }, entry, actions
            }}
        };
        root.Add(card); page.Content = root;
        var cancelButton = new Button { Text = cancel, HeightRequest = 46, CornerRadius = 15, BackgroundColor = Elevated, TextColor = Text, FontSize = 14 };
        var acceptButton = new Button { Text = accept, HeightRequest = 46, CornerRadius = 15, BackgroundColor = Tokens.Get("Accent"), TextColor = Tokens.On(Tokens.Get("Accent")), FontSize = 14, FontAttributes = FontAttributes.Bold };
        actions.Add(cancelButton, 0, 0); actions.Add(acceptButton, 1, 0);
        async Task CloseAsync()
        {
            if (closing) { await closed.Task; return; }
            closing = true;
            try
            {
                await Task.WhenAll(root.FadeTo(0, 260, Easing.CubicIn), card.TranslateTo(0, 18, 260, Easing.CubicIn));
                if (nav.ModalStack.Contains(page)) await nav.PopModalAsync(false);
            }
            catch { }
            finally { closed.TrySetResult(); }
        }
        cancelButton.Clicked += async (_, _) => { if (!tcs.Task.IsCompleted) tcs.TrySetResult(null); await CloseAsync(); };
        acceptButton.Clicked += async (_, _) => { if (!tcs.Task.IsCompleted) tcs.TrySetResult(entry.Text ?? string.Empty); await CloseAsync(); };
        var outside = new TapGestureRecognizer();
        outside.Tapped += async (_, _) => { if (!tcs.Task.IsCompleted) tcs.TrySetResult(null); await CloseAsync(); };
        root.GestureRecognizers.Add(outside);
        card.GestureRecognizers.Add(new TapGestureRecognizer());
        try
        {
            card.TranslationY = 20; card.Scale = .98;
            await nav.PushModalAsync(page, false);
            await Task.WhenAll(root.FadeTo(1, 340, Easing.CubicOut), card.TranslateTo(0, 0, 420, Easing.CubicOut), card.ScaleTo(1, 420, Easing.CubicOut));
            entry.Focus();
            var result = await tcs.Task;
            await closed.Task;
            return result;
        }
        catch { return null; }
    }

    static async Task<int> ShowAsync(Page host, string title, string message, IReadOnlyList<string> actions, int cancelIndex, int dangerIndex)
    {
        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = false;
        var nav = host.Navigation;
        var titleLabel = new Label { Text = title, FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = Text };
        var messageLabel = new Label { Text = message, FontSize = 14, TextColor = Muted, LineBreakMode = LineBreakMode.WordWrap };
        var actionStack = new VerticalStackLayout { Spacing = 8 };
        var page = new ContentPage { BackgroundColor = Colors.Transparent };
        var card = new Border
        {
            Stroke = BorderCol, StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 30 }, BackgroundColor = Surface,
            Padding = new Thickness(22, 20), Margin = new Thickness(22),
            VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Fill,
            Shadow = new Shadow { Brush = Brush.Black, Opacity = .22f, Radius = 24, Offset = new Point(0, 10) },
            Content = new VerticalStackLayout { Spacing = 14, Children = { titleLabel, messageLabel, actionStack } }
        };
        var root = new Grid { BackgroundColor = Color.FromArgb("#88090B14"), Opacity = 0, Children = { card } };
        page.Content = root;
        for (var i = 0; i < actions.Count; i++)
        {
            var index = i;
            var isCancel = i == cancelIndex;
            var isDanger = i == dangerIndex;
            var button = new Button
            {
                Text = actions[i], HeightRequest = 48, CornerRadius = 16, FontSize = 15,
                FontAttributes = FontAttributes.Bold, BorderWidth = 0,
                BackgroundColor = isDanger ? Color.FromArgb("#D94A55") : isCancel ? Elevated : Tokens.Get("Accent"),
                TextColor = isCancel ? Text : (isDanger ? Colors.White : Tokens.On(Tokens.Get("Accent")))
            };
            button.Clicked += async (_, _) =>
            {
                if (tcs.Task.IsCompleted) return;
                tcs.TrySetResult(index);
                await CloseAsync();
            };
            actionStack.Add(button);
        }
        async Task CloseAsync()
        {
            if (closing) { await closed.Task; return; }
            closing = true;
            try
            {
                await Task.WhenAll(root.FadeTo(0, 260, Easing.CubicIn), card.TranslateTo(0, 18, 260, Easing.CubicIn), card.ScaleTo(.98, 260, Easing.CubicIn));
                if (nav.ModalStack.Contains(page)) await nav.PopModalAsync(false);
            }
            catch { }
            finally { closed.TrySetResult(); }
        }
        var outside = new TapGestureRecognizer();
        outside.Tapped += async (_, _) => { if (!tcs.Task.IsCompleted) tcs.TrySetResult(cancelIndex >= 0 ? cancelIndex : -1); await CloseAsync(); };
        root.GestureRecognizers.Add(outside);
        card.GestureRecognizers.Add(new TapGestureRecognizer());
        try
        {
            card.TranslationY = 22; card.Scale = .98;
            await nav.PushModalAsync(page, false);
            await Task.WhenAll(root.FadeTo(1, 350, Easing.CubicOut), card.TranslateTo(0, 0, 430, Easing.CubicOut), card.ScaleTo(1, 430, Easing.CubicOut));
            var result = await tcs.Task;
            await closed.Task;
            return result;
        }
        catch { return cancelIndex >= 0 ? cancelIndex : -1; }
    }
}
