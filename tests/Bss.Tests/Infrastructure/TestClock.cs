namespace Bss.Tests.Infrastructure;

/// <summary>
/// The app's <see cref="TimeProvider"/> in tests: real time unless a test moves it (<see cref="Set"/>), and back to
/// real time when the returned handle is disposed. Moving it by months also moves the sign-in cookie's clock:
/// sign in again after moving it.
/// </summary>
public sealed class TestClock : TimeProvider
{
    private TimeSpan _offset = TimeSpan.Zero;

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;

    public IDisposable Set(DateTimeOffset now)
    {
        _offset = now - base.GetUtcNow();
        return new Reset(this);
    }

    public IDisposable Set(DateOnly today) => Set(new DateTimeOffset(today.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero));

    private sealed class Reset(TestClock clock) : IDisposable
    {
        public void Dispose() => clock._offset = TimeSpan.Zero;
    }
}
