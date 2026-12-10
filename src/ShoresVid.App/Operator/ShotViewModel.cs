namespace ShoresVid.App.Operator;

/// <summary>One shot button. An unsaved shot stays visible but cannot be recalled.</summary>
public sealed record ShotViewModel(string Id, string Name, bool IsSaved)
{
    public string Label => IsSaved ? Name : $"{Name} — not saved yet";
}
