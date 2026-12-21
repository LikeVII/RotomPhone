#pragma warning disable CA1422, CS0618, CA1416 // camera2 session creation and DefaultDisplay are deprecated but work on every supported version
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Hardware.Camera2;
using Android.Media;
using Android.OS;
using Android.Runtime;
using Android.Provider;
using Android.Util;
using Android.Views;
using Android.Widget;
using PKForge.App.Services;
using Xamarin.Google.MLKit.Vision.Common;
using Xamarin.Google.MLKit.Vision.Text;
using Xamarin.Google.MLKit.Vision.Text.Latin;
using Color = Android.Graphics.Color;
using View = Android.Views.View;

namespace PKForge.App;

/// <summary>
/// The automatic counter, running with the app closed: a foreground service that films the console with the back camera, reads the
/// text on the screen (ML Kit, on the phone, no internet) and counts an encounter when one of the keywords shows up.
/// A small floating window shows the count and lets the user correct it.
/// </summary>
[Service(Exported = false, ForegroundServiceType = (ForegroundService)CameraType)]
public sealed class AutoCounterService : Service
{
    private const int CameraType = 64; // foregroundServiceType "camera"
    private const string ChannelId = "autocounter";
    private const int NotificationId = 4202;
    private const long ReadEveryMs = 700;

    private HandlerThread? _thread;
    private Handler? _handler;
    private Handler? _main;
    private CameraDevice? _device;
    private CameraCaptureSession? _session;
    private ImageReader? _reader;
    private ITextRecognizer? _recognizer;
    private int _sensorRotation;
    private long _lastRead;
    private volatile bool _busy;
    private IWindowManager? _windows;
    private LinearLayout? _floating;
    private TextView? _countView;
    private TextView? _nameView;
    private WindowManagerLayoutParams? _floatingParams;

    public static bool IsRunning { get; private set; }

    /// <summary>Why the camera could not start, for the screen.</summary>
    public static string? Problem { get; private set; }

    public static bool CanDrawOverStuff(Context context) => !OperatingSystem.IsAndroidVersionAtLeast(23) || Settings.CanDrawOverlays(context);

    public static void Begin(Context context)
    {
        if (IsRunning) return;
        Problem = null;
        var intent = new Intent(context, typeof(AutoCounterService));
        if (OperatingSystem.IsAndroidVersionAtLeast(26)) context.StartForegroundService(intent);
        else context.StartService(intent);
    }

    public static void End(Context context)
    {
        context.StopService(new Intent(context, typeof(AutoCounterService)));
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, [GeneratedEnum] StartCommandFlags flags, int startId)
    {
        var notification = Build();
        if (OperatingSystem.IsAndroidVersionAtLeast(34)) StartForeground(NotificationId, notification, (ForegroundService)CameraType);
        else StartForeground(NotificationId, notification);
        if (IsRunning) return StartCommandResult.Sticky;
        IsRunning = true;
        _main = new Handler(Looper.MainLooper!);
        _thread = new HandlerThread("auto-counter");
        _thread.Start();
        _handler = new Handler(_thread.Looper!);
        _recognizer = TextRecognition.GetClient(TextRecognizerOptions.DefaultOptions);
        AutoCounter.Counted += OnCounted;
        ShowFloating();
        OpenCamera();
        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        IsRunning = false;
        AutoCounter.Counted -= OnCounted;
        CloseCamera();
        try { _recognizer?.Close(); } catch (Exception) { /* already closed */ }
        _recognizer = null;
        _thread?.QuitSafely();
        _thread = null;
        HideFloating();
        base.OnDestroy();
    }

    // ---- camera -----------------------------------------------------------------------------------------------------------------

    private void OpenCamera()
    {
        try
        {
            if (GetSystemService(CameraService) is not CameraManager manager) throw new InvalidOperationException("Pas de caméra.");
            string? back = null;
            foreach (var id in manager.GetCameraIdList())
            {
                var facing = manager.GetCameraCharacteristics(id).Get(CameraCharacteristics.LensFacing);
                if (facing is Java.Lang.Integer value && value.IntValue() == (int)LensFacing.Back) { back = id; break; }
            }
            back ??= manager.GetCameraIdList().FirstOrDefault() ?? throw new InvalidOperationException("Aucune caméra trouvée.");
            var orientation = manager.GetCameraCharacteristics(back).Get(CameraCharacteristics.SensorOrientation);
            _sensorRotation = orientation is Java.Lang.Integer o ? o.IntValue() : 90;
            _reader = ImageReader.NewInstance(1920, 1080, ImageFormatType.Yuv420888, 2)!;
            _reader.SetOnImageAvailableListener(new ImageListener(this), _handler);
            manager.OpenCamera(back, new DeviceCallback(this), _handler);
        }
        catch (Exception error)
        {
            Fail($"La caméra ne s'ouvre pas : {error.Message}");
        }
    }

    private bool _retryPending;

    /// <summary>The camera was refused or cut: say so in the floating window and try again shortly (the service stays up).</summary>
    private void Fail(string message)
    {
        Problem = message;
        AppLog.Warn("autocounter", message);
        _main?.Post(UpdateFloating);
        if (_retryPending || !IsRunning) return;
        _retryPending = true;
        _main?.PostDelayed(() =>
        {
            _retryPending = false;
            if (!IsRunning) return;
            CloseCamera();
            OpenCamera();
        }, 2000);
    }

    private void CloseCamera()
    {
        try { _session?.Close(); } catch (Exception) { /* already closed */ }
        try { _device?.Close(); } catch (Exception) { /* already closed */ }
        try { _reader?.Close(); } catch (Exception) { /* already closed */ }
        _session = null;
        _device = null;
        _reader = null;
        _busy = false;
    }

    private sealed class DeviceCallback(AutoCounterService owner) : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera)
        {
            owner._device = camera;
            try
            {
                var surface = owner._reader!.Surface!;
                camera.CreateCaptureSession([surface], new SessionCallback(owner), owner._handler);
            }
            catch (Exception error) { owner.Fail($"La caméra ne démarre pas : {error.Message}"); }
        }

        public override void OnDisconnected(CameraDevice camera) => owner.Fail("La caméra a été coupée (une autre app l'utilise ?).");

        public override void OnError(CameraDevice camera, [GeneratedEnum] CameraError error) => owner.Fail($"Erreur de caméra : {error}.");
    }

    private sealed class SessionCallback(AutoCounterService owner) : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session)
        {
            owner._session = session;
            Problem = null;
            owner._main?.Post(owner.UpdateFloating);
            try
            {
                var request = owner._device!.CreateCaptureRequest(CameraTemplate.Preview)!;
                request.AddTarget(owner._reader!.Surface!);
                request.Set(CaptureRequest.ControlAfMode!, (int)ControlAFMode.ContinuousPicture);
                session.SetRepeatingRequest(request.Build()!, null, owner._handler);
            }
            catch (Exception error) { owner.Fail($"La caméra ne démarre pas : {error.Message}"); }
        }

        public override void OnConfigureFailed(CameraCaptureSession session) => owner.Fail("La caméra n'a pas pu être configurée.");
    }

    // ---- reading ----------------------------------------------------------------------------------------------------------------

    private int RotationDegrees()
    {
        var display = (GetSystemService(WindowService) as IWindowManager)?.DefaultDisplay;
        var turned = display?.Rotation switch { SurfaceOrientation.Rotation90 => 90, SurfaceOrientation.Rotation180 => 180, SurfaceOrientation.Rotation270 => 270, _ => 0 };
        return (_sensorRotation - turned + 360) % 360;
    }

    private sealed class ImageListener(AutoCounterService owner) : Java.Lang.Object, ImageReader.IOnImageAvailableListener
    {
        public void OnImageAvailable(ImageReader? reader)
        {
            var image = reader?.AcquireLatestImage();
            if (image is null) return;
            var now = SystemClock.ElapsedRealtime();
            if (owner._busy || now - owner._lastRead < ReadEveryMs || owner._recognizer is null)
            {
                image.Close();
                return;
            }
            owner._busy = true;
            owner._lastRead = now;
            try
            {
                var input = InputImage.FromMediaImage(image, owner.RotationDegrees());
                var done = new ReadDone(owner, image);
                owner._recognizer.Process(input).AddOnSuccessListener(done).AddOnFailureListener(done);
            }
            catch (Exception error)
            {
                AppLog.Warn("autocounter", $"Reading failed: {error.Message}");
                image.Close();
                owner._busy = false;
            }
        }
    }

    private sealed class ReadDone(AutoCounterService owner, Android.Media.Image image) : Java.Lang.Object,
        Android.Gms.Tasks.IOnSuccessListener, Android.Gms.Tasks.IOnFailureListener
    {
        private bool _finished;

        private void Finish()
        {
            if (_finished) return;
            _finished = true;
            try { image.Close(); } catch (Exception) { /* closed */ }
            owner._busy = false;
        }

        // The binding hides Text.getText() behind a name that clashes with the class, so it is called directly.
        private static string TextOf(Java.Lang.Object text)
        {
            var method = JNIEnv.GetMethodID(text.Class.Handle, "getText", "()Ljava/lang/String;");
            var value = JNIEnv.CallObjectMethod(text.Handle, method);
            return JNIEnv.GetString(value, JniHandleOwnership.TransferLocalRef) ?? "";
        }

        public void OnSuccess(Java.Lang.Object? result)
        {
            try
            {
                if (result is Xamarin.Google.MLKit.Vision.Text.Text text)
                {
                    var counted = AutoCounter.Read(TextOf(text));
                    if (counted) owner._main?.Post(owner.Flash);
                }
            }
            catch (Exception error) { AppLog.Warn("autocounter", $"Counting failed: {error.Message}"); }
            finally { Finish(); }
        }

        public void OnFailure(Java.Lang.Exception e)
        {
            AppLog.Warn("autocounter", $"Reading failed: {e.Message}");
            Finish();
        }
    }

    // ---- floating window --------------------------------------------------------------------------------------------------------

    private void OnCounted() => _main?.Post(UpdateFloating);

    private int Dp(float value) => (int)TypedValue.ApplyDimension(ComplexUnitType.Dip, value, Resources!.DisplayMetrics);

    private void ShowFloating()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26) || !CanDrawOverStuff(this)) return;
        try
        {
            _windows = GetSystemService(WindowService) as IWindowManager;
            var box = new GradientDrawable();
            box.SetColor(Color.ParseColor("#E61B1F2A"));
            box.SetCornerRadius(Dp(16));
            _floating = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
            _floating.SetGravity(GravityFlags.Center);
            _floating.Background = box;
            _floating.SetPadding(Dp(6), Dp(4), Dp(6), Dp(4));
            _nameView = new TextView(this) { Text = "" };
            _nameView.SetTextColor(Color.ParseColor("#9AA3B5"));
            _nameView.SetTextSize(ComplexUnitType.Sp, 10);
            _countView = new TextView(this);
            _countView.SetTextColor(Color.White);
            _countView.SetTextSize(ComplexUnitType.Sp, 22);
            _countView.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            _countView.SetPadding(Dp(8), 0, Dp(8), 0);
            var minus = MakeButton("−", () => AutoCounter.Add(-1));
            var plus = MakeButton("+", () => AutoCounter.Add(1));
            var middle = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
            middle.SetGravity(GravityFlags.Center);
            middle.AddView(_nameView);
            middle.AddView(_countView);
            _floating.AddView(minus);
            _floating.AddView(middle);
            _floating.AddView(plus);
            _floatingParams = new WindowManagerLayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, WindowManagerTypes.ApplicationOverlay,
                WindowManagerFlags.NotFocusable, Format.Translucent)
            { Gravity = GravityFlags.Top | GravityFlags.Start, X = Dp(16), Y = Dp(120) };
            Drag(middle);
            _windows?.AddView(_floating, _floatingParams);
            UpdateFloating();
        }
        catch (Exception error)
        {
            AppLog.Warn("autocounter", $"Floating window: {error.Message}");
            _floating = null;
        }
    }

    private TextView MakeButton(string label, Action action)
    {
        var view = new TextView(this) { Text = label, Gravity = GravityFlags.Center };
        view.SetTextColor(Color.White);
        view.SetTextSize(ComplexUnitType.Sp, 22);
        view.SetPadding(Dp(12), Dp(4), Dp(12), Dp(4));
        view.Click += (_, _) => action();
        return view;
    }

    /// <summary>Drag the window by its number; a tap on it reopens the app.</summary>
    private void Drag(View handle)
    {
        float startX = 0, startY = 0;
        int originX = 0, originY = 0;
        var moved = false;
        handle.Touch += (_, e) =>
        {
            var motion = e.Event;
            if (motion is null || _floatingParams is null) return;
            switch (motion.Action)
            {
                case MotionEventActions.Down:
                    startX = motion.RawX; startY = motion.RawY; originX = _floatingParams.X; originY = _floatingParams.Y; moved = false;
                    e.Handled = true;
                    break;
                case MotionEventActions.Move:
                    if (Math.Abs(motion.RawX - startX) > 12 || Math.Abs(motion.RawY - startY) > 12) moved = true;
                    _floatingParams.X = originX + (int)(motion.RawX - startX);
                    _floatingParams.Y = originY + (int)(motion.RawY - startY);
                    if (_floating is not null) _windows?.UpdateViewLayout(_floating, _floatingParams);
                    e.Handled = true;
                    break;
                case MotionEventActions.Up:
                    if (!moved) OpenApp();
                    e.Handled = true;
                    break;
            }
        };
    }

    private void OpenApp()
    {
        var open = PackageManager?.GetLaunchIntentForPackage(PackageName ?? "");
        if (open is null) return;
        open.AddFlags(ActivityFlags.NewTask | ActivityFlags.ReorderToFront);
        StartActivity(open);
    }

    private void UpdateFloating()
    {
        var hunt = AutoCounter.Hunt;
        if (_countView is not null) _countView.Text = (hunt?.Encounters ?? 0).ToString();
        if (_nameView is not null) _nameView.Text = Problem is null ? hunt?.Name ?? "" : "⚠ caméra occupée…";
        if (GetSystemService(NotificationService) is NotificationManager manager) manager.Notify(NotificationId, Build());
    }

    private void Flash()
    {
        UpdateFloating();
        if (_countView is null) return;
        _countView.SetTextColor(Color.ParseColor("#7CF29B"));
        _main?.PostDelayed(() => _countView?.SetTextColor(Color.White), 800);
    }

    private void HideFloating()
    {
        try { if (_floating is not null) _windows?.RemoveView(_floating); }
        catch (Exception) { /* already gone */ }
        _floating = null;
    }

    // ---- notification -----------------------------------------------------------------------------------------------------------

    private Notification Build()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && GetSystemService(NotificationService) is NotificationManager manager
            && manager.GetNotificationChannel(ChannelId) is null)
        {
            var channel = new NotificationChannel(ChannelId, "Compteur automatique", NotificationImportance.Low) { Description = "Garde le compteur automatique en marche." };
            channel.SetShowBadge(false);
            manager.CreateNotificationChannel(channel);
        }
        var open = PackageManager?.GetLaunchIntentForPackage(PackageName ?? "");
        var tap = open is null ? null : PendingIntent.GetActivity(this, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var builder = OperatingSystem.IsAndroidVersionAtLeast(26) ? new Notification.Builder(this, ChannelId) : new Notification.Builder(this);
        var hunt = AutoCounter.Hunt;
        builder.SetContentTitle("Compteur automatique en marche");
        builder.SetContentText(hunt is null ? "Aucune chasse choisie" : $"{hunt.Name} : {hunt.Encounters} rencontres");
        builder.SetSmallIcon(ApplicationInfo?.Icon ?? 0);
        builder.SetOngoing(true);
        builder.SetOnlyAlertOnce(true);
        if (tap is not null) builder.SetContentIntent(tap);
        return builder.Build()!;
    }
}
