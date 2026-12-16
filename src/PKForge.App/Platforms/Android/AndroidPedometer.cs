using Android.Content;
using Android.Hardware;
using Android.Runtime;
using PKForge.App.Services;

namespace PKForge.App;

/// <summary>Asked once: the phone's step counter needs this permission from Android 10.</summary>
public class ActivityRecognitionPermission : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        [(Android.Manifest.Permission.ActivityRecognition, true)];
}

/// <summary>
/// The phone's own step counter (the hardware counts even while the app is closed). The count is cumulative since the phone
/// started, so the steps walked while the app was away come as the difference with the count seen last time.
/// </summary>
internal sealed class AndroidPedometer : Java.Lang.Object, ISensorEventListener
{
    private const string LastKey = "walker_step_counter";
    private SensorManager? _manager;

    public bool Start()
    {
        _manager = Android.App.Application.Context.GetSystemService(Context.SensorService) as SensorManager;
        var sensor = _manager?.GetDefaultSensor(SensorType.StepCounter);
        return sensor is not null && _manager!.RegisterListener(this, sensor, SensorDelay.Normal);
    }

    public void Stop() => _manager?.UnregisterListener(this);

    public void OnAccuracyChanged(Sensor? sensor, [GeneratedEnum] SensorStatus accuracy)
    {
    }

    public void OnSensorChanged(SensorEvent? e)
    {
        if (e?.Values is not { Count: > 0 } values) return;
        var total = (long)values[0];
        var last = Preferences.Default.Get(LastKey, -1L);
        Preferences.Default.Set(LastKey, total);
        if (last < 0) return;                       // first time: only the starting point
        var steps = total >= last ? total - last : total; // a smaller count means the phone restarted
        if (steps > 0) PokewalkerCore.CreditSteps((uint)Math.Min(steps, 1_000_000));
    }
}
