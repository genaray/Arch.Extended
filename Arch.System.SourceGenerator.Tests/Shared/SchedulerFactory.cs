using Schedulers;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Creates the <see cref="JobScheduler"/> parallel queries need.
/// </summary>
internal static class SchedulerFactory
{
    public static JobScheduler Create()
    {
        return new JobScheduler(2);
    }
}
