using System.Windows;
using System.Windows.Media.Animation;

namespace SteamToolkit.Shared.Animation;

/// <summary>
/// Animates a <see cref="GridLength"/>.
///
/// <para>WPF ships no built-in animation for <see cref="GridLength"/>, so a
/// <see cref="RowDefinition.Height"/> can normally only be snapped between values. This makes
/// the activity-log panel able to slide open and closed instead of jumping.</para>
///
/// <para><b>Caller responsibility.</b> After the animation completes, the caller MUST clear it
/// with <c>BeginAnimation(RowDefinition.HeightProperty, null)</c> and assign the final value
/// directly. A held animation sits above local-value precedence in WPF's property system, which
/// would silently stop a <c>GridSplitter</c> from being able to resize the row afterwards.</para>
/// </summary>
public sealed class GridLengthAnimation : AnimationTimeline
{
    public static readonly DependencyProperty FromProperty =
        DependencyProperty.Register(nameof(From), typeof(GridLength), typeof(GridLengthAnimation));

    public static readonly DependencyProperty ToProperty =
        DependencyProperty.Register(nameof(To), typeof(GridLength), typeof(GridLengthAnimation));

    public static readonly DependencyProperty EasingFunctionProperty =
        DependencyProperty.Register(nameof(EasingFunction), typeof(IEasingFunction), typeof(GridLengthAnimation));

    public GridLength From
    {
        get => (GridLength)GetValue(FromProperty);
        set => SetValue(FromProperty, value);
    }

    public GridLength To
    {
        get => (GridLength)GetValue(ToProperty);
        set => SetValue(ToProperty, value);
    }

    public IEasingFunction? EasingFunction
    {
        get => (IEasingFunction?)GetValue(EasingFunctionProperty);
        set => SetValue(EasingFunctionProperty, value);
    }

    public override Type TargetPropertyType => typeof(GridLength);

    protected override Freezable CreateInstanceCore() => new GridLengthAnimation();

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
    {
        var progress = animationClock.CurrentProgress ?? 0;
        if (EasingFunction is not null) progress = EasingFunction.Ease(progress);

        var from = From.Value;
        var to = To.Value;

        // Only pixel lengths are interpolated. Star and Auto have no meaningful midpoint, so
        // animating between them would produce a visual jump partway through - the panel is
        // pixel-sized precisely so this stays well defined.
        var current = from + ((to - from) * progress);

        return new GridLength(Math.Max(0, current), GridUnitType.Pixel);
    }
}
