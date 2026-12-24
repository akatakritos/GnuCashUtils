using System;
using AwesomeAssertions;
using GnuCashUtils.Core.Toasts;
using Microsoft.Reactive.Testing;

namespace GnuCashUtils.Tests.Core;

public class ToastServiceTests
{
    private readonly TestScheduler _scheduler = new();
    private readonly ToastService _svc;

    public ToastServiceTests()
    {
        _svc = new ToastService(_scheduler);
    }

    [Fact]
    public void Show_AddsToastWithIconForKind()
    {
        var t = _svc.Warning("careful");
        _scheduler.AdvanceBy(1);
        _svc.Toasts.Should().ContainSingle().Which.Should().BeSameAs(t);
        t.Icon.Should().Be(FontAwesomeIcons.TriangleExclamation);
        t.IsWarning.Should().BeTrue();
    }

    [Fact]
    public void Toasts_Stack()
    {
        _svc.Success("a");
        _svc.Error("b");
        _scheduler.AdvanceBy(1);
        _svc.Toasts.Should().HaveCount(2);
    }

    [Fact]
    public void ByDefault_FadesOutAndIsRemoved()
    {
        var t = _svc.Success("ok");
        _scheduler.AdvanceBy(1);
        _scheduler.AdvanceBy(ToastService.DefaultDuration.Ticks + 1);
        t.IsDismissing.Should().BeTrue();
        _svc.Toasts.Should().Contain(t);
        _scheduler.AdvanceBy(ToastService.FadeDuration.Ticks + 1);
        _svc.Toasts.Should().BeEmpty();
    }

    [Fact]
    public void Persistent_StaysUntilDismissed()
    {
        var t = _svc.Error("boom", persistent: true);
        _scheduler.AdvanceBy(1);
        _scheduler.AdvanceBy(TimeSpan.FromMinutes(10).Ticks);
        _svc.Toasts.Should().Contain(t);

        _svc.Dismiss(t);
        _scheduler.AdvanceBy(1);
        t.IsDismissing.Should().BeTrue();
        _scheduler.AdvanceBy(ToastService.FadeDuration.Ticks + 1);
        _svc.Toasts.Should().BeEmpty();
    }
}
