namespace ShoresVid.Prototype.OperatorScreen.Core;

/// <summary>A named, saved framing of a Camera.</summary>
public enum ShotSize
{
    Close,
    Waist,
    Full
}

public sealed record Shot(string Name, ShotSize Size, CameraPosition Position)
{
    public string SizeText => Size switch
    {
        ShotSize.Close => "close",
        ShotSize.Waist => "waist",
        _ => "full"
    };

    public string Label => $"{Name} · {SizeText}";
}
