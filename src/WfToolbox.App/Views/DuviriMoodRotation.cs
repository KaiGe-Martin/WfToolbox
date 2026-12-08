using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WfToolbox.App.Views;

internal static class DuviriMoodRotation
{
    public static void SetActive(TranslateTransform scroll, double rowHeight, bool active)
    {
        if (active == scroll.HasAnimatedProperties)
            return;

        var animation = active ? new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromSeconds(20),
            RepeatBehavior = RepeatBehavior.Forever,
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(9.76))),
                new LinearDoubleKeyFrame(-rowHeight, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(10))),
                new DiscreteDoubleKeyFrame(-rowHeight, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(19.76))),
                new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(20)))
            }
        } : null;

        scroll.BeginAnimation(TranslateTransform.YProperty, animation);
    }
}
