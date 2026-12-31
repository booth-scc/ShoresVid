using ShoresVid.Core.Configuration;

namespace ShoresVid.App.Operator;

/// <summary>
/// The controls panel. Its heading names the Camera the controls move; its buttons are enabled
/// only when the panel can honestly act, and every disabled state carries the reason the volunteer
/// needs. The steps are raw transport counts, not degrees or directions: the sign of each axis is
/// unverified, so the panel does not invent "left" or "in".
/// </summary>
public sealed class ControlsPanelViewModel : ObservableObject
{
    public const int PanStepCounts = 120;
    public const int TiltStepCounts = 80;
    public const int ZoomStepCounts = 80;

    private string _heading = "These controls move no camera";
    private string _roleText = "";
    private string _subheading =
        "Only the Camera on Next. If it is also on Live, a move asks for confirmation first.";
    private bool _isEnabled;
    private string _disabledReason = "The switcher's Live and Next are unknown.";
    private bool _isFixedSource;
    private bool _hasTarget;
    private string _fixedSourceText = "";
    private string _positionText = "position not reported";
    private string _newShotName = "";
    private int _selectedShotSizeIndex;
    private IReadOnlyList<ShotViewModel> _shots = [];

    private static readonly ShotSize?[] ShotSizes = [null, ShotSize.Full, ShotSize.Waist, ShotSize.Close];
    private static readonly string[] ShotSizeLabels = ["size: unset", "size: full", "size: waist", "size: close"];

    public string Heading
    {
        get => _heading;
        private set => Set(ref _heading, value);
    }

    /// <summary>"NEXT", "LIVE", or "LIVE — both sides of a transition".</summary>
    public string RoleText
    {
        get => _roleText;
        private set => Set(ref _roleText, value);
    }

    public string Subheading
    {
        get => _subheading;
        private set => Set(ref _subheading, value);
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        private set => Set(ref _isEnabled, value);
    }

    public string DisabledReason
    {
        get => _disabledReason;
        private set => Set(ref _disabledReason, value);
    }

    public bool HasDisabledReason => !IsEnabled && !IsFixedSource && DisabledReason.Length > 0;

    public bool IsFixedSource
    {
        get => _isFixedSource;
        private set
        {
            if (Set(ref _isFixedSource, value))
            {
                Notify(nameof(ShowsControls));
                Notify(nameof(HasDisabledReason));
            }
        }
    }

    /// <summary>True when the pad, zoom and shots should be visible.</summary>
    public bool ShowsControls => HasTarget && !IsFixedSource;

    public bool HasTarget
    {
        get => _hasTarget;
        private set
        {
            if (Set(ref _hasTarget, value))
            {
                Notify(nameof(ShowsControls));
            }
        }
    }

    public string FixedSourceText
    {
        get => _fixedSourceText;
        private set => Set(ref _fixedSourceText, value);
    }

    public string PositionText
    {
        get => _positionText;
        private set => Set(ref _positionText, value);
    }

    public string NewShotName
    {
        get => _newShotName;
        set => Set(ref _newShotName, value);
    }

    /// <summary>The optional Shot size choices; index 0 is unset, which is the default.</summary>
    public IReadOnlyList<string> ShotSizeChoices => ShotSizeLabels;

    public int SelectedShotSizeIndex
    {
        get => _selectedShotSizeIndex;
        set
        {
            var clamped = Math.Clamp(value, 0, ShotSizes.Length - 1);
            if (Set(ref _selectedShotSizeIndex, clamped))
            {
                Notify(nameof(NewShotSize));
            }
        }
    }

    /// <summary>The size a saved Shot will carry, or null (unset) unless the Volunteer picks one.</summary>
    public ShotSize? NewShotSize
    {
        get => ShotSizes[_selectedShotSizeIndex];
        set
        {
            var index = Array.IndexOf(ShotSizes, value);
            SelectedShotSizeIndex = index < 0 ? 0 : index;
        }
    }

    public IReadOnlyList<ShotViewModel> Shots
    {
        get => _shots;
        private set
        {
            if (Set(ref _shots, value))
            {
                Notify(nameof(HasShots));
            }
        }
    }

    public bool HasShots => Shots.Count > 0;

    // The axis signs are unverified, so every visible name is the raw signed count. No label may
    // say left, right, up, down, in or out: that would be an invented hardware fact.
    public string PanNegativeLabel => $"pan −{PanStepCounts} counts";
    public string PanPositiveLabel => $"pan +{PanStepCounts} counts";
    public string TiltPositiveLabel => $"tilt +{TiltStepCounts} counts";
    public string TiltNegativeLabel => $"tilt −{TiltStepCounts} counts";
    public string ZoomPositiveLabel => $"zoom +{ZoomStepCounts} counts";
    public string ZoomNegativeLabel => $"zoom −{ZoomStepCounts} counts";

    internal void Apply(
        string heading,
        string roleText,
        bool isEnabled,
        string disabledReason,
        bool isFixedSource,
        bool hasTarget,
        string fixedSourceText,
        string positionText,
        IReadOnlyList<ShotViewModel> shots)
    {
        Heading = heading;
        RoleText = roleText;
        IsEnabled = isEnabled;
        DisabledReason = disabledReason;
        IsFixedSource = isFixedSource;
        HasTarget = hasTarget;
        FixedSourceText = fixedSourceText;
        PositionText = positionText;
        if (!Shots.SequenceEqual(shots))
        {
            Shots = shots;
        }

        Notify(nameof(HasDisabledReason));
    }
}
