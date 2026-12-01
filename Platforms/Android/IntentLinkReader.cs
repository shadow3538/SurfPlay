using Android.Content;

namespace SurfPlay;

public static class IntentLinkReader
{
    const string ProcessText = "android.intent.action.PROCESS_TEXT";
    const string ExtraProcessText = "android.intent.extra.PROCESS_TEXT";
    const string ConsumedExtra = "surfplay_link_consumed";

    public static List<string> Read(Intent? intent)
    {
        var found = new List<string>();
        if (intent == null) return found;

        var action = intent.Action;
        if (action != Intent.ActionSend && action != Intent.ActionSendMultiple && action != Intent.ActionView && action != ProcessText) return found;

        if (intent.GetBooleanExtra(ConsumedExtra, false)) return found;
        if ((intent.Flags & ActivityFlags.LaunchedFromHistory) != 0) return found;
        intent.PutExtra(ConsumedExtra, true);

        void AddText(string? t) { foreach (var u in LinkExtractor.ExtractFromText(t)) if (!found.Contains(u)) found.Add(u); }
        void AddUri(string? t) { var u = LinkExtractor.Normalize(t); if (u != null && !found.Contains(u)) found.Add(u); }

        try { AddText(intent.GetCharSequenceExtra(Intent.ExtraText)?.ToString()); } catch { }
        try { AddText(intent.GetCharSequenceExtra(Intent.ExtraSubject)?.ToString()); } catch { }
        try { AddText(intent.GetCharSequenceExtra(ExtraProcessText)?.ToString()); } catch { }
        try { AddUri(intent.DataString); } catch { }
        try
        {
            var clip = intent.ClipData;
            for (var i = 0; clip != null && i < clip.ItemCount; i++)
            {
                var item = clip.GetItemAt(i);
                AddText(item?.Text?.ToString());
                AddText(item?.HtmlText);
                AddUri(item?.Uri?.ToString());
            }
        }
        catch { }
        try
        {
            if (intent.GetParcelableExtra(Intent.ExtraStream) is Android.Net.Uri stream) AddUri(stream.ToString());
        }
        catch { }
        return found;
    }
}
