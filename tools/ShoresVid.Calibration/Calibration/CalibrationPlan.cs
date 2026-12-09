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

/// <summary>One axis's end-stop read-backs. Measured by the live run, assumed by the dry run.</summary>
public sealed record AxisRange(int Min, int Mid, int Max)
{
    /// <summary>80 % of the shorter half of the travel: the sweep's half-span in counts.</summary>
    public double SweepHalfSpan =>
        Math.Min(Math.Abs(Mid - Min), Math.Abs(Max - Mid)) * 0.8;
}

/// <summary>
/// Everything the sweep plan depends on. The dry run uses <see cref="CalibrationPlan.DefaultAssumptions"/>;
/// the live run uses the position space the operator settled and the end stops the camera actually read
/// back. One builder, so the printed packets and the sent packets cannot drift apart.
/// </summary>
public sealed record SweepAssumptions(PositionSpace Space, AxisRange Pan, AxisRange Tilt);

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
/// The measurement session as one ordered list of datagrams. The live runner executes this exact
/// list; <c>--dry-run</c> prints it. The only moves outside the plan are the latency, accuracy and
/// speed moves, whose targets depend on the counts-per-degree fit and so cannot exist beforehand.
/// </summary>
public static class CalibrationPlan
{
    public const int SweepPoints = 9;
    public const int ZoomStep = 0x0800;

    /// <summary>
    /// What the dry run assumes the cameras read back: signed Sony-compatible counts, ±0x6A40 pan and
    /// ±0x4800 tilt. These are documented-shape assumptions for reviewing packets, not measurements.
    /// </summary>
    public static SweepAssumptions DefaultAssumptions { get; } = new(
        PositionSpace.Signed,
        new AxisRange(-0x6A40, 0, 0x6A40),
        new AxisRange(-0x4800, 0, 0x4800));

    /// <summary>
    /// Read the resting position and settle signed vs unsigned position space. The probe raws are
    /// space-independent, so this runs once and the operator's answer decides the end-stop raw values.
    /// </summary>
    public static IReadOnlyList<PlanStep> Prelude(CameraSpec camera, PositionSpace space)
    {
        if (camera.Fixed)
        {
            return [];
        }

        return
        [
            new PlanStep.Inquiry("read home pan/tilt", PlanInquiry.PanTiltPosition),
            new PlanStep.Inquiry("read home zoom", PlanInquiry.ZoomPosition),
            new PlanStep.Move(
                "probe raw 0x0000/0x0000 (is zero the centre or an extreme?)", 0x0000, 0x0000, 10, 10),
            new PlanStep.Inquiry("read back after the 0x0000 probe", PlanInquiry.PanTiltPosition),
            new PlanStep.Move(
                "probe raw 0x8000/0x8000 (is 0x8000 the centre?)", 0x8000, 0x8000, 10, 10),
            new PlanStep.Inquiry("read back after the 0x8000 probe", PlanInquiry.PanTiltPosition),
        ];
    }

    /// <summary>
    /// Drive to both end stops and the midpoint and read the clamped span. The raw values depend on
    /// the settled position space, so this runs after <see cref="Prelude"/>.
    /// </summary>
    public static IReadOnlyList<PlanStep> EndStopProbe(CameraSpec camera, PositionSpace space)
    {
        if (camera.Fixed)
        {
            return [];
        }

        var (low, high, mid) = Probes(space);
        return
        [
            new PlanStep.Move("end stop: low end of travel", low, low, 10, 10),
            new PlanStep.Inquiry("read back at the low end stop", PlanInquiry.PanTiltPosition),
            new PlanStep.Move("end stop: high end of travel", high, high, 10, 10),
            new PlanStep.Inquiry("read back at the high end stop", PlanInquiry.PanTiltPosition),
            new PlanStep.Move("end stop: travel midpoint", mid, mid, 10, 10),
            new PlanStep.Inquiry("read back at the travel midpoint", PlanInquiry.PanTiltPosition),
        ];
    }

    /// <summary>The pan sweep, tilt sweep and zoom sweep for the given (measured or assumed) travel.</summary>
    public static IReadOnlyList<PlanStep> Build(CameraSpec camera, SweepAssumptions assumptions)
    {
        if (camera.Fixed)
        {
            return [];
        }

        var steps = new List<PlanStep>();
        AppendAxisSweep(steps, "pan", assumptions.Pan);
        AppendAxisSweep(steps, "tilt", assumptions.Tilt);

        var positions = ZoomSweepPositions();
        for (var i = 0; i < positions.Length; i++)
        {
            steps.Add(new PlanStep.Zoom($"zoom point {i + 1}/{positions.Length} at 0x{positions[i]:X4}", positions[i]));
            steps.Add(new PlanStep.Inquiry($"read zoom after zoom point {i + 1}", PlanInquiry.ZoomPosition));
        }

        return steps;
    }

    /// <summary>The whole plan: prelude, end-stop probe, then the sweeps.</summary>
    public static IReadOnlyList<PlanStep> BuildFull(CameraSpec camera, SweepAssumptions assumptions)
    {
        var steps = new List<PlanStep>(Prelude(camera, assumptions.Space));
        steps.AddRange(EndStopProbe(camera, assumptions.Space));
        steps.AddRange(Build(camera, assumptions));
        return steps;
    }

    /// <summary>Nine targets evenly spaced across 80 % of the shorter half of the travel.</summary>
    public static int[] AxisSweepTargets(AxisRange range)
    {
        var targets = new int[SweepPoints];
        for (var i = 0; i < SweepPoints; i++)
        {
            var fraction = (i - (SweepPoints - 1) / 2.0) / ((SweepPoints - 1) / 2.0);
            targets[i] = range.Mid + (int)Math.Round(fraction * range.SweepHalfSpan);
        }

        return targets;
    }

    /// <summary>0x0000 to 0x4000 in eight equal steps: the vendor's full mechanical zoom range.</summary>
    public static int[] ZoomSweepPositions()
    {
        var positions = new int[SweepPoints];
        for (var i = 0; i < SweepPoints; i++)
        {
            positions[i] = i * ZoomStep;
        }

        return positions;
    }

    /// <summary>The datagram a step becomes. The live run sends this exact byte array.</summary>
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

    private static void AppendAxisSweep(
        List<PlanStep> steps,
        string axis,
        AxisRange range)
    {
        var targets = AxisSweepTargets(range);
        for (var i = 0; i < targets.Length; i++)
        {
            var pan = axis == "pan" ? targets[i] : range.Mid;
            var tilt = axis == "tilt" ? targets[i] : range.Mid;
            var fraction = (i - (SweepPoints - 1) / 2.0) / ((SweepPoints - 1) / 2.0);
            steps.Add(new PlanStep.Move(
                $"{axis} sweep {i + 1}/{SweepPoints} at {fraction:+0.00;-0.00;0.00} of the sweep span",
                unchecked((ushort)pan),
                unchecked((ushort)tilt),
                10,
                10));
            steps.Add(new PlanStep.Inquiry(
                $"read pan/tilt after {axis} sweep point {i + 1}",
                PlanInquiry.PanTiltPosition));
        }
    }

    private static (ushort Low, ushort High, ushort Mid) Probes(PositionSpace space) =>
        space == PositionSpace.Signed
            ? ((ushort)0x8001, (ushort)0x7FFF, (ushort)0x0000)
            : ((ushort)0x0000, (ushort)0xFFFF, (ushort)0x8000);
}

public static class DryRunWriter
{
    public static string Render(
        CameraSpec camera,
        IReadOnlyList<PlanStep> plan,
        SweepAssumptions assumptions)
    {
        var lines = new List<string>
        {
            $"Dry run: {camera.Id} ({camera.Model}) at {camera.Ip}",
            $"Position space assumed: {assumptions.Space.ToString().ToLowerInvariant()}.",
            $"End stops assumed: pan {assumptions.Pan.Min}..{assumptions.Pan.Max} " +
            $"(mid {assumptions.Pan.Mid}), tilt {assumptions.Tilt.Min}..{assumptions.Tilt.Max} " +
            $"(mid {assumptions.Tilt.Mid}).",
            "These assumed read-backs are the inputs the live run would measure; the packets below do " +
            "not depend on the operator's protractor readings.",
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
            lines.Add($"     {ViscaPacket.Hex(CalibrationPlan.Datagram(plan[i], (uint)(i + 1)))}");
        }

        lines.Add(string.Empty);
        lines.Add(
            "Derived moves (issued after the fits; targets depend on the measured counts/degree and " +
            "are therefore not part of the plan above).");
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
            "speed: pan +20 deg wide (3200 counts at 160/deg, speed code 10)",
            ViscaCommands.PanTiltAbsolute(3200, 0, 10, 10));
        yield return (
            "speed: pan +20 deg tele (3200 counts at 160/deg, speed code 10)",
            ViscaCommands.PanTiltAbsolute(3200, 0, 10, 10));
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
}
