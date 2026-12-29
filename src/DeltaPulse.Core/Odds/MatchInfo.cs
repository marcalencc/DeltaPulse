namespace DeltaPulse.Core.Odds;

/// <summary>What a source says about the match itself. Anything it doesn't say is null.</summary>
/// <param name="League">As the source names it, so the same league can be named differently elsewhere.</param>
/// <param name="Score">Null until the match starts.</param>
public sealed record MatchInfo(string? League, DateTimeOffset? KickoffUtc, MatchScore? Score);

/// <param name="Clock">The minute, such as "43'", or "HT" or "FT".</param>
public sealed record MatchScore(int Home, int Away, string? Clock);
