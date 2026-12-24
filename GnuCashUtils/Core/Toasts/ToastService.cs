using System;
using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using ReactiveUI.SourceGenerators;

namespace GnuCashUtils.Core.Toasts;

public enum ToastKind
{
    Success,
    Warning,
    Error,
}

public partial class Toast : ViewModelBase
{
    public Toast(ToastKind kind, string message, string icon, TimeSpan? duration)
    {
        Kind = kind;
        Message = message;
        Icon = icon;
        Duration = duration;
    }

    public ToastKind Kind { get; }
    public string Message { get; }
    public string Icon { get; }

    /// <summary>How long before it fades on its own. Null means it stays until dismissed.</summary>
    public TimeSpan? Duration { get; }

    public bool IsSuccess => Kind == ToastKind.Success;
    public bool IsWarning => Kind == ToastKind.Warning;
    public bool IsError => Kind == ToastKind.Error;

    /// <summary>True while fading out; the view uses it to drive the opacity transition.</summary>
    [Reactive] public partial bool IsDismissing { get; set; }

    internal IDisposable? Timer { get; set; }
}

public interface IToastService
{
    ReadOnlyObservableCollection<Toast> Toasts { get; }

    /// <summary>
    /// Show a toast. Safe to call from any thread. Leave <paramref name="duration"/> null for the default
    /// auto-fade, or set <paramref name="persistent"/> to keep it until the user dismisses it.
    /// </summary>
    Toast Show(string message, ToastKind kind = ToastKind.Success, TimeSpan? duration = null,
        bool persistent = false, string? icon = null);

    void Dismiss(Toast toast);
}

public static class ToastServiceExtensions
{
    public static Toast Success(this IToastService s, string message, TimeSpan? duration = null,
        bool persistent = false) => s.Show(message, ToastKind.Success, duration, persistent);

    public static Toast Warning(this IToastService s, string message, TimeSpan? duration = null,
        bool persistent = false) => s.Show(message, ToastKind.Warning, duration, persistent);

    public static Toast Error(this IToastService s, string message, TimeSpan? duration = null,
        bool persistent = false) => s.Show(message, ToastKind.Error, duration, persistent);
}

public class ToastService : IToastService
{
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(250);

    private readonly ObservableCollection<Toast> _toasts = new();

    private readonly IScheduler _scheduler;

    /// <param name="scheduler">UI-thread scheduler for collection changes and timers. Tests pass a TestScheduler.</param>
    public ToastService(IScheduler? scheduler = null)
    {
        _scheduler = scheduler ?? RxSchedulers.MainThreadScheduler;
        Toasts = new ReadOnlyObservableCollection<Toast>(_toasts);
    }

    public ReadOnlyObservableCollection<Toast> Toasts { get; }

    public Toast Show(string message, ToastKind kind = ToastKind.Success, TimeSpan? duration = null,
        bool persistent = false, string? icon = null)
    {
        var toast = new Toast(kind, message, icon ?? DefaultIcon(kind),
            persistent ? null : duration ?? DefaultDuration);

        // Collections and bound state must be touched on the UI thread; callers may be on a background thread.
        Observable.Return(Unit.Default)
            .ObserveOn(_scheduler)
            .Subscribe(_ =>
            {
                _toasts.Add(toast);
                if (toast.Duration is { } d)
                    toast.Timer = Observable.Timer(d, _scheduler)
                        .Subscribe(_ => Dismiss(toast));
            });
        return toast;
    }

    public void Dismiss(Toast toast)
    {
        Observable.Return(Unit.Default)
            .ObserveOn(_scheduler)
            .Subscribe(_ =>
            {
                if (toast.IsDismissing || !_toasts.Contains(toast)) return;
                toast.Timer?.Dispose();
                toast.IsDismissing = true;
                // Let the fade-out transition play before removing it from the stack.
                Observable.Timer(FadeDuration, _scheduler)
                    .Subscribe(_ => _toasts.Remove(toast));
            });
    }

    private static string DefaultIcon(ToastKind kind) => kind switch
    {
        ToastKind.Success => FontAwesomeIcons.CircleCheck,
        ToastKind.Warning => FontAwesomeIcons.TriangleExclamation,
        _ => FontAwesomeIcons.CircleXmark,
    };
}
