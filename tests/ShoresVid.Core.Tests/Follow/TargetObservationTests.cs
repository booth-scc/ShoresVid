using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

public class TargetObservationTests
{
    [Fact]
    public void The_eye_line_falls_back_to_ten_percent_below_the_head_top()
    {
        var observation = new TargetObservation(320, TopY: 100, BottomY: 200);

        Assert.Equal(100, observation.Height);
        Assert.Equal(110, observation.EyeLineY);
        Assert.Equal(1.0, observation.Confidence);
    }

    [Fact]
    public void A_pose_eye_keypoint_overrides_the_box_fallback()
    {
        var observation = new TargetObservation(320, TopY: 100, BottomY: 200, EyeY: 118);

        Assert.Equal(118, observation.EyeLineY);
    }

    [Fact]
    public void Target_motion_estimates_a_constant_velocity_slope_and_forgets_it_on_reset()
    {
        var motion = new TargetMotion();
        var window = TimeSpan.FromMilliseconds(500);

        for (var i = 0; i < 4; i++)
        {
            var t = TimeSpan.FromSeconds(i * 0.1);
            motion.Observe(100 + 18.0 * i, 50 + 7.0 * i, t, window);
        }

        Assert.Equal(180, motion.VelocityXPixelsPerSecond, 6);
        Assert.Equal(70, motion.VelocityYPixelsPerSecond, 6);

        motion.Reset();

        Assert.Equal(0, motion.VelocityXPixelsPerSecond);
        Assert.Equal(0, motion.VelocityYPixelsPerSecond);
    }
}
