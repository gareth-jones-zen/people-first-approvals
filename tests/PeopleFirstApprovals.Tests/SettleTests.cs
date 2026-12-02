using System.Runtime.CompilerServices;
using PeopleFirstClient;
using WinBackground;

namespace PeopleFirstApprovals.Tests;

/// <summary>No test depends on when the machine running it woke: the digest sees no wake unless a test gives one.</summary>
internal static class NoWakeForTests
{
    [ModuleInitializer]
    internal static void Init() => Runner.SettleSource = new Settling(new FakeWakes(null), cacheFor: TimeSpan.Zero);
}

/// <summary>Wakes and the logon as a test says.</summary>
internal sealed class FakeWakes(DateTime? wakeUtc) : IWakeSource
{
    public DateTime? LastWakeUtc() => wakeUtc;

    public DateTime? LogonUtc() => null;
}

/// <summary>0.3.0: the digest just after a wake holds a sign-in that isn't ready ("try again later", 75) rather than
/// raising the email; later, the same failure raises it as before.</summary>
public sealed class SettleTests
{
    private static int Digest(DateTime? wake)
    {
        using var box = new Sandbox();
        var host = box.Host(DigestTests.Email(DigestTests.Body(like: false)));
        var signIn = new CliHost
        {
            In = host.In, Out = host.Out, Err = host.Err, Env = host.Env, Now = host.Now, Lock = false, Run = host.Run,
            OpenPeopleFirst = (_, _) => throw new SignInTimedOutException("People First didn't finish signing in within 45 seconds.", TimeSpan.FromSeconds(45)),
            Settling = new Settling(new FakeWakes(wake), cacheFor: TimeSpan.Zero),
        };
        return Cli.Run(["--config", box.Settings, "digest"], signIn);
    }

    [Fact]
    public void A_sign_in_failure_just_after_waking_is_try_again() =>
        Assert.Equal(Runner.TryAgain, Digest(DateTime.UtcNow.AddMinutes(-1)));

    [Fact]
    public void Outside_the_window_it_is_raised_as_before() =>
        Assert.Equal(1, Digest(DateTime.UtcNow.AddMinutes(-20)));

    [Fact]
    public void Settle_minutes_is_a_known_setting() =>
        Assert.Contains("settle_minutes", Config.KnownKeys);
}
