namespace ShoresVid.App.Operator;

/// <summary>
/// One monitor. Live and Next are deliberately different in colour, size and wording in the XAML;
/// the model's job is to name the source honestly and to say "state unknown" when the switcher has
/// not told us.
/// </summary>
public sealed class MonitorViewModel : ObservableObject
{
    public const string UnknownSourceText = "state unknown — switcher not connected";

    private string _sourceName = UnknownSourceText;
    private bool _isUnknown = true;
    private string _statusText = "the switcher has not reported Live and Next";
    private string _transitionNote = "";
    private bool _showTransitionNote;

    public MonitorViewModel(string title, string subtitle)
    {
        Title = title;
        Subtitle = subtitle;
    }

    /// <summary>"LIVE" or "NEXT".</summary>
    public string Title { get; }

    /// <summary>The sentence under the title that says what this monitor means.</summary>
    public string Subtitle { get; }

    public string SourceName
    {
        get => _sourceName;
        private set => Set(ref _sourceName, value);
    }

    public bool IsUnknown
    {
        get => _isUnknown;
        private set => Set(ref _isUnknown, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    public string TransitionNote
    {
        get => _transitionNote;
        private set => Set(ref _transitionNote, value);
    }

    public bool ShowTransitionNote
    {
        get => _showTransitionNote;
        private set => Set(ref _showTransitionNote, value);
    }

    public PictureViewModel Picture { get; } = new();

    internal void Apply(
        string sourceName,
        bool isUnknown,
        string statusText,
        string transitionNote,
        bool showTransitionNote)
    {
        SourceName = sourceName;
        IsUnknown = isUnknown;
        StatusText = statusText;
        TransitionNote = transitionNote;
        ShowTransitionNote = showTransitionNote;
    }
}
