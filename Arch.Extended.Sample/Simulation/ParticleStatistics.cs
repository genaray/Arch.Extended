using Microsoft.Xna.Framework;

namespace Arch.Extended.Sample.Simulation;

/// <summary>
///     The <see cref="ParticleStatistics"/> record
///     is what the statistics systems found out about the particles since they were asked the last time.
/// </summary>
/// <param name="AverageSpeed">The average speed of the moving particles in pixels per second.</param>
/// <param name="Center">The average position of all particles in pixels.</param>
public readonly record struct ParticleStatistics(float AverageSpeed, Vector2 Center);
