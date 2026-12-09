using ShoresVid.Calibration.Visca;

namespace ShoresVid.Calibration.Calibration;

public sealed record CameraSpec(string Id, string Model, string Ip, bool Fixed);

public enum PositionSpace
{
    /// <summary>Zero is the mechanical centre; positions are signed 16-bit counts.</summary>
    Signed,

    /// <summary>0x8000 is the mechanical centre; positions are unsigned 16-bit counts.</summary>
    Unsigned,
}

public enum PlanInquiry
{
    PanTiltPosition,
    ZoomPosition,
}

public abstract record PlanStep(string Label)
{
    public sealed record Inquiry(string Label, PlanInquiry Kind) : PlanStep(Label);

    /// <summary>Raw 16-bit positions, kept unsigned so both position-space hypotheses fit.</summary>
    public sealed record Move(
        string Label,
        ushort PanRaw,
        ushort TiltRaw,
        int PanSpeed,
        int TiltSpeed) : PlanStep(Label);

    public sealed record Zoom(string Label, int Position) : PlanStep(Label);
}

/// <summary>
/// The fixed part of the measurement session: identify position, read the resting position,
/// then sweep pan, tilt and zoom. The speed, latency and accuracy moves depend on the derived
/// counts-per-degree and are issued by the runner after the fits exist.
/// </summary>
public static class CalibrationPlan
{
    public const int SweepPoints = 9;
    private const int SweepHalfSpan = 0x6000;

    public static IReadOnlyList<PlanStep> Build(
        CameraSpec camera,
        PositionSpace space = PositionSpace.Signed)
    {
        if (camera.Fixed)
        {
            return [];
        }

        var steps = new List<PlanStep>
        {
            new PlanStep.Inquiry("read home pan/tilt", PlanInquiry.PanTiltPosition),
            new PlanStep.Inquiry("read home zoom", PlanInquiry.ZoomPosition),
            new PlanStep.Move("probe raw 0x0000/0x0000 (is zero the centre or an extreme?)", 0x0000, 0x0000, 10, 10),
            new PlanStep.Inquiry("read back after the 0x0000 probe", PlanInquiry.PanTiltPosition),
            new PlanStep.Move("probe raw 0x8000/0x8000 (is 0x8000 the centre?)", 0x8000, 0x8000, 10, 10),
            new PlanStep.Inquiry("read back after the 0x8000 probe", PlanInquiry.PanTiltPosition),
        };

        for (var i = 0; i < SweepPoints; i++)
        {
            var fraction = (i - (SweepPoints - 1) / 2.0) / ((SweepPoints - 1) / 2.0);
            var pan = RawFromFraction(fraction, space);
            steps.Add(new PlanStep.Move(
                $"pan sweep {i + 1}/{SweepPoints} at {fraction:+0.00;-0.00;0.00} of half travel",
                pan,
                Centre(space),
                10,
                10));
            steps.Add(new PlanStep.Inquiry($"read pan/tilt after pan sweep point {i + 1}", PlanInquiry.PanTiltPosition));
        }

        for (var i = 0; i < SweepPoints; i++)
        {
            var fraction = (i - (SweepPoints - 1) / 2.0) / ((SweepPoints - 1) / 2.0);
            var tilt = RawFromFraction(fraction * 0.75, space);
            steps.Add(new PlanStep.Move(
                $"tilt sweep {i + 1}/{SweepPoints} at {fraction:+0.00;-0.00;0.00} of half travel",
                Centre(space),
                tilt,
                10,
                10));
            steps.Add(new PlanStep.Inquiry($"read pan/tilt after tilt sweep point {i + 1}", PlanInquiry.PanTiltPosition));
        }

        for (var i = 0; i < SweepPoints; i++)
        {
            var position = 0x0000 + i * 0x0800;
            steps.Add(new PlanStep.Zoom($"zoom point {i + 1}/{SweepPoints} at 0x{position:X4}", position));
            steps.Add(new PlanStep.Inquiry($"read zoom after zoom point {i + 1}", PlanInquiry.ZoomPosition));
        }

        return steps;
    }

    private static ushort Centre(PositionSpace space) =>
        space == PositionSpace.Signed ? (ushort)0x0000 : (ushort)0x8000;

    private static ushort RawFromFraction(double fraction, PositionSpace space)
    {
        var offset = (int)Math.Round(fraction * SweepHalfSpan);
        return space == PositionSpace.Signed
            ? unchecked((ushort)(short)offset)
            : (ushort)(0x8000 + offset);
    }
}

public static class DryRunWriter
{
    public static string Render(
        CameraSpec camera,
        IReadOnlyList<PlanStep> plan,
        PositionSpace space = PositionSpace.Signed)
    {
        var lines = new List<string>
        {
            $"Dry run: {camera.Id} ({camera.Model}) at {camera.Ip}",
            $"Position space assumed: {space.ToString().ToLowerInvariant()}; home pan/tilt assumed 0/0.",
            "Speeds shown as 10/10 unless a step says otherwise.",
            string.Empty,
        };

        if (camera.Fixed)
        {
            lines.Add($"{camera.Id} is a fixed camera: no pan/tilt/zoom calibration is expected.");
            lines.Add("No packets were sent.");
            return string.Join(Environment.NewLine, lines) + Environment.NewLine;
        }

        if (plan.Count == 0)
        {
            lines.Add("No steps in the plan.");
            lines.Add("No packets were sent.");
            return string.Join(Environment.NewLine, lines) + Environment.NewLine;
        }

        for (var i = 0; i < plan.Count; i++)
        {
            lines.Add($"{i + 1,3}. {plan[i].Label}");
            lines.Add($"     {ViscaPacket.Hex(Datagram(plan[i], (uint)(i + 1)))}");
        }

        lines.Add(string.Empty);
        lines.Add(
            "Derived moves (issued after the fits; targets depend on the measured counts/degree).");
        lines.Add(
            "The example below uses 160 counts/degree, a documented reference default, NOT a measurement:");
        var exampleSequence = (uint)plan.Count + 1;
        foreach (var (label, payload) in DerivedExamples())
        {
            lines.Add($"     {label}");
            lines.Add($"     {ViscaPacket.Hex(ViscaPacket.Command(payload, exampleSequence++))}");
        }

        lines.Add(string.Empty);
        lines.Add("No packets were sent; no file was written.");
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }

    /// <summary>
    /// Every remaining command shape the live run uses, with a reference-scale example so the
    /// reviewer can check the encoding. The live run computes these targets from the fits.
    /// </summary>
    private static IEnumerable<(string Label, byte[] Payload)> DerivedExamples()
    {
        yield return (
            "speed: pan +60 deg wide (9600 counts, speed code 10)",
            ViscaCommands.PanTiltAbsolute(9600, 0, 10, 10));
        yield return (
            "speed: pan +60 deg tele (9600 counts, speed code 10)",
            ViscaCommands.PanTiltAbsolute(9600, 0, 10, 10));
        yield return (
            "latency: pan +2 deg (320 counts, speed code 10) sent without waiting for completion",
            ViscaCommands.PanTiltAbsolute(320, 0, 10, 10));
        foreach (var degrees in new[] { -2, -1, 0, 1, 2 })
        {
            yield return (
                $"accuracy: pan {degrees:+0;-0;0} deg around home",
                ViscaCommands.PanTiltAbsolute(degrees * 160, 0, 10, 10));
        }
    }

    public static byte[] Datagram(PlanStep step, uint sequence) => step switch
    {
        PlanStep.Inquiry inquiry => ViscaPacket.Inquiry(
            inquiry.Kind == PlanInquiry.PanTiltPosition
                ? ViscaCommands.PanTiltPositionInquiry()
                : ViscaCommands.ZoomPositionInquiry(),
            sequence),
        PlanStep.Move move => ViscaPacket.Command(
            ViscaCommands.PanTiltAbsolute(
                unchecked((short)move.PanRaw),
                unchecked((short)move.TiltRaw),
                move.PanSpeed,
                move.TiltSpeed),
            sequence),
        PlanStep.Zoom zoom => ViscaPacket.Command(ViscaCommands.ZoomAbsolute(zoom.Position), sequence),
        _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Unknown plan step."),
    };
}
