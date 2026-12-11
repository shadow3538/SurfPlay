using Android.Gms.Tasks;
using Xamarin.Google.MLKit.Vision.CodeScanner;

namespace SurfPlay;

// QR / barcode scan through Google's system code-scanner UI (Google Play services).
// The scanner runs in Play services, so SurfPlay needs no camera view of its own and no extra
// runtime permission, and no image leaves the device. Needs Google Play services on the phone.
static class QrScanner
{
    public static Task<string?> ScanAsync()
    {
        var tcs = new TaskCompletionSource<string?>();
        var activity = Platform.CurrentActivity;
        if (activity == null) { tcs.TrySetResult(null); return tcs.Task; }
        try
        {
            var options = new GmsBarcodeScannerOptions.Builder().Build();
            var scanner = GmsBarcodeScanning.GetClient(activity, options);
            var task = scanner.StartScan();
            task.AddOnSuccessListener(new Listener(tcs));
            task.AddOnFailureListener(new Listener(tcs));
            task.AddOnCanceledListener(new Listener(tcs));
        }
        catch (Exception ex) { tcs.TrySetException(ex); }
        return tcs.Task;
    }

    sealed class Listener : Java.Lang.Object, IOnSuccessListener, IOnFailureListener, IOnCanceledListener
    {
        readonly TaskCompletionSource<string?> _tcs;
        public Listener(TaskCompletionSource<string?> tcs) => _tcs = tcs;

        public void OnSuccess(Java.Lang.Object? result)
        {
            // Barcode.getRawValue() through its Java class: keeps this file independent of the
            // exact binding namespace of the Barcode type.
            string? raw = null;
            try
            {
                if (result != null)
                {
                    var m = result.Class.GetMethod("getRawValue");
                    raw = m?.Invoke(result)?.ToString();
                }
            }
            catch { }
            _tcs.TrySetResult(raw);
        }

        public void OnFailure(Java.Lang.Exception e) => _tcs.TrySetException(new InvalidOperationException(e.Message ?? "Scanner failed"));
        public void OnCanceled() => _tcs.TrySetResult(null);
    }
}
