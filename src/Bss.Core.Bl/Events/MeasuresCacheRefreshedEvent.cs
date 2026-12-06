using MediatR;

namespace Bss.Core.Bl.Events.MeasuresCacheRefreshed;

/// <summary>The measure cache was loaded again (published by the measures cache refresh job).</summary>
public class MeasuresCacheRefreshedEvent() : INotification;
