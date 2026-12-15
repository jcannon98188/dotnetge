namespace DotNetGE.Text.Unicode;

/// <summary>What UAX #14 says about the position before a character: whether a line may or must end there.</summary>
public enum LineBreakOpportunity : byte
{
    /// <summary>A line must not break here.</summary>
    None = 0,

    /// <summary>A line may break here (a break opportunity).</summary>
    Allowed = 1,

    /// <summary>A line must break here (after a hard line break, and at the end of the text).</summary>
    Mandatory = 2,
}
