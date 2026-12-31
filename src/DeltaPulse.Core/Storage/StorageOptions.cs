using System.ComponentModel.DataAnnotations;

namespace DeltaPulse.Core.Storage;

/// <summary>Set these to the same values in the collector and the app.</summary>
public sealed class StorageOptions
{
    /// <summary>A price no source has confirmed for this long is no longer live.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "1.00:00:00")]
    public TimeSpan SnapshotMaxAge { get; set; } = TimeSpan.FromMinutes(5);
}
