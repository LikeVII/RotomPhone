using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using PKForge.App.Services;

namespace PKForge.App;

/// <summary>
/// Keeps the Pokéwalker walking when the app is closed: a foreground service with a permanent notification (like a fitness
/// app). It keeps the process alive, runs the engine loop and reads the phone's step counter.
/// </summary>
[Service(Exported = false, ForegroundServiceType = (ForegroundService)HealthType)]
public sealed class WalkerService : Service
{
    private const int HealthType = 256; // foregroundServiceType "health" (Android 14)
    private const string ChannelId = "pokewalker";
    private const int NotificationId = 4201;
    private Timer? _refresh;

    public static bool IsRunning { get; private set; }

    public static void Begin(Context context)
    {
        if (IsRunning) return;
        var intent = new Intent(context, typeof(WalkerService));
        if (OperatingSystem.IsAndroidVersionAtLeast(26)) context.StartForegroundService(intent);
        else context.StartService(intent);
    }

    public static void End(Context context)
    {
        if (!IsRunning) return;
        context.StopService(new Intent(context, typeof(WalkerService)));
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, [GeneratedEnum] StartCommandFlags flags, int startId)
    {
        var notification = Build();
        if (OperatingSystem.IsAndroidVersionAtLeast(34)) StartForeground(NotificationId, notification, (ForegroundService)HealthType);
        else StartForeground(NotificationId, notification);
        IsRunning = true;
        PokewalkerRunner.Ensure();
        AndroidPedometer.Shared.Start();
        _refresh ??= new Timer(_ => Refresh(), null, 15_000, 15_000);
        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        IsRunning = false;
        _refresh?.Dispose();
        _refresh = null;
        PokewalkerCore.Flush();
        base.OnDestroy();
    }

    private void Refresh()
    {
        try
        {
            if (GetSystemService(NotificationService) is NotificationManager manager) manager.Notify(NotificationId, Build());
        }
        catch (Exception e)
        {
            AppLog.Warn("pokewalker", $"Notification: {e.Message}");
        }
    }

    private Notification Build()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && GetSystemService(NotificationService) is NotificationManager manager
            && manager.GetNotificationChannel(ChannelId) is null)
        {
            var channel = new NotificationChannel(ChannelId, "Pokéwalker", NotificationImportance.Low) { Description = "Garde le Pokéwalker en marche quand l'app est fermée." };
            channel.SetShowBadge(false);
            manager.CreateNotificationChannel(channel);
        }
        var open = PackageManager?.GetLaunchIntentForPackage(PackageName ?? "");
        var tap = open is null ? null : PendingIntent.GetActivity(this, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var builder = OperatingSystem.IsAndroidVersionAtLeast(26) ? new Notification.Builder(this, ChannelId) : new Notification.Builder(this);
        builder.SetContentTitle("Pokéwalker en marche");
        builder.SetContentText($"{PokewalkerCore.TotalSteps:N0} pas · {PokewalkerCore.Watts:N0} W");
        builder.SetSmallIcon(ApplicationInfo?.Icon ?? 0);
        builder.SetOngoing(true);
        builder.SetOnlyAlertOnce(true);
        if (tap is not null) builder.SetContentIntent(tap);
        return builder.Build()!;
    }
}
