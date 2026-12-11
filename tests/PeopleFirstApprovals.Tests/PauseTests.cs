using System.Text;
using System.Text.Json;
using WinBackground;

namespace PeopleFirstApprovals.Tests;

/// <summary>The write door (0.4.0): approve and reject ask the pause right before they write to People First. They're
/// only ever run by hand, so a soft pause lets them through and a hard or unreadable one refuses them.</summary>
public class PauseTests
{
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 11, 20, 10, 0, 0));

    private static string PausePath(Sandbox box) => Path.Combine(box.Dir, "pause.json");

    /// <summary>A sandbox whose settings name a pause file, and a claim People First will approve when asked.</summary>
    private static (Sandbox Box, FakePeopleFirst Pf) Setup(bool approves = true)
    {
        var box = new Sandbox();
        File.WriteAllText(box.Settings, $"pause_file = \"{PausePath(box).Replace('\\', '/')}\"\n" + File.ReadAllText(box.Settings), new UTF8Encoding(false));
        var pf = Fixture.LongService();
        box.PeopleFirst = pf;
        if (approves)
            pf.OnPost = (_, _) =>
            {
                pf.SetState(Claims.Approved);
                return JsonDocument.Parse("{}").RootElement.Clone();
            };
        return (box, pf);
    }

    private static int Run(Sandbox box, params string[] args) => Cli.Run(["--config", box.Settings, .. args], box.Host());

    [Fact]
    public void Not_paused_an_approval_goes()
    {
        var (box, pf) = Setup();
        using var _ = box;
        Assert.Equal(0, Run(box, "approve", Fixture.Notification, "--yes"));
        Assert.Single(pf.Posts);
        Assert.Equal("", box.Err.ToString());
    }

    [Fact]
    public void A_soft_pause_lets_an_approval_by_hand_through_and_says_so()
    {
        var (box, pf) = Setup();
        using var _ = box;
        PauseFile.Pause(PausePath(box), null, Now.AddHours(-1), until: Now.AddDays(7), reason: "leave");
        Assert.Equal(0, Run(box, "approve", Fixture.Notification, "--yes"));
        Assert.Single(pf.Posts);
        Assert.Contains("this goes because you ran it by hand", box.Out.ToString(), StringComparison.Ordinal);
        Assert.Contains("approval: ", File.ReadAllText(box.Config.LogFile), StringComparison.Ordinal);
    }

    [Fact]
    public void A_hard_pause_refuses_an_approval_with_exit_2_and_nothing_sent_or_recorded()
    {
        var (box, pf) = Setup();
        using var _ = box;
        PauseFile.Pause(PausePath(box), null, Now.AddHours(-1), reason: "incident", hard: true);
        Assert.Equal(2, Run(box, "approve", Fixture.Notification, "--yes"));
        Assert.Empty(pf.Posts);
        Assert.Contains("right-hand resume", box.Err.ToString(), StringComparison.Ordinal);
        Assert.Contains("approval: held, nothing sent", File.ReadAllText(box.Config.LogFile), StringComparison.Ordinal);
        // Nothing marked as sending, so it can simply be run again once resumed; and by hand, nothing raised.
        Assert.False(File.Exists(Path.Combine(box.Dir, "state.json")) && box.State()["claims"]?[Fixture.ClaimId]?["sending"] is not null);
        Assert.Empty(box.ReviewItems());

        PauseFile.Resume(PausePath(box), null, Now);
        Assert.Equal(0, Run(box, "approve", Fixture.Notification, "--yes"));
        Assert.Single(pf.Posts);
    }

    [Fact]
    public void A_hard_pause_of_this_tool_alone_refuses_a_rejection()
    {
        var (box, pf) = Setup(approves: false);
        using var _ = box;
        PauseFile.Pause(PausePath(box), ["people-first-approvals"], Now.AddHours(-1), hard: true);
        Assert.Equal(2, Run(box, "reject", Fixture.Notification, "--reason", "not yet", "--yes"));
        Assert.Empty(pf.Posts);
        Assert.Contains("rejection: held, nothing sent", File.ReadAllText(box.Config.LogFile), StringComparison.Ordinal);
    }

    [Fact]
    public void A_pause_of_another_tool_changes_nothing()
    {
        var (box, pf) = Setup();
        using var _ = box;
        PauseFile.Pause(PausePath(box), ["mail-triage"], Now.AddHours(-1), hard: true);
        Assert.Equal(0, Run(box, "approve", Fixture.Notification, "--yes"));
        Assert.Single(pf.Posts);
    }

    [Fact]
    public void A_pause_file_that_wont_read_refuses_even_by_hand()
    {
        var (box, pf) = Setup();
        using var _ = box;
        File.WriteAllText(PausePath(box), "{ not json", new UTF8Encoding(false));
        Assert.Equal(2, Run(box, "approve", Fixture.Notification, "--yes"));
        Assert.Empty(pf.Posts);
        Assert.Contains("pause file", box.Err.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_expired_pause_holds_nothing()
    {
        var (box, pf) = Setup();
        using var _ = box;
        PauseFile.Pause(PausePath(box), null, Now.AddDays(-3), until: Now.AddDays(-1), hard: true);
        Assert.Equal(0, Run(box, "approve", Fixture.Notification, "--yes"));
        Assert.Single(pf.Posts);
    }

    [Fact]
    public void The_preview_says_a_hard_pause_would_refuse_it()
    {
        var (box, pf) = Setup();
        using var _ = box;
        PauseFile.Pause(PausePath(box), null, Now.AddHours(-1), hard: true);
        Assert.Equal(0, Run(box, "approve", Fixture.Notification));
        Assert.Empty(pf.Posts);
        Assert.Contains("Would approve this claim:", box.Out.ToString(), StringComparison.Ordinal);
        Assert.Contains("right-hand resume", box.Out.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Checks_carry_on_under_a_hard_pause()
    {
        var (box, pf) = Setup();
        using var _ = box;
        box.ReaderReplies();
        PauseFile.Pause(PausePath(box), null, Now.AddHours(-1), hard: true);
        Assert.Equal(0, Run(box, "check", Fixture.Notification));
        Assert.Empty(pf.Posts);
        Assert.Contains(box.ReviewItems(), i => i!["type"]!.ToString() == "claim");
    }

    [Fact]
    public void Without_a_pause_file_nothing_is_paused()
    {
        using var box = new Sandbox();
        Assert.Null(box.Config.PauseFile);
    }

    [Fact]
    public void Pause_file_is_read_from_the_settings_or_the_base()
    {
        var (box, _) = Setup();
        using var __ = box;
        Assert.Equal(Path.GetFullPath(PausePath(box)), Path.GetFullPath(box.Config.PauseFile!));

        File.WriteAllText(Path.Combine(box.Dir, "base-config.toml"), "pause_file = \"from-base.json\"\n", new UTF8Encoding(false));
        var own = File.ReadAllText(box.Settings);
        File.WriteAllText(box.Settings, "base = \"base-config.toml\"\n" + own[(own.IndexOf('\n') + 1)..], new UTF8Encoding(false));
        Assert.Equal(Path.GetFullPath(Path.Combine(box.Dir, "from-base.json")), Path.GetFullPath(box.Config.PauseFile!));
    }

    [Fact]
    public void Capabilities_is_pause_alone()
    {
        using var box = new Sandbox();
        Assert.Equal(0, Cli.Run(["capabilities"], box.Host()));
        Assert.Equal("pause" + Environment.NewLine, box.Out.ToString());
    }
}
