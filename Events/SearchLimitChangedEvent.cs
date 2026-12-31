using System;
using Singularity.Models;

namespace Singularity.Events;

/// <summary>
/// Soulseek seems to hold our searches back, or does so no longer.
/// <paramref name="NextCheckUtc"/>: when Singularity tests again, if it can.
/// </summary>
public record SearchLimitChangedEvent(ThrottleStatus Status, DateTime? NextCheckUtc);
