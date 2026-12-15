namespace DotNetGE.Text.Unicode;

/// <summary>The base direction of a paragraph for the Unicode Bidirectional Algorithm.</summary>
public enum BidiDirection
{
    /// <summary>Taken from the first strong character (rules P2 and P3); left to right when there is none.</summary>
    Auto = 0,

    /// <summary>Left to right: paragraph embedding level 0.</summary>
    LeftToRight = 1,

    /// <summary>Right to left: paragraph embedding level 1.</summary>
    RightToLeft = 2,
}
