using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using AILauncher.Models;
using AILauncher.Services;

internal static partial class Program
{
    // Only the OS boundary is simulated. These tests execute the production session,
    // including its actual polling, de-duplication, ordering and cancellation logic.
    private sealed class TestWindow : IManagedWindow
    {
        public string Title { get; set; } = "Disposable document";
        public bool IsVisible { get; set; } = true;
        public bool CanArrange { get; set; } = true;
        public bool Matches = true;
        public bool AcceptFocus = true;
        public bool AcceptPlacement = true;
        public int Focuses, Positions, Restores;
        public Task DelayMove;
        public Rectangle Frame { get; set; } = new Rectangle(5, 5, 500, 300);
        public bool StillMatches() => Matches;
        public bool SameWindow(IManagedWindow other) => ReferenceEquals(this, other);
        public Task<bool> FocusAsync() { Focuses++; return Task.FromResult(AcceptFocus && Matches); }
        public async Task<bool> PlaceAsync(Rectangle cell, Func<bool> valid)
        {
            if (DelayMove != null) await DelayMove;
            if (!valid() || !Matches || !AcceptPlacement) return false;
            Positions++;
            Frame = cell;
            return true;
        }
        public bool Restore() { Restores++; return Matches; }
    }

    private sealed class TestTarget : ILaunchTarget
    {
        public string Identity { get; set; } = "synthetic-client";
        public bool Trackable { get; set; } = true;
        public int Launches, Scans;
        public bool AcceptLaunch = true;
        public Func<int,IManagedWindow[]> Results;
        public IList<IManagedWindow> Find() => Results(++Scans);
        public bool Launch(out string error)
        {
            Launches++;
            error = AcceptLaunch ? null : "missing target";
            return AcceptLaunch;
        }
    }

    private static async Task SessionLifecycle()
    {
        AppEntry Entry(string name) => new AppEntry {Id=name, Name=name, Target="tests.fake."+name,
            Category=AppEntry.Desktop, LaunchType=LaunchType.AppUserModelId};
        string status = "";
        int prompts = 0;
        int waits = 0;
        var a = Entry("Editor");
        var b = Entry("Notes");
        var c = Entry("Tables");
        var entries = new[] { a, b, c };
        var first = new TestWindow();
        var second = new TestWindow();
        var third = new TestWindow();
        var splash = new TestWindow { CanArrange=false };
        var target = new TestTarget { Results = _ => new[] { first } };
        var session = new WindowSession(text => status=text, (_, windows) => { prompts++; return windows.Last(); },
            _ => target, _ => { waits++; return Task.CompletedTask; });

        Check(await session.OpenAsync(a, false, false) && !a.Managed && first.Focuses == 1 && target.Launches == 0,
            "existing document focused but not silently adopted");
        Check(await session.OpenAsync(a, true, true, true) && a.Managed && first.Focuses == 2, "manual adoption");
        Check(await session.OpenAsync(a, false, false) && first.Focuses == 3 && target.Scans == 2,
            "known window is reused");
        Check(!await session.OpenAsync(b, true, true, true) && !b.Managed, "same handle cannot join twice");
        target.Results = _ => new[] {first, second};
        Check(!await session.OpenAsync(b, true, false) && prompts == 0 && target.Launches == 0, "hover/group cannot guess one of two documents");
        Check(await session.OpenAsync(b, true, true, true) && b.Managed && second.Focuses == 1 && prompts == 1,
            "explicit multi-document selection");

        target.Scans=0;
        target.Results = scan => scan==1 ? Array.Empty<TestWindow>() : scan<4 ? new[] {splash} : new[] {third};
        Check(await session.OpenAsync(c,false,false) && c.Managed && target.Launches==1 && !c.Pending,
            "launch registers only a settled target");
        Check(waits==5 && splash.Positions==0 && session.Arrangeable(entries).Count==3, "discard transient splash");

        var area = new Rectangle(-1600,30,1600,970);
        var options = new WorkbenchSettings { Layout=LayoutMode.Focus, PrimaryPercent=60 };
        var order = new[] { c, a, b };
        await session.ArrangeAsync(order, area, 1.25, options, false);
        Check(third.Frame.Left < first.Frame.Left && third.Frame.Width > second.Frame.Width &&
            first.Frame.Top < second.Frame.Top && area.Contains(third.Frame), "order selects primary, correct negative screen origin");
        Check(first.Positions==1 && second.Positions==1 && third.Positions==1 && splash.Positions==0, "no phantom movements");
        Check(session.Capture(order,area).Count==3, "all on-screen positions captured");
        Check(session.Capture(order,new Rectangle(0,0,1920,1080))==null, "unrelated screen refused");
        third.CanArrange=false;
        Check(session.Refresh(entries) && !session.Refresh(entries) && c.Managed, "minimize changes eligibility once, not ownership");
        second.CanArrange=false;
        await session.ArrangeAsync(order,area,1,options,false);
        Check(first.Positions==1, "no auto-resize of one remaining document");
        await session.ArrangeAsync(order,area,1,options,true);
        Check(first.Positions==2 && second.Positions==1 && third.Positions==1 && status.Contains("略过 2"), "explicit tile skips unavailable");
        third.CanArrange=second.CanArrange=true;
        Check(session.Refresh(entries) && session.Arrangeable(entries).Count==3, "restored windows return to layout");
        second.AcceptPlacement=false;
        await session.ArrangeAsync(order,area,1,options,true);
        Check(status.Contains("未完全对齐"), "partial alignment is reported");
        second.AcceptPlacement=true;

        int positions=first.Positions;
        var move=new TaskCompletionSource<bool>();
        first.DelayMove=move.Task;
        var old=session.ArrangeAsync(order,area,1,options,true);
        session.Restore();
        move.SetResult(true);
        await old;
        Check(first.Positions==positions && first.Restores==1 && second.Restores==1 && third.Restores==1,
            "restore invalidates a pending asynchronous move");
        first.DelayMove=null;
        first.Matches=false;
        second.IsVisible=false;
        Check(session.Refresh(entries) && !a.Managed && !b.Managed && c.Managed, "closed/hidden/reused handles discarded");
        session.Forget(c);
        Check(!c.Managed && !session.Arrangeable(entries).Any(), "detach leaves no managed window");
        target.Results=_=>Array.Empty<TestWindow>();
        int launches=target.Launches;
        Check(!await session.OpenAsync(a,true,true,true) && target.Launches==launches && !a.Pending, "adopt-only never launches");
        target.AcceptLaunch=false;
        Check(!await session.OpenAsync(a,false,true) && !a.Managed && !a.Pending && a.Problem=="missing target", "launch failure recoverable");
        target.AcceptLaunch=true;
        waits=0;
        Check(await session.OpenAsync(a,false,true) && !a.Managed && !a.HasProblem && waits==45, "discovery timeout does not invent success");
        target.Trackable=false;
        waits=0;
        Check(await session.OpenAsync(a,false,false) && !a.Managed && waits==1, "untrackable link launched but never tiled");
        session.Dispose();
        Check(!await session.OpenAsync(a,false,true), "closed session blocks future launches");

        var blocked=new TaskCompletionSource<bool>();
        target.Trackable=true;
        target.Launches=0;
        var pending=new WindowSession(_=>{}, (_,_)=>null, _=>target, _=>blocked.Task);
        var launch=pending.OpenAsync(a,false,false);
        Check(a.Pending && !await pending.OpenAsync(a,false,false), "same entry cannot be started twice");
        Check(!await pending.OpenAsync(b,false,false) && !b.Pending && target.Launches==1, "alias launch is coalesced");
        pending.Dispose();
        blocked.SetResult(true);
        Check(!await launch && !a.Pending && !a.Managed, "pending launch cleans up after exit");
        Console.WriteLine("PASS: window-session logic with synthetic OS handles: adoption, splash, ambiguity, ordering, reflow, restore, cancellation");
    }
}
