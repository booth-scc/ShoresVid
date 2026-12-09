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

/// <summary>Which axis a sweep step belongs to. Typed so the runner never parses a label.</summary>
public enum PlanAxis
{
    Pan,
    Tilt,
}

public abstract record PlanStep(string Label)
{
    public sealed record Inquiry(
        string Label,
        PlanInquiry Kind,
        PlanAxis? Axis = null,
        int? Point = null) : PlanStep(Label);

    /// <summary>Raw 16-bit positions, kept unsigned so both position-space hypotheses fit.</summary>
    public sealed record Move(
        string Label,
        ushort PanRaw,
        ushort TiltRaw,
        int PanSpeed,
        int TiltSpeed,
        PlanAxis? Axis = null,
        int? Point = null) : PlanStep(Label);

    public sealed record Zoom(string Label, int Position, int? Point = null) : PlanStep(Label);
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
        AppendAxisSweep(steps, PlanAxis.Pan, assumptions.Pan);
        AppendAxisSweep(steps, PlanAxis.Tilt, assumptions.Tilt);

        var positions = ZoomSweepPositions();
        for (var i = 0; i < positions.Length; i++)
        {
            steps.Add(new PlanStep.Zoom(
                $"zoom point {i + 1}/{positions.Length} at 0x{positions[i]:X4}", positions[i], i + 1));
            steps.Add(new PlanStep.Inquiry(
                $"read zoom after zoom point {i + 1}", PlanInquiry.ZoomPosition, Point: i + 1));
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
        PlanStep.Move move => ViscaPacket.Command(PanTiltMovePayload(move.PanRaw, move.TiltRaw, move.PanSpeed, move.TiltSpeed), sequence),
        PlanStep.Zoom zoom => ViscaPacket.Command(ViscaCommands.ZoomAbsolute(zoom.Position), sequence),
        _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Unknown plan step."),
    };

    /// <summary>A pan/tilt absolute payload. One builder for the plan, the derived moves and the speed move.</summary>
    public static byte[] PanTiltMovePayload(int panRaw, int tiltRaw, int panSpeed = 10, int tiltSpeed = 10) =>
        ViscaCommands.PanTiltAbsolute(
            unchecked((short)panRaw),
            unchecked((short)tiltRaw),
            panSpeed,
            tiltSpeed);

    /// <summary>
    /// The moves issued after the fit, because their targets depend on counts-per-degree: one latency
    /// probe (sent without waiting for completion) and five accuracy moves around home. The dry run
    /// prints these from the same builder, so its examples are not a hand-copied guess.
    /// </summary>
    public static IReadOnlyList<DerivedMove> DerivedMoves(
        int homePan,
        int homeTilt,
        double countsPerDegree,
        AxisRange? panRange = null)
    {
        var moves = new List<DerivedMove>();
        var step = Math.Max(16, (int)Math.Round(2 * countsPerDegree));

        int Clamp(int pan) => panRange is { } range ? Math.Clamp(pan, range.Min, range.Max) : pan;

        var latencyTarget = Clamp(homePan + step);
        moves.Add(new DerivedMove(
            "latency: pan +2 deg, sent without waiting for completion",
            DerivedPurpose.Latency,
            PanTiltMovePayload(latencyTarget, homeTilt),
            latencyTarget));

        foreach (var degrees in new[] { -2.0, -1.0, 0.0, 1.0, 2.0 })
        {
            var commanded = Clamp(homePan + (int)Math.Round(degrees * countsPerDegree));
            moves.Add(new DerivedMove(
                $"accuracy: pan {degrees:+0;-0;0} deg around home",
                DerivedPurpose.Accuracy,
                PanTiltMovePayload(commanded, homeTilt),
                commanded));
        }

        return moves;
    }

    /// <summary>The speed example: a pan move of the minimum travel at the measurement speed code.</summary>
    public static byte[] SpeedMovePayload(double countsPerDegree, int direction = 1) =>
        PanTiltMovePayload(
            (int)Math.Round(direction * CalibrationMath.MinimumSpeedTravelDegrees * countsPerDegree),
            0,
            panSpeed: 10,
            tiltSpeed: 10);

    private static void AppendAxisSweep(
        List<PlanStep> steps,
        PlanAxis axis,
        AxisRange range)
    {
        var name = axis == PlanAxis.Pan ? "pan" : "tilt";
        var targets = AxisSweepTargets(range);
        for (var i = 0; i < targets.Length; i++)
        {
            var pan = axis == PlanAxis.Pan ? targets[i] : range.Mid;
            var tilt = axis == PlanAxis.Tilt ? targets[i] : range.Mid;
            var fraction = (i - (SweepPoints - 1) / 2.0) / ((SweepPoints - 1) / 2.0);
            steps.Add(new PlanStep.Move(
                $"{name} sweep {i + 1}/{SweepPoints} at {fraction:+0.00;-0.00;0.00} of the sweep span",
                unchecked((ushort)pan),
                unchecked((ushort)tilt),
                10,
                10,
                axis,
                i + 1));
            steps.Add(new PlanStep.Inquiry(
                $"read pan/tilt after {name} sweep point {i + 1}",
                PlanInquiry.PanTiltPosition,
                axis,
                i + 1));
        }
    }

    private static (ushort Low, ushort High, ushort Mid) Probes(PositionSpace space) =>
        space == PositionSpace.Signed
            ? ((ushort)0x8001, (ushort)0x7FFF, (ushort)0x0000)
            : ((ushort)0x0000, (ushort)0xFFFF, (ushort)0x8000);
}

/// <summary>What a derived move is for: the runner sends each with different timing.</summary>
public enum DerivedPurpose
{
    /// <summary>Sent without waiting for completion, then the position is polled.</summary>
    Latency,

    /// <summary>Sent and completed, then read back to measure absolute accuracy.</summary>
    Accuracy,
}

/// <summary>A move whose target depends on the counts-per-degree fit, with its payload already encoded.</summary>
public sealed record DerivedMove(string Label, DerivedPurpose Purpose, byte[] Payload, int PanTarget);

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
            "are therefore not part of the plan above). They are built by the same code the live run " +
            "uses, not by a second copy of the examples.");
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
    /// Every remaining command shape the live run uses, from the shared builders, with a reference-scale
    /// example so the reviewer can check the encoding.
    /// </summary>
    private static IEnumerable<(string Label, byte[] Payload)> DerivedExamples()
    {
        const double countsPerDegree = 160; // the documented Sony-compatible reference, not a measurement

        yield return (
            "speed: pan toward tele at the minimum travel (20 deg = 3200 counts at 160/deg, speed code 10)",
            CalibrationPlan.SpeedMovePayload(countsPerDegree, direction: 1));
        yield return (
            "speed: pan toward wide at the minimum travel (20 deg = 3200 counts at 160/deg, speed code 10)",
            CalibrationPlan.SpeedMovePayload(countsPerDegree, direction: -1));

        foreach (var move in CalibrationPlan.DerivedMoves(0, 0, countsPerDegree))
        {
            yield return (move.Label, move.Payload);
        }
    }
}
