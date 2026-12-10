using ShoresVid.Core.Previews;

namespace ShoresVid.App.Operator;

/// <summary>
/// One picture on the screen. A frame is shown when one exists; otherwise the placeholder names
/// what is missing (usually the exact NDI source), never a black rectangle that could pass for a
/// dark stage.
/// </summary>
public sealed class PictureViewModel : ObservableObject
{
    private PreviewFrame? _frame;
    private string _placeholderText = "No picture";
    private string _detailText = "";

    public PreviewFrame? Frame
    {
        get => _frame;
        private set
        {
            if (Set(ref _frame, value))
            {
                Notify(nameof(HasFrame));
                Notify(nameof(ShowPlaceholder));
            }
        }
    }

    public bool HasFrame => _frame is not null;

    public bool ShowPlaceholder => _frame is null;

    public string PlaceholderText
    {
        get => _placeholderText;
        private set => Set(ref _placeholderText, value);
    }

    public string DetailText
    {
        get => _detailText;
        private set => Set(ref _detailText, value);
    }

    internal void Apply(PreviewFrame? frame, string placeholderText, string detailText)
    {
        Frame = frame;
        PlaceholderText = placeholderText;
        DetailText = detailText;
    }
}
